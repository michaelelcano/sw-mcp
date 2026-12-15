// SwMcpHost.dll: a SOLIDWORKS add-in that runs sw-mcp's compiled sw_exec scripts INSIDE SOLIDWORKS, on its main thread, each as
// ONE incoming COM call. Out of process, every API call of a script is a separate call, and between two of them SOLIDWORKS goes
// back to its message loop; on 2026-12-10 SOLIDWORKS 2027 SP0 crashed twice there (a CommandManager button update walked the
// selection after "Top Plane -> InsertSketch" and called into a freed reference-geometry object). Inside one call that gap is gone,
// and after every script the host closes a sketch left open and clears the selection in that same call, so SOLIDWORKS never goes
// back to its message loop with a script's sketch open.
//
// Registered once, elevated, by addin\register-host.ps1 (RegAsm /codebase + HKLM\SOFTWARE\SolidWorks\AddIns\{GUID}); loaded with
// sw_session action load_host (ISldWorks.LoadAddIn). ConnectToSW puts a HostObject in the Running Object Table as the item moniker
// "SwMcpHost_PID_<pid>"; sw-mcp finds it there and calls Run / Rollback / Ping through IDispatch (no type library is registered).
// HostObject derives from StandardOleMarshalObject, so COM dispatches those calls on SOLIDWORKS' main thread through its normal
// channel (SOLIDWORKS' message filter applies, and sw-mcp's retry filter retries while SOLIDWORKS answers busy).
// Every entry point catches every exception (one escaping into SOLIDWORKS would kill it) and nothing here shows UI.
// C# 5, .NET Framework 4.x, x64. Built by build.ps1 together with shared\ScriptRunner.cs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;
using Microsoft.Win32;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swpublished;
using SwMcp.Shared;
using ComTypes = System.Runtime.InteropServices.ComTypes;

[assembly: ComVisible(false)]
[assembly: AssemblyTitle("SwMcpHost")]
[assembly: AssemblyDescription("sw-mcp in-process script host for SOLIDWORKS")]
[assembly: AssemblyVersion("1.1.0.0")]

namespace SwMcpHost
{
    [ComVisible(true), Guid(HostIds.HostIid), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    public interface ISwMcpHost
    {
        // JSON: name, version, protocol, pid, main_thread, thread, in_send_message, connected, unloaded, busy, runs, since, dll,
        // dispatch, last_dispatch, last_fault. Read-only; also answers after the add-in was unloaded (unloaded true), so a stale proxy
        // is recognised.
        [DispId(1)] string Ping();
        // Loads the compiled script (Assembly.LoadFrom), runs it with the in-process ISldWorks and the active document, then closes a
        // sketch left open and clears the selection (same call), and returns ScriptOutcome JSON (output, returned, failed, error_type,
        // error_message, hresult, line, where, ms, sketch_left_open, sketch_closed, sketch_note, corrupted, fault_in, ...) or
        // {"host_error": ...}. Request JSON: doc_title (must match the active document), deadline_ms, keep_selection_after.
        [DispId(2)] string Run(string scriptDllPath, string requestJson);
        // Rollback steps inside SOLIDWORKS as one call. Request JSON: doc_title (required), close_sketch, delete_ids [feature IDs], rebuild.
        // On an access violation: corrupted true, fault_stage, and what had been done before it.
        [DispId(3)] string Rollback(string requestJson);
    }

    // StandardOleMarshalObject: COM marshals this object with the standard marshaler in the apartment that registered it in the ROT
    // (SOLIDWORKS' main STA thread, in ConnectToSW). Cross-process calls are then dispatched on that thread by COM itself, as posted
    // calls through COM's channel: not input-synchronous (the script's own outgoing COM calls work), subject to SOLIDWORKS' message
    // filter, and delivered only by message loops that dispatch them. A plain .NET object would be agile and get the calls on RPC
    // threads; relaying those with SendMessage made every script input-synchronous (RPC_E_CANTCALLOUT_ININPUTSYNCCALL), so there
    // is no relay: a call on any other thread is refused.
    [ComVisible(true), Guid(HostIds.HostObjectClsid), ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(ISwMcpHost))]
    public class HostObject : StandardOleMarshalObject, ISwMcpHost
    {
        [DllImport("user32.dll")] static extern bool InSendMessage();
        const string DispatchText = "COM call dispatched on SOLIDWORKS' main thread (standard marshaling)";

        volatile object app; readonly int mainThread; readonly DateTime since = DateTime.Now;
        volatile bool disconnected; int busy, runs;
        volatile string lastFault, lastDispatch = "";

        // No parameterless constructor on purpose: RegAsm does not register this class and nothing can CoCreate it.
        // app is the ISldWorks SOLIDWORKS handed to ConnectToSW (null in the offline test harness). Created on the main thread.
        public HostObject(object app)
        {
            this.app = app; mainThread = Thread.CurrentThread.ManagedThreadId;
            Resolver.Install();
        }

        // Called by DisconnectFromSW, on the main thread. Releases this add-in's reference to ISldWorks once (ReleaseComObject, not
        // FinalReleaseComObject: other .NET add-ins in SOLIDWORKS' AppDomain share the same runtime wrapper). sw-mcp may still hold a
        // proxy to this object; it then gets unloaded:true from Ping and refusals from Run/Rollback.
        internal void Disconnect()
        {
            disconnected = true;
            object a = app; app = null;
            if (a != null && Interlocked.CompareExchange(ref busy, 0, 0) == 0) { try { if (Marshal.IsComObject(a)) Marshal.ReleaseComObject(a); } catch { } }
        }

        public string Ping() { return Guarded("Ping", PingBody, false); }
        public string Run(string scriptDllPath, string requestJson) { return Guarded("Run", delegate { return DoRun(scriptDllPath, requestJson); }, true); }
        public string Rollback(string requestJson) { return Guarded("Rollback", delegate { return DoRollback(requestJson); }, true); }

        // Every entry point: never throws, refuses after the add-in was unloaded, runs Run/Rollback only on SOLIDWORKS' main thread,
        // never inside a message sent from another thread, and only one at a time (a second call can be dispatched while SOLIDWORKS
        // pumps messages inside the first, e.g. under a dialog).
        [HandleProcessCorruptedStateExceptions, SecurityCritical]
        string Guarded(string what, Func<string> f, bool exclusive)
        {
            try
            {
                if (!exclusive) return f();
                if (disconnected) return Err(what + " refused: the host was disconnected from SOLIDWORKS (the add-in was unloaded). Nothing was run.", false);
                int t = Thread.CurrentThread.ManagedThreadId;
                if (t != mainThread)
                    return Err(what + " arrived on thread " + t + ", not on SOLIDWORKS' main thread " + mainThread + " (the thread that ran ConnectToSW). The host runs scripts only on the main thread and never relays them. Nothing was run.", false);
                if (InSendMessage())
                    return Err(what + " refused: SOLIDWORKS' main thread is handling a message sent from another thread (an input-synchronous call), where outgoing COM calls fail. Nothing was run; try again in a moment.", false);
                if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
                    return Err("busy: another sw-mcp script or rollback is running inside SOLIDWORKS right now (this call was dispatched while SOLIDWORKS pumped messages inside it). Nothing was run.", false);
                try { lastDispatch = DispatchText; return f(); }
                finally { Interlocked.Exchange(ref busy, 0); }
            }
            catch (Exception e)
            {
                bool cse = e is AccessViolationException || e is SEHException;
                if (cse) lastFault = DateTime.Now.ToString("HH:mm:ss") + " in " + what + ": " + e.GetType().Name + ": " + e.Message;
                HostLog.Write(what + " failed: " + e);
                return Err(what + " failed inside the host: " + e.GetType().Name + ": " + e.Message, cse);
            }
        }

        static string Err(string message, bool corrupted)
        {
            try
            {
                Dictionary<string, object> d = new Dictionary<string, object>(); d["host_error"] = message; d["host_version"] = HostIds.Version;
                if (corrupted) d["corrupted"] = true;
                return HostJson.Write(d);
            }
            catch { return HostJson.ErrorJson(message, corrupted); }
        }

        string PingBody()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            Process p = Process.GetCurrentProcess();
            d["name"] = "SwMcpHost"; d["version"] = HostIds.Version; d["protocol"] = HostIds.Protocol; d["pid"] = p.Id; d["process"] = p.ProcessName;
            d["main_thread"] = mainThread; d["thread"] = Thread.CurrentThread.ManagedThreadId; d["in_send_message"] = InSendMessage();
            d["connected"] = app != null; d["unloaded"] = disconnected; d["busy"] = busy != 0; d["runs"] = runs;
            d["since"] = since.ToString("yyyy-MM-dd HH:mm:ss"); d["dll"] = typeof(HostObject).Assembly.Location;
            d["dispatch"] = DispatchText; d["last_dispatch"] = lastDispatch; d["last_fault"] = lastFault;
            return HostJson.Write(d);
        }

        // The folder src/Exec.cs CompileScript writes to: %TEMP%\sw-mcp-scripts of this Windows user. SOLIDWORKS and sw-mcp.exe run as
        // the same user, so it is the same folder; the long-name form is compared, since one process may see an 8.3 short name. Only a
        // .dll directly in it is loaded: a caller cannot hand the host an assembly from anywhere else on disk. Defence in depth, not a
        // boundary: sw_exec runs any C# by design (README, Security).
        static string ScriptDir() { return Path.Combine(Path.GetTempPath(), "sw-mcp-scripts"); }

        static bool InScriptDir(string dll)
        {
            try
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(dll));
                return string.Equals(LongPath(dir).TrimEnd('\\'), LongPath(Path.GetFullPath(ScriptDir())).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                    && string.Equals(Path.GetExtension(dll), ".dll", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern int GetLongPathName(string shortPath, System.Text.StringBuilder longPath, int size);

        static string LongPath(string p)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder(1024);
            int n = GetLongPathName(p, sb, sb.Capacity);
            return n > 0 && n < sb.Capacity ? sb.ToString() : p;
        }

        [HandleProcessCorruptedStateExceptions, SecurityCritical]
        string DoRun(string dll, string requestJson)
        {
            Stopwatch w = Stopwatch.StartNew();
            Dictionary<string, object> req = HostJson.Read(requestJson);
            if (string.IsNullOrEmpty(dll) || !Path.IsPathRooted(dll) || !File.Exists(dll)) return Err("the script assembly was not found: " + dll + ". Nothing was run.", false);
            if (!InScriptDir(dll)) return Err("the script assembly " + dll + " is not in " + ScriptDir() + ", where sw-mcp compiles scripts; the host loads nothing else. Nothing was run.", false);
            object a = app; ISldWorks sw = a as ISldWorks;
            if (a != null && sw == null) return Err("the object SOLIDWORKS handed to the add-in is not an ISldWorks. Nothing was run.", false);
            object doc = null; string title = ""; bool sketchBefore = false;
            if (sw != null)
            {
                doc = sw.ActiveDoc; IModelDoc2 md = doc as IModelDoc2;
                if (md != null) { title = md.GetTitle() ?? ""; try { sketchBefore = OpenSketch.Of(md) != null; } catch (Exception x) { if (Cse(x)) throw; } }
            }
            string want = HostJson.S(req, "doc_title");
            if (want != null && want != title)
                return Err("the active document changed before the script started (sw-mcp measured '" + (want == "" ? "none" : want) + "', SOLIDWORKS now has '" + (title == "" ? "none" : title) + "'). Nothing was run.", false);
            Assembly asm;
            try { asm = Assembly.LoadFrom(dll); }
            catch (Exception e) { return Err("could not load the script assembly " + dll + ": " + e.GetType().Name + ": " + e.Message + ". Nothing was run.", false); }

            ScriptOutcome o = ScriptRunner.Run(asm, sw, doc);
            Interlocked.Increment(ref runs);
            Dictionary<string, object> extra = new Dictionary<string, object>();
            if (o.Corrupted)
            {
                // An access violation inside the script's API call: SOLIDWORKS may be damaged, so nothing more is done here.
                o.FaultIn = "script"; lastFault = DateTime.Now.ToString("HH:mm:ss") + " in a script: " + o.ErrorText();
            }
            else if (sw != null && o.HostError == null)
            {
                long deadline = HostJson.L(req, "deadline_ms", 0);
                Tidy(sw, doc as IModelDoc2, o, deadline > 0 && w.ElapsedMilliseconds > deadline, HostJson.B(req, "keep_selection_after"), sketchBefore, extra);
            }
            Dictionary<string, object> d = o.ToDict();
            foreach (KeyValuePair<string, object> kv in extra) d[kv.Key] = kv.Value;
            d["in_process"] = true; d["host_version"] = HostIds.Version; d["doc_title"] = title;
            d["thread"] = Thread.CurrentThread.ManagedThreadId; d["main_thread"] = mainThread; d["dispatch"] = DispatchText;
            HostLog.Write("Run " + Path.GetFileName(dll) + " on '" + title + "': " + o.Ms + " ms, " + (o.HostError != null ? "not run: " + o.HostError : o.Failed ? "FAILED " + o.ErrorText() + (o.Line > 0 ? " (" + o.Where + " line " + o.Line + ")" : "") : "ok") +
                (o.SketchNote != null ? "; " + o.SketchNote : "") + (o.Corrupted ? "; CORRUPTED in " + o.FaultIn : "") + "; thread " + Thread.CurrentThread.ManagedThreadId);
            return HostJson.Write(d);
        }

        // After every script, inside the same call (success or failure, kept or rolled back, the user's file or a drawing): a sketch
        // still open is closed (InsertSketch(true) / Insert3DSketch(true); closing never deletes what was drawn) and the selection is
        // cleared, so SOLIDWORKS never returns to its message loop with an open sketch and a selected plane, the precondition of the
        // 2026-12-10 crash. Without a sketch the selection is cleared too unless keep_selection_after. A script that outlived sw-mcp's
        // time limit is tidied the same way (marked late). Skipped after an access violation (the caller checks o.Corrupted first);
        // an access violation inside Tidy is rethrown from the small reads and reported as corrupted, never swallowed.
        [HandleProcessCorruptedStateExceptions, SecurityCritical]
        void Tidy(ISldWorks sw, IModelDoc2 startDoc, ScriptOutcome o, bool late, bool keepSelection, bool sketchBefore, Dictionary<string, object> d)
        {
            string stage = "reading the active document after the script";
            try
            {
                IModelDoc2 now = sw.ActiveDoc as IModelDoc2; if (now == null) return;
                string where = startDoc != null && Same(now, startDoc) ? "" : " in " + (now.GetTitle() ?? "?") + " (not the document the script started on)";
                stage = "reading the open sketch";
                ISketch sk = OpenSketch.Of(now);
                o.SketchLeftOpen = sk != null;
                if (late) d["late"] = true; // tidied all the same: an open sketch plus a selection left for the message loop is the crash precondition
                bool cleared = false;
                if (sk != null)
                {
                    string name = null; try { IFeature sf = sk as IFeature; if (sf != null) name = sf.Name; } catch (Exception x) { if (Cse(x)) throw; }
                    bool is3d = false; try { is3d = sk.Is3D(); } catch (Exception x) { if (Cse(x)) throw; }
                    string what = (is3d ? "3D sketch" : "sketch") + (name != null ? " '" + name + "'" : "") + where;
                    stage = "closing the " + what;
                    if (is3d) now.SketchManager.Insert3DSketch(true); else now.SketchManager.InsertSketch(true);
                    stage = "checking that the " + what + " closed";
                    o.SketchClosed = OpenSketch.Of(now) == null;
                    stage = "clearing the selection after closing the " + what;
                    now.ClearSelection2(true); cleared = true;
                    o.SketchNote = o.SketchClosed
                        ? "The host closed the " + what + ", which " + (sketchBefore ? "was already open before the script started and still open when it ended" : "the script left open") + ", and cleared the selection, inside the same call. What was drawn in it is kept."
                        : "The host tried to close the " + what + ", which the script left open; it is STILL OPEN. The selection was cleared.";
                }
                if (!keepSelection && !cleared) { stage = "clearing the selection"; now.ClearSelection2(true); cleared = true; }
                d["selection_cleared"] = cleared;
            }
            catch (Exception e)
            {
                bool cse = Cse(e);
                if (cse)
                {
                    o.Corrupted = true; o.FaultIn = stage;
                    lastFault = DateTime.Now.ToString("HH:mm:ss") + " after a script, while " + stage + ": " + e.GetType().Name + ": " + e.Message;
                }
                o.SketchNote = (o.SketchNote != null ? o.SketchNote + " " : "") + "The host failed while " + stage + ": " + e.GetType().Name + ": " + e.Message;
                HostLog.Write("after the script, while " + stage + ": " + e);
                // A plain failure (a COMException from InsertSketch, say) still gets the selection cleared; after an access violation nothing more is touched.
                if (!cse)
                {
                    try { IModelDoc2 now = sw.ActiveDoc as IModelDoc2; if (now != null) { now.ClearSelection2(true); d["selection_cleared"] = true; } }
                    catch (Exception x) { if (Cse(x)) { o.Corrupted = true; o.FaultIn = "clearing the selection after a failed tidy"; } }
                }
            }
        }
        static bool Cse(Exception e) { return e is AccessViolationException || e is SEHException; }

        static bool Same(IModelDoc2 a, IModelDoc2 b)
        {
            if (object.ReferenceEquals(a, b)) return true;
            try { return a.GetTitle() == b.GetTitle() && a.GetPathName() == b.GetPathName(); } catch { return false; }
        }

        // Each step records what it did before the next starts, so a fault mid-way reports exactly what had happened
        // (delete_called / deleted: whether DeleteSelection2 had run and what it returned).
        [HandleProcessCorruptedStateExceptions, SecurityCritical]
        string DoRollback(string requestJson)
        {
            Dictionary<string, object> req = HostJson.Read(requestJson);
            ISldWorks sw = app as ISldWorks; if (sw == null) return Err("not connected to SOLIDWORKS (no application object). Nothing was done.", false);
            IModelDoc2 d = sw.ActiveDoc as IModelDoc2; if (d == null) return Err("no document is active. Nothing was done.", false);
            string title = d.GetTitle() ?? "", want = HostJson.S(req, "doc_title");
            if (want == null || want != title) return Err("the active document is '" + title + "', not '" + (want ?? "(none given)") + "'. Nothing was done.", false);
            Dictionary<string, object> r = new Dictionary<string, object>(); string stage = "starting";
            try
            {
                if (HostJson.B(req, "close_sketch"))
                {
                    stage = "reading the open sketch";
                    ISketch sk = OpenSketch.Of(d); r["sketch_was_open"] = sk != null;
                    if (sk != null)
                    {
                        bool is3d = false; try { is3d = sk.Is3D(); } catch (Exception x) { if (Cse(x)) throw; }
                        r["is3d"] = is3d;
                        stage = "closing the sketch";
                        if (is3d) d.SketchManager.Insert3DSketch(true); else d.SketchManager.InsertSketch(true);
                        stage = "clearing the selection after closing the sketch";
                        d.ClearSelection2(true);
                    }
                    stage = "checking that the sketch closed";
                    r["sketch_open"] = OpenSketch.Of(d) != null;
                }
                List<int> ids = HostJson.Ints(req, "delete_ids");
                if (ids.Count > 0)
                {
                    if (OpenSketch.Of(d) != null) r["delete_error"] = "a sketch is open for editing, so nothing was deleted";
                    else
                    {
                        // Exactly the features with these IDs (an absorbed sketch is selected by the walk too), DeleteSelection2(0): nothing more.
                        stage = "selecting the features to delete";
                        int sel = 0; d.ClearSelection2(true);
                        HashSet<int> seen = new HashSet<int>(), del = new HashSet<int>(ids); del.Remove(0);
                        IFeature f = d.FirstFeature() as IFeature; int guard = 0;
                        while (f != null && guard++ < 20000) { SelectIds(f, del, seen, ref sel, 0); f = f.GetNextFeature() as IFeature; }
                        r["selected"] = sel;
                        stage = "deleting the selected features (DeleteSelection2)";
                        r["delete_called"] = sel > 0;
                        bool deleted = sel > 0 && d.Extension.DeleteSelection2(0);
                        r["deleted"] = deleted;
                        stage = "clearing the selection after deleting";
                        d.ClearSelection2(true);
                    }
                }
                if (HostJson.B(req, "rebuild")) { stage = "rebuilding"; r["rebuilt"] = d.EditRebuild3(); }
                r["ok"] = true;
            }
            catch (Exception e)
            {
                bool cse = e is AccessViolationException || e is SEHException;
                if (cse) { r["corrupted"] = true; lastFault = DateTime.Now.ToString("HH:mm:ss") + " in Rollback while " + stage + ": " + e.GetType().Name + ": " + e.Message; }
                string done = !r.ContainsKey("delete_called") ? "nothing had been deleted yet"
                    : !r.ContainsKey("deleted") ? "DeleteSelection2 was running when it failed, so whether it deleted anything is unknown"
                    : "DeleteSelection2 had already returned " + r["deleted"];
                r["fault_stage"] = stage;
                r["host_error"] = "the rollback failed inside the host while " + stage + ": " + e.GetType().Name + ": " + e.Message + " (" + done + ")";
                HostLog.Write("Rollback on '" + title + "' failed while " + stage + ": " + e);
            }
            r["dispatch"] = DispatchText; r["host_version"] = HostIds.Version;
            string json = HostJson.Write(r); HostLog.Write("Rollback on '" + title + "': " + json); return json;
        }
        static void SelectIds(IFeature f, HashSet<int> ids, HashSet<int> seen, ref int sel, int depth)
        {
            int id = 0; try { id = f.GetID(); } catch { }
            if (id != 0 && !seen.Add(id)) return;
            if (id != 0 && ids.Contains(id) && f.Select2(true, 0)) sel++;
            if (depth > 64) return;
            IFeature s = f.GetFirstSubFeature() as IFeature; int guard = 0;
            while (s != null && guard++ < 5000) { SelectIds(s, ids, seen, ref sel, depth + 1); s = s.GetNextSubFeature() as IFeature; }
        }
    }

    // The add-in class SOLIDWORKS creates (CLSID in HostIds.AddinClsid).
    [ComVisible(true), Guid(HostIds.AddinClsid), ProgId(HostIds.ProgId)]
    public class HostAddin : ISwAddin
    {
        const string AddinsKey = @"SOFTWARE\SolidWorks\AddIns\{" + HostIds.AddinClsid + "}";
        const string StartupKey = @"Software\SolidWorks\AddInsStartup\{" + HostIds.AddinClsid + "}";
        HostObject host; int rotCookie;

        public bool ConnectToSW(object ThisSW, int Cookie)
        {
            try
            {
                Process p = Process.GetCurrentProcess(); Thread t = Thread.CurrentThread;
                HostLog.Write("ConnectToSW: cookie " + Cookie + ", " + p.ProcessName + " pid " + p.Id + ", thread " + t.ManagedThreadId + " (" + t.GetApartmentState() + "), host " + HostIds.Version + " from " + typeof(HostAddin).Assembly.Location);
                if (t.GetApartmentState() != ApartmentState.STA)
                    HostLog.Write("WARNING: ConnectToSW is not on an STA thread; COM will dispatch sw-mcp's calls on other threads and the host will refuse them (Nothing is run off the main thread).");
                host = new HostObject(ThisSW);
                // Registering marshals the object here, in the main thread's apartment: COM dispatches every later call on this thread.
                rotCookie = Rot.Register(host, HostIds.MonikerPrefix + p.Id);
                HostLog.Write("in the Running Object Table as " + HostIds.MonikerDelimiter + HostIds.MonikerPrefix + p.Id);
            }
            catch (Exception e) { HostLog.Write("ConnectToSW failed; the add-in stays loaded but sw-mcp will not find it: " + e); }
            return true; // never fail the load: SOLIDWORKS could show a message box. sw-mcp reports a missing ROT entry instead.
        }

        // SOLIDWORKS' add-in guidance: release ISldWorks and collect here, or sldworks.exe can be slow to exit.
        public bool DisconnectFromSW()
        {
            try { if (rotCookie != 0) Rot.Revoke(rotCookie); } catch (Exception e) { HostLog.Write("ROT revoke failed: " + e.Message); }
            rotCookie = 0;
            try { if (host != null) host.Disconnect(); } catch { }
            host = null;
            try { Resolver.Remove(); } catch { }
            try { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); GC.WaitForPendingFinalizers(); } catch { }
            HostLog.Write("DisconnectFromSW");
            return true;
        }

        // Called by RegAsm (register-host.ps1 runs it elevated). (Default) 0: not loaded at start-up unless the user chooses so.
        [ComRegisterFunction]
        public static void RegisterFunction(Type t)
        {
            if (t != typeof(HostAddin)) return;
            using (RegistryKey k = Registry.LocalMachine.CreateSubKey(AddinsKey))
            {
                if (k.GetValue(null) == null) k.SetValue(null, 0, RegistryValueKind.DWord);
                k.SetValue("Title", "sw-mcp in-process host", RegistryValueKind.String);
                k.SetValue("Description", "Runs sw-mcp sw_exec scripts inside SOLIDWORKS, one call per script. Safe to remove (addin\\unregister-host.ps1).", RegistryValueKind.String);
            }
        }

        [ComUnregisterFunction]
        public static void UnregisterFunction(Type t)
        {
            if (t != typeof(HostAddin)) return;
            try { Registry.LocalMachine.DeleteSubKeyTree(AddinsKey, false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(StartupKey, false); } catch { }
        }
    }

    // Running Object Table registration (public for the offline test harness, which plays SOLIDWORKS without SOLIDWORKS).
    public static class Rot
    {
        [DllImport("ole32.dll")] static extern int GetRunningObjectTable(int reserved, out ComTypes.IRunningObjectTable rot);
        [DllImport("ole32.dll", CharSet = CharSet.Unicode)] static extern int CreateItemMoniker(string delimiter, string item, out ComTypes.IMoniker mk);
        const int ROTFLAGS_REGISTRATIONKEEPSALIVE = 1;

        // Called on SOLIDWORKS' main thread in ConnectToSW: the HostObject is marshaled here, into that thread's apartment.
        public static int Register(object o, string name)
        {
            ComTypes.IRunningObjectTable rot; int hr = GetRunningObjectTable(0, out rot); if (hr != 0) Marshal.ThrowExceptionForHR(hr);
            ComTypes.IMoniker mk; hr = CreateItemMoniker(HostIds.MonikerDelimiter, name, out mk); if (hr != 0) Marshal.ThrowExceptionForHR(hr);
            return rot.Register(ROTFLAGS_REGISTRATIONKEEPSALIVE, o, mk);
        }
        public static void Revoke(int cookie)
        {
            ComTypes.IRunningObjectTable rot; if (GetRunningObjectTable(0, out rot) == 0) rot.Revoke(cookie);
        }
    }

    // Script assemblies are loaded from %TEMP%\sw-mcp-scripts and reference SolidWorks.Interop.*. If the loader cannot find a
    // reference by itself, hand it the assembly with exactly that identity that is already loaded (or the copy next to this DLL).
    static class Resolver
    {
        static int installed;
        public static void Install() { if (Interlocked.Exchange(ref installed, 1) == 0) AppDomain.CurrentDomain.AssemblyResolve += Resolve; }
        public static void Remove() { if (Interlocked.Exchange(ref installed, 0) == 1) AppDomain.CurrentDomain.AssemblyResolve -= Resolve; }
        static Assembly Resolve(object sender, ResolveEventArgs e)
        {
            try
            {
                string name = e.Name ?? "";
                if (!name.StartsWith("SolidWorks.Interop.", StringComparison.OrdinalIgnoreCase)) return null;
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies()) if (string.Equals(a.FullName, name, StringComparison.OrdinalIgnoreCase)) return a;
                string file = Path.Combine(Path.GetDirectoryName(typeof(Resolver).Assembly.Location), new AssemblyName(name).Name + ".dll");
                if (File.Exists(file) && string.Equals(AssemblyName.GetAssemblyName(file).FullName, name, StringComparison.OrdinalIgnoreCase)) return Assembly.LoadFrom(file);
            }
            catch { }
            return null;
        }
    }

    // %LOCALAPPDATA%\sw-mcp\host.log (next to sw-mcp's server.log). Never throws.
    static class HostLog
    {
        static readonly object gate = new object();
        public static void Write(string s)
        {
            try
            {
                lock (gate)
                {
                    string dir = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "sw-mcp"); Directory.CreateDirectory(dir);
                    string f = Path.Combine(dir, "host.log");
                    try { FileInfo fi = new FileInfo(f); if (fi.Exists && fi.Length > 2000000) { string old = f + ".1"; if (File.Exists(old)) File.Delete(old); File.Move(f, old); } } catch { }
                    File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + Process.GetCurrentProcess().Id + "] " + s + "\r\n");
                }
            }
            catch { }
        }
    }
}
