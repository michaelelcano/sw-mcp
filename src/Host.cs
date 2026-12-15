// The in-process script host (SwMcpHost.dll, source in addin\) as sw-mcp sees it: found in the Running Object Table under
// "!SwMcpHost_PID_<pid>" of the attached SOLIDWORKS and called through IDispatch (late bound: no type library is registered, and
// IDispatch marshals across processes without one). COM dispatches every call on SOLIDWORKS' main thread (the host object uses
// standard marshaling), so a call made here runs there as one call, and the COM thread's retry filter retries while SOLIDWORKS
// answers busy. Only call on the COM thread (inside Sw.Run): the proxy lives in that thread's apartment.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using Microsoft.Win32;
using SwMcp.Shared;

namespace SwMcp
{
    public static class Host
    {
        [DllImport("ole32.dll")] static extern int GetRunningObjectTable(int reserved, out IRunningObjectTable prot);
        [DllImport("ole32.dll", CharSet = CharSet.Unicode)] static extern int CreateItemMoniker(string delimiter, string item, out IMoniker mk);

        static object cached; static int cachedPid; static Dictionary<string, object> info;

        public static string DllPath { get { return Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), HostIds.DllName); } }
        const string AddinsKey = @"SOFTWARE\SolidWorks\AddIns\{" + HostIds.AddinClsid + "}";
        const string StartupKey = @"Software\SolidWorks\AddInsStartup\{" + HostIds.AddinClsid + "}";
        const string ClsidKey = @"CLSID\{" + HostIds.AddinClsid + @"}\InprocServer32";
        public const string LoadHint = "Load it with sw_session action load_host.";
        // After an access violation inside SOLIDWORKS its memory may be damaged: saving over the user's files could write damaged data.
        public const string FaultAdvice = "the user should save copies of open work under NEW names (File > Save As, as a copy), not over the originals, and then restart SOLIDWORKS.";
        // build.ps1 copies register-host.ps1 beside sw-mcp.exe, so the hint names this install's own copy and DLL on any host (4.14).
        public static string RegisterHint { get { return "It must first be registered once, by the user, from an elevated PowerShell: powershell -ExecutionPolicy Bypass -File \"" +
            Path.Combine(Path.GetDirectoryName(DllPath), "register-host.ps1") + "\" -Dll \"" + DllPath + "\" (it writes HKLM), then sw_session action load_host."; } }

        // The last Ping answer of the host found by Find (name, version, protocol, pid, runs, last_fault, ...).
        public static Dictionary<string, object> Info { get { return info; } }

        // The host of the attached SOLIDWORKS, or null with the reason in note.
        public static object Find(out string note) { bool busy; return Find(Sw.Pid, out note, out busy); }
        public static object Find(int pid, out string note) { bool busy; return Find(pid, out note, out busy); }
        // busy: the host is in the Running Object Table but SOLIDWORKS did not accept the call (it stayed busy through the retry
        // filter's 60 s: a modal dialog, a running command or a long operation). The caller must not fall back to running out of process.
        public static object Find(int pid, out string note, out bool busy)
        {
            note = null; busy = false;
            if (pid == 0) { note = "not attached to SOLIDWORKS"; return null; }
            if (cached != null && cachedPid == pid)
            {
                try { Dictionary<string, object> p = Ping(cached); if (Usable(p, out note)) { info = p; return cached; } }
                catch (Exception e)
                {
                    if (Rejected(e)) { busy = true; note = "the host is loaded but SOLIDWORKS did not accept the call (" + Sw.Describe(e) + "); SOLIDWORKS is busy (a dialog, a running command or a long operation)"; return null; }
                }
                Drop();
            }
            object o = null;
            try
            {
                IRunningObjectTable rot; IMoniker mk;
                if (GetRunningObjectTable(0, out rot) != 0 || CreateItemMoniker(HostIds.MonikerDelimiter, HostIds.MonikerPrefix + pid, out mk) != 0) { note = "the Running Object Table could not be read"; return null; }
                if (rot.GetObject(mk, out o) != 0) o = null;
            }
            catch { o = null; }
            if (o == null)
            {
                bool registered; string reg = Registration(out registered);
                note = "the host (SwMcpHost) is not loaded in SOLIDWORKS pid " + pid + "; " + reg + ". " + (registered ? LoadHint : RegisterHint);
                return null;
            }
            Dictionary<string, object> pi;
            try { pi = Ping(o); }
            catch (Exception e)
            {
                busy = Rejected(e);
                note = busy ? "the host is loaded but SOLIDWORKS did not accept the call (" + Sw.Describe(e) + "); SOLIDWORKS is busy (a dialog, a running command or a long operation)"
                    : "the host is in the Running Object Table but did not answer Ping (" + Sw.Describe(e) + ")";
                Release(o); return null;
            }
            if (!Usable(pi, out note)) { Release(o); return null; }
            cached = o; cachedPid = pid; info = pi; return o;
        }
        // RPC_E_CALL_REJECTED, RPC_E_SERVERCALL_RETRYLATER, RPC_E_SERVERCALL_REJECTED: SOLIDWORKS' message filter turned the call away.
        static bool Rejected(Exception e)
        {
            int c = Sw.ComCode(e); return c == unchecked((int)0x80010001) || c == unchecked((int)0x8001010A) || c == unchecked((int)0x8001010B);
        }
        // A dropped proxy is released at once, so it does not keep the host object (and through it SOLIDWORKS' ISldWorks wrapper
        // inside SOLIDWORKS) alive after unload_host.
        static void Drop() { object c = cached; cached = null; cachedPid = 0; info = null; Release(c); }
        static void Release(object o) { try { if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); } catch { } }
        static bool Usable(Dictionary<string, object> p, out string note)
        {
            note = null; long proto = HostJson.L(p, "protocol", 0);
            if (HostJson.B(p, "unloaded")) { note = "the host was unloaded from SOLIDWORKS (UnloadAddIn)"; return false; }
            if (proto == HostIds.Protocol) return true;
            note = "the loaded host speaks protocol " + proto + " (version " + (HostJson.S(p, "version") ?? "?") + "), this sw-mcp needs protocol " + HostIds.Protocol +
                " (host " + HostIds.Version + "). A loaded .NET add-in is only replaced when SOLIDWORKS restarts: restart SOLIDWORKS, then load_host";
            return false;
        }

        static string Call(object h, string method, params object[] args)
        {
            return Convert.ToString(h.GetType().InvokeMember(method, BindingFlags.InvokeMethod, null, h, args));
        }
        public static Dictionary<string, object> Ping(object h) { return HostJson.Read(Call(h, "Ping")); }

        // Runs the compiled script inside SOLIDWORKS. Throws only when the COM call itself fails (SOLIDWORKS gone, call rejected).
        public static ScriptOutcome Run(object h, string dll, Dictionary<string, object> request, out Dictionary<string, object> raw)
        {
            raw = HostJson.Read(Call(h, "Run", dll, HostJson.Write(request)));
            return ScriptOutcome.FromDict(raw);
        }

        // Rollback steps inside SOLIDWORKS (close the open sketch; select features by ID and DeleteSelection2(0); rebuild).
        public static Dictionary<string, object> Rollback(object h, string docTitle, bool closeSketch, ICollection<int> deleteIds, bool rebuild)
        {
            Dictionary<string, object> req = new Dictionary<string, object>();
            req["doc_title"] = docTitle; req["close_sketch"] = closeSketch; req["rebuild"] = rebuild;
            List<int> ids = new List<int>(); if (deleteIds != null) ids.AddRange(deleteIds); req["delete_ids"] = ids;
            return HostJson.Read(Call(h, "Rollback", HostJson.Write(req)));
        }

        // What the registry says (read only): the SOLIDWORKS AddIns key and the COM class written by register-host.ps1.
        public static string Registration(out bool registered) { string path; return Registration(out registered, out path); }
        // path: the registered DLL (the COM class's CodeBase), or null.
        public static string Registration(out bool registered, out string path)
        {
            registered = false; bool addinKey = false; string codebase = null, startup = null; path = null;
            try { using (RegistryKey k = Registry.LocalMachine.OpenSubKey(AddinsKey)) addinKey = k != null; } catch { }
            try { using (RegistryKey k = Registry.ClassesRoot.OpenSubKey(ClsidKey)) if (k != null) codebase = Convert.ToString(k.GetValue("CodeBase")); } catch { }
            try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(StartupKey)) if (k != null) startup = Convert.ToString(k.GetValue(null)); } catch { }
            if (!string.IsNullOrEmpty(codebase)) { try { path = new Uri(codebase).LocalPath; } catch { path = codebase; } }
            registered = addinKey && path != null;
            if (!addinKey && path == null) return "it is not registered (no HKLM\\" + AddinsKey + ", no COM class)";
            if (!addinKey) return "its COM class is registered (" + path + ") but the SOLIDWORKS AddIns key is missing: run register-host.ps1 again";
            if (path == null) return "the SOLIDWORKS AddIns key exists but the COM class is not registered: run register-host.ps1 again";
            string same = SamePath(path, DllPath) ? "" : " (NOTE: registered path differs from this server's " + DllPath + ")";
            return "it is registered (" + path + same + (startup == "1" ? ", loads when SOLIDWORKS starts" : "") + ")";
        }

        public static bool SamePath(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            try { return string.Equals(Session.CreatedSet.Key(Path.GetFullPath(a)), Session.CreatedSet.Key(Path.GetFullPath(b)), StringComparison.Ordinal); } catch { return false; }
        }

        // One line for sw_status.
        public static string StatusLine()
        {
            string note; object h = Find(out note);
            if (h == null) return "In-process host: " + (note ?? "not available").TrimEnd('.', ' ') + ". Until it is loaded, sw_exec runs out of process and refuses scripts that open or edit sketches (SOLIDWORKS 2027 SP0 crash).";
            Dictionary<string, object> p = info; string v = HostJson.S(p, "version") ?? "?";
            string fault = HostJson.S(p, "last_fault");
            return "In-process host: SwMcpHost " + v + " loaded in SOLIDWORKS pid " + HostJson.S(p, "pid") + " since " + HostJson.S(p, "since") + ", " + HostJson.S(p, "runs") + " script(s) run; sw_exec runs scripts inside SOLIDWORKS." +
                (v != HostIds.Version ? " (This sw-mcp was built with host " + HostIds.Version + "; the DLL in SOLIDWORKS is replaced only when SOLIDWORKS restarts.)" : "") +
                (!string.IsNullOrEmpty(fault) ? " LAST FAULT inside SOLIDWORKS: " + fault + " - SOLIDWORKS may be unstable: " + FaultAdvice : "");
        }

        // sw-mcp.exe hostcall <pid> ping: diagnostic access to a host. run <dll> [request-json] and rollback <request-json> bypass every
        // guard of sw_exec (user-file refusal, CommandInProgress, Settle, measuring, rollback checks), so they need --unsafe and are
        // refused for a SOLIDWORKS process: they exist only for the offline test harness, which plays SOLIDWORKS without it.
        public static string Cli(string[] argv)
        {
            List<string> args = new List<string>(); bool unsafeOk = false;
            foreach (string x in argv) { if (x == "--unsafe") unsafeOk = true; else args.Add(x); }
            int pid; if (args.Count < 3 || !int.TryParse(args[1], out pid)) return "usage: sw-mcp.exe hostcall <pid> ping   (offline harness only: hostcall <pid> run <dll> [request-json] --unsafe | rollback <request-json> --unsafe)";
            string action = args[2];
            if (action != "ping" && action != "run" && action != "rollback") return "unknown hostcall action " + action;
            if (action != "ping")
            {
                if (!unsafeOk) return "REFUSED: hostcall " + action + " bypasses sw_exec's guards (user-file refusal, CommandInProgress, measuring, rollback checks); use sw_exec. It exists for the offline test harness only and needs --unsafe.";
                if (IsSolidWorks(pid)) return "REFUSED: hostcall " + action + " never targets a SOLIDWORKS process (pid " + pid + " is SOLIDWORKS): it would bypass sw_exec's user-file refusal, CommandInProgress handling, measuring and rollback checks. Use sw_exec.";
            }
            string note; object h = Find(pid, out note); if (h == null) return "NOT FOUND: " + note;
            switch (action)
            {
                case "ping": return Call(h, "Ping");
                case "run": return args.Count < 4 ? "run needs a dll path" : Call(h, "Run", args[3], args.Count >= 5 ? args[4] : "{}");
                default: return Call(h, "Rollback", args.Count >= 4 ? args[3] : "{}");
            }
        }
        // A process that is (or cannot be shown not to be) SOLIDWORKS.
        static bool IsSolidWorks(int pid)
        {
            try { using (Process p = Process.GetProcessById(pid)) return string.Equals(p.ProcessName, "SLDWORKS", StringComparison.OrdinalIgnoreCase); }
            catch (ArgumentException) { return false; } // no such process: Find reports it
            catch { return true; }
        }
    }
}
