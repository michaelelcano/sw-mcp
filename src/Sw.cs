// Connection to SOLIDWORKS: Running Object Table attach, one STA worker thread for all COM calls, dialog detection.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using SW = SolidWorks.Interop.sldworks;

namespace SwMcp
{
    public class BlockedException : Exception { public BlockedException(string m) : base(m) { } }
    // SOLIDWORKS died (or was closed) under a call; the message carries the crash record.
    public class CrashException : Exception { public CrashException(string m) : base(m) { } }

    public class DialogInfo
    {
        public IntPtr Hwnd; public string Title = ""; public bool Popup; public List<string> Texts = new List<string>();
        public List<KeyValuePair<int, string>> Buttons = new List<KeyValuePair<int, string>>(); public List<IntPtr> ButtonHwnds = new List<IntPtr>(); public List<AutomationElement> UiaButtons = new List<AutomationElement>();
        public override string ToString()
        {
            List<string> b = new List<string>(); foreach (KeyValuePair<int, string> k in Buttons) b.Add(k.Value);
            return "\"" + Title + "\": " + string.Join(" / ", Texts.ToArray()) + " [buttons: " + string.Join(", ", b.ToArray()) + "]";
        }
    }

    public static class Win
    {
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr h, EnumProc p, IntPtr l);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
        [DllImport("user32.dll")] static extern int GetDlgCtrlID(IntPtr h);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);

        static string Text(IntPtr h) { StringBuilder s = new StringBuilder(1024); GetWindowText(h, s, 1024); return s.ToString(); }
        static string Class(IntPtr h) { StringBuilder s = new StringBuilder(256); GetClassName(h, s, 256); return s.ToString(); }

        // Modal Windows dialogs (#32770) owned by the given process, with their text and buttons.
        // A #32770 with no title and no buttons while the SOLIDWORKS frame stays enabled is a non-modal popup, not a dialog: SOLIDWORKS
        // shows one for a moment ("Title / Description / Button1", its notification template, seen in t09 on 2026-12-11). It blocks
        // nothing and has nothing to press, so it is left out here and listed apart by sw_dialog (Popups).
        public static List<DialogInfo> Dialogs(int pid) { List<DialogInfo> r = new List<DialogInfo>(); foreach (DialogInfo d in All(pid)) if (!d.Popup) r.Add(d); return r; }
        public static List<DialogInfo> Popups(int pid) { List<DialogInfo> r = new List<DialogInfo>(); foreach (DialogInfo d in All(pid)) if (d.Popup) r.Add(d); return r; }
        static List<DialogInfo> All(int pid)
        {
            List<DialogInfo> r = new List<DialogInfo>();
            EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                uint p; GetWindowThreadProcessId(h, out p);
                if (p != (uint)pid || !IsWindowVisible(h) || Class(h) != "#32770") return true;
                DialogInfo d = new DialogInfo(); d.Hwnd = h; d.Title = Text(h);
                EnumChildWindows(h, delegate(IntPtr c, IntPtr l2)
                {
                    if (!IsWindowVisible(c)) return true;
                    string cls = Class(c), t = Text(c).Replace("&", "").Trim();
                    if (t.Length == 0) return true;
                    if (cls == "Button") { d.Buttons.Add(new KeyValuePair<int, string>(GetDlgCtrlID(c), t)); d.ButtonHwnds.Add(c); }
                    else d.Texts.Add(t.Replace("\r", " ").Replace("\n", " "));
                    return true;
                }, IntPtr.Zero);
                r.Add(d); return true;
            }, IntPtr.Zero);
            foreach (DialogInfo d in r) if (d.Texts.Count == 0 || d.Buttons.Count == 0) Uia(d);
            bool frameOn = MainWindowEnabled(pid);
            // DESIGN I1: a window with no title and no buttons is a popup also while the frame is disabled when its only texts are
            // SOLIDWORKS' notification template (Title / Description / Button1): sw_status no longer lists it as OPEN DIALOG "".
            foreach (DialogInfo d in r) d.Popup = d.Title.Trim().Length == 0 && d.Buttons.Count == 0 && (frameOn || Template(d));
            return r;
        }

        // Texts read nothing (UI Automation timed out while SOLIDWORKS was busy) is not the template: such a window stays a dialog.
        static bool Template(DialogInfo d)
        {
            if (d.Texts.Count == 0 || !d.Texts.Contains("Title") || !d.Texts.Contains("Description")) return false;
            foreach (string t in d.Texts) if (t != "Title" && t != "Description" && t != "Button1") return false;
            return true;
        }

        // SOLIDWORKS draws many of its message boxes itself, so plain window text is empty; UI Automation still exposes it.
        // The search runs on its own task and fills private lists; they are copied into d only if it finished in time,
        // so a slow search can never change d while the caller is reading it.
        static void Uia(DialogInfo d)
        {
            IntPtr hwnd = d.Hwnd; string title = d.Title; bool needButtons = d.Buttons.Count == 0;
            List<string> texts = new List<string>(d.Texts); List<string> names = new List<string>(); List<AutomationElement> elems = new List<AutomationElement>();
            Task t = Task.Factory.StartNew(delegate
            {
                AutomationElement root = AutomationElement.FromHandle(hwnd);
                foreach (AutomationElement e in root.FindAll(TreeScope.Descendants, Condition.TrueCondition))
                {
                    string n = (e.Current.Name ?? "").Replace("\r", " ").Replace("\n", " ").Trim(); if (n.Length == 0) continue; ControlType ct = e.Current.ControlType;
                    if (ct == ControlType.Button || ct == ControlType.Hyperlink || ct == ControlType.SplitButton) { if (needButtons && ct == ControlType.Button && n != "Close") { names.Add(n.Replace("&", "")); elems.Add(e); } }
                    else if (ct == ControlType.Text || ct == ControlType.Edit || ct == ControlType.Document || ct == ControlType.CheckBox || ct == ControlType.RadioButton || ct == ControlType.ListItem) { if (!texts.Contains(n) && n != title) texts.Add(ct == ControlType.CheckBox ? "[checkbox] " + n : n); }
                }
            });
            bool done = false; try { done = t.Wait(3000); } catch { }
            if (!done) return;
            d.Texts.Clear(); d.Texts.AddRange(texts);
            for (int i = 0; i < names.Count; i++) { d.Buttons.Add(new KeyValuePair<int, string>(-1, names[i])); d.ButtonHwnds.Add(IntPtr.Zero); d.UiaButtons.Add(elems[i]); }
        }

        // Other titled top-level windows of the process (custom modal windows that are not standard dialogs).
        public static List<string> OtherWindows(int pid)
        {
            List<string> r = new List<string>(); IntPtr main = IntPtr.Zero; try { using (Process pr = Process.GetProcessById(pid)) main = pr.MainWindowHandle; } catch { }
            EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                uint p; GetWindowThreadProcessId(h, out p); if (p != (uint)pid || h == main || !IsWindowVisible(h) || !IsWindowEnabled(h)) return true;
                string cls = Class(h), title = Text(h); if (cls == "#32770" || title.Length == 0) return true;
                r.Add("\"" + title + "\" (" + cls + ")"); return true;
            }, IntPtr.Zero);
            return r;
        }

        // The SOLIDWORKS frame is disabled while a modal dialog is up.
        public static bool MainWindowEnabled(int pid)
        {
            try { using (Process p = Process.GetProcessById(pid)) return p.MainWindowHandle == IntPtr.Zero || IsWindowEnabled(p.MainWindowHandle); } catch { return true; }
        }

        public static bool Press(DialogInfo d, string button)
        {
            for (int i = 0; i < d.Buttons.Count; i++)
                if (string.Equals(d.Buttons[i].Value, button, StringComparison.OrdinalIgnoreCase))
                {
                    if (d.Buttons[i].Key == -1)
                    {
                        int u = -1; for (int k = 0; k <= i; k++) if (d.Buttons[k].Key == -1) u++;
                        AutomationElement e = d.UiaButtons[u]; object pat;
                        if (!e.TryGetCurrentPattern(InvokePattern.Pattern, out pat)) return false;
                        Task.Factory.StartNew(delegate { try { ((InvokePattern)pat).Invoke(); } catch { } }).Wait(3000); return true;
                    }
                    return PostMessage(d.Hwnd, 0x0111, (IntPtr)d.Buttons[i].Key, d.ButtonHwnds[i]); // WM_COMMAND, BN_CLICKED
                }
            if (string.Equals(button, "close", StringComparison.OrdinalIgnoreCase)) return PostMessage(d.Hwnd, 0x0010, IntPtr.Zero, IntPtr.Zero); // WM_CLOSE
            return false;
        }
    }

    [ComImport, Guid("00000016-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IOleMessageFilter
    {
        [PreserveSig] int HandleInComingCall(int dwCallType, IntPtr hTaskCaller, int dwTickCount, IntPtr lpInterfaceInfo);
        [PreserveSig] int RetryRejectedCall(IntPtr hTaskCallee, int dwTickCount, int dwRejectType);
        [PreserveSig] int MessagePending(IntPtr hTaskCallee, int dwTickCount, int dwPendingType);
    }
    class RetryFilter : IOleMessageFilter
    {
        public int HandleInComingCall(int a, IntPtr b, int c, IntPtr d) { return 0; }
        // busy: retry for the running call's own time limit, at most 60 s (DESIGN I2: a 10 s call no longer holds the COM thread for 60 s
        // while SOLIDWORKS stays busy). Set by Sw.Work before each job; the COM thread runs one job at a time.
        public static volatile int LimitMs = 60000;
        public int RetryRejectedCall(IntPtr callee, int tick, int rejectType) { return rejectType == 2 && tick < LimitMs ? 250 : -1; }
        public int MessagePending(IntPtr a, int b, int c) { return 2; }
    }

    public static class Sw
    {
        [DllImport("ole32.dll")] static extern int GetRunningObjectTable(int reserved, out IRunningObjectTable prot);
        [DllImport("ole32.dll")] static extern int CreateBindCtx(int reserved, out IBindCtx ppbc);
        [DllImport("ole32.dll")] static extern int CoRegisterMessageFilter(IOleMessageFilter n, out IOleMessageFilter o);

        class Job { public string Name; public Func<object> F; public object Result; public Exception Err; public ManualResetEventSlim Done = new ManualResetEventSlim(false); public DateTime Start = DateTime.Now; public volatile bool Late; public int TimeoutMs = 60000; }
        static BlockingCollection<Job> queue = new BlockingCollection<Job>();
        static Thread worker; static volatile Job current; static Job late;
        static readonly object admit = new object();   // serve-http calls Run from several threads: start the worker and queue one job at a time
        static volatile SW.ISldWorks app; public static volatile int Pid;
        static volatile string lastCrash; // short note of the last crash this process saw, for calls made while SOLIDWORKS is down
        static readonly string Dir = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "sw-mcp");
        static readonly string PidFile = Path.Combine(Dir, "attached-pid.txt");

        public static string Describe(Exception e)
        {
            while (e is System.Reflection.TargetInvocationException && e.InnerException != null) e = e.InnerException;
            COMException c = e as COMException;
            if (c != null) return "COM error 0x" + c.ErrorCode.ToString("X8") + ": " + c.Message + (c.ErrorCode == ServerFaultCode ? " " + ServerFaultNote : "");
            if (e is InvalidCastException || e is NullReferenceException || e is ArgumentException) return e.GetType().Name + ": " + e.Message + FirstScriptFrame(e);
            return e.GetType().Name + ": " + e.Message + FirstScriptFrame(e);
        }
        static string FirstScriptFrame(Exception e)
        {
            try
            {
                foreach (StackFrame f in new StackTrace(e, true).GetFrames())
                    if (f.GetMethod() != null && f.GetMethod().DeclaringType != null && f.GetMethod().DeclaringType.Name == "__Script") return " (in script" + (f.GetFileLineNumber() > 0 ? " line " + f.GetFileLineNumber() : "") + ")";
            }
            catch { }
            return "";
        }

        // SLDWORKS processes in this server's own Windows session: the only ones it can attach to, since the Running Object Table is
        // per session. On a host with one signed-in user that is every SLDWORKS process.
        public static int[] RunningPids() { return Pids(true); }
        // SLDWORKS processes in other Windows sessions (another signed-in user, or the console while this server runs over RDP).
        public static int[] OtherSessionPids() { return Pids(false); }
        static int[] Pids(bool mine)
        {
            int me; using (Process self = Process.GetCurrentProcess()) me = self.SessionId;
            List<int> r = new List<int>();
            // Each Process holds a native handle until disposed: this runs before every tool call and every 2 s in sw_status wait_s.
            foreach (Process p in Process.GetProcessesByName("SLDWORKS")) { try { int s; try { s = p.SessionId; } catch { s = me; } if ((s == me) == mine) r.Add(p.Id); } finally { p.Dispose(); } }
            return r.ToArray();
        }

        // ------------------------------------------------------------ crash detection
        // HRESULTs a call gets when the SOLIDWORKS process is gone. RPC_E_DISCONNECTED and RPC_E_SERVERFAULT also occur while
        // SOLIDWORKS lives (stale object, internal exception), so a crash is only reported when the attached process has exited.
        static readonly int[] DeadCodes = { unchecked((int)0x800706BA), unchecked((int)0x800706BE), unchecked((int)0x800706BF), unchecked((int)0x80010108), unchecked((int)0x80010012), unchecked((int)0x80010007), unchecked((int)0x80010105) };
        public const int ServerFaultCode = unchecked((int)0x80010105); // RPC_E_SERVERFAULT: an exception inside SOLIDWORKS while it served the call
        public const string ServerFaultNote = "(RPC_E_SERVERFAULT: SOLIDWORKS raised an internal error while serving the call. It may now be unstable: the user should save other open work before continuing.)";

        public static int ComCode(Exception e)
        {
            for (int i = 0; e != null && i < 10; i++, e = e.InnerException) { COMException c = e as COMException; if (c != null) return c.ErrorCode; }
            return 0;
        }
        // SOLIDWORKS is alive but raised an internal error: do not rebuild, roll back or keep reading after this.
        public static bool ServerFault(Exception e) { return ComCode(e) == ServerFaultCode && !PidGone(); }

        static bool Alive(int pid)
        {
            Process p; try { p = Process.GetProcessById(pid); } catch { return false; }
            using (p)
            {
                try { if (!string.Equals(p.ProcessName, "SLDWORKS", StringComparison.OrdinalIgnoreCase)) return false; } catch { return false; }
                try { return !p.HasExited; } catch { return true; }
            }
        }

        // The SOLIDWORKS process this server attached to has exited.
        public static bool PidGone() { int p = Pid; return p != 0 && !Alive(p); }

        // True when e (or the state of the process) says SOLIDWORKS died under the call. Waits a moment for a dying process to exit,
        // but only once per 10 s for the same process, so many failing reads in a row (sketch segments) do not each wait 3 s.
        static DateTime livedAfterWait = DateTime.MinValue; static int livedAfterWaitPid;
        public static bool LooksDead(Exception e)
        {
            if (e is CrashException || PidGone()) return true;
            if (Array.IndexOf(DeadCodes, ComCode(e)) < 0) return false;
            int pid = Pid; if (pid == livedAfterWaitPid && (DateTime.Now - livedAfterWait).TotalSeconds < 10) return PidGone();
            DateTime t0 = DateTime.Now; while (!PidGone() && (DateTime.Now - t0).TotalMilliseconds < 3000) Thread.Sleep(200);
            if (PidGone()) return true;
            livedAfterWaitPid = pid; livedAfterWait = DateTime.Now; return false;
        }

        // Builds the crash message, writes it to server.log and drops the dead connection. Never starts SOLIDWORKS.
        public static string CrashReport(string tool)
        {
            int pid = Pid; string when = DateTime.Now.ToString("HH:mm:ss");
            string text = "SOLIDWORKS CRASHED (or was closed) during " + tool + " (noticed at " + when + "; process " + pid + (PidGone() ? " is gone" : "") + "). " + CrashLines(null) +
                UserRestarts + " Work that was not saved in that session is lost.";
            lastCrash = "it crashed (or was closed) during " + tool + " at " + when;
            Program.Log("CRASH " + text.Replace("\r", "").Replace("\n", " | "));
            Forget();
            return text;
        }

        // "SOLIDWORKS 2027" etc. under %APPDATA%\SOLIDWORKS: the newest one that has a performance log.
        static string PerfLogPath()
        {
            string root = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData), "SOLIDWORKS"); if (!Directory.Exists(root)) return null;
            string best = null; int year = 0;
            foreach (string d in Directory.GetDirectories(root))
            {
                Match m = Regex.Match(Path.GetFileName(d), @"^SOLIDWORKS (\d{4})$"); if (!m.Success) continue;
                int y = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture); if (y > year && File.Exists(Path.Combine(d, "SolidWorksPerformance.log"))) { year = y; best = d; }
            }
            return best == null ? null : Path.Combine(best, "SolidWorksPerformance.log");
        }

        // The last crash block of SolidWorksPerformance.log: the <EXCEPTION> line, the first <AD5> entries and the minidump.
        public static string CrashLines(string logPath)
        {
            try
            {
                if (logPath == null) logPath = PerfLogPath();
                if (logPath == null || !File.Exists(logPath)) return "No SolidWorksPerformance.log was found under %APPDATA%\\SOLIDWORKS.";
                string text;
                using (FileStream fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    fs.Seek(Math.Max(0, fs.Length - 262144), SeekOrigin.Begin);
                    using (StreamReader r = new StreamReader(fs, Encoding.UTF8)) text = r.ReadToEnd();
                }
                string[] lines = text.Replace("\r", "").Split('\n'); string wt = File.GetLastWriteTime(logPath).ToString("yyyy-MM-dd HH:mm:ss");
                int s = -1; for (int i = lines.Length - 1; i >= 0; i--) if (lines[i].TrimStart().StartsWith("<SWEXH>", StringComparison.Ordinal)) { s = i; break; }
                if (s < 0) return "No crash record (<SWEXH>) in " + logPath + " (last written " + wt + "): SOLIDWORKS was probably closed normally, or it was restarted and archived the old log under %LOCALAPPDATA%\\SolidWorks\\CXPA.";
                string exc = null, dump = null; List<string> ad5 = new List<string>();
                for (int i = s; i < lines.Length && i < s + 80; i++)
                {
                    string l = lines[i].Trim(); if (l.StartsWith("</SWEXH>", StringComparison.Ordinal)) break;
                    if (l.StartsWith("<EXCEPTION>", StringComparison.Ordinal)) exc = l.Substring(11).Trim().Trim('"');
                    else if (l.StartsWith("<MINIDUMP>", StringComparison.Ordinal)) dump = l.Replace("<MINIDUMP>", "").Replace("</MINIDUMP>", "").Trim().Trim('"');
                    else if (l.StartsWith("<AD5>", StringComparison.Ordinal)) foreach (string p in l.Substring(5).Split(';')) if (p.Trim().Length > 0 && ad5.Count < 6) ad5.Add(p.Trim());
                }
                StringBuilder sb = new StringBuilder("Crash record in " + logPath + " (last written " + wt + "):");
                if (exc != null) sb.Append("\n  exception: " + exc);
                if (ad5.Count > 0) sb.Append("\n  last notifications (AD5): " + string.Join("; ", ad5.ToArray()));
                if (dump != null) { string f = FindDump(dump); sb.Append("\n  minidump " + dump + (f != null ? ": " + f + " (" + new FileInfo(f).Length + " bytes)" : "")); }
                return sb.ToString();
            }
            catch (Exception e) { return "Could not read the SOLIDWORKS performance log: " + e.Message; }
        }
        static string FindDump(string id)
        {
            try
            {
                string root = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "SolidWorks", "CXPD");
                if (!Directory.Exists(root) || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
                string[] f = Directory.GetFiles(root, id + ".dmp", SearchOption.AllDirectories); return f.Length > 0 ? f[0] : null;
            }
            catch { return null; }
        }

        // For sw_status: the SOLIDWORKS this server (or an earlier sw-mcp process) last attached to is gone. Null when not.
        public static string LostNote()
        {
            int pid = Pid; if (pid == 0) pid = FilePid();
            if (pid == 0 || Alive(pid)) return null;
            return "SOLIDWORKS CRASHED (or was closed): process " + pid + ", which sw-mcp last attached to, is no longer running. " + CrashLines(null) + "\n";
        }
        // The pid in attached-pid.txt, written by this or an earlier sw-mcp process at its last attach (0 if none).
        static int FilePid()
        {
            int pid = 0; try { if (File.Exists(PidFile)) int.TryParse(File.ReadAllText(PidFile).Trim(), out pid); } catch { } return pid;
        }
        const string UserRestarts = "\nThis server does not restart SOLIDWORKS: the user starts it again, then call sw_status. Do not use sw_session start for this.";

        // ------------------------------------------------------------ calls on the COM thread
        // Runs f on the COM thread. If SOLIDWORKS does not answer in time (usually a modal dialog), reports what is blocking and leaves the call pending.
        public static object Run(string name, int timeoutMs, Func<object> f)
        {
            Job c = current;
            if (c != null && !c.Done.IsSet) c.Done.Wait(2500); // a call that was just unblocked usually finishes within a moment
            if (c != null && !c.Done.IsSet)
            {
                if (PidGone()) throw new CrashException(CrashReport(c.Name));
                throw new BlockedException("SOLIDWORKS is still busy with the earlier call '" + c.Name + "' (" + (int)(DateTime.Now - c.Start).TotalSeconds + " s). " + BlockingText() +
                    " Use sw_dialog to answer a dialog, then retry. sw_status {\"wait_s\": 120} waits up to that many seconds for the earlier call and shows its result.");
            }
            // D5b: a tracked call first compares the active part with its last snapshot (CHANGED IN SOLIDWORKS SINCE heads the result) and
            // ends by writing the snapshot, inside the same job, so nothing can run on the COM thread between the compare and the call.
            Func<object> run = f; string tracked = name;
            if (Changes.Tracks(name)) run = delegate { return Changes.Around(tracked, f); };
            Job j = new Job(); j.Name = name; j.F = run; j.TimeoutMs = timeoutMs;
            lock (admit)
            {
                // Review 2026-12-12: two threads both saw no worker (two COM threads) or both queued, leaving current on the job that
                // ended first while the other still ran. Checked again here, where only one caller is at a time.
                if (worker == null) { worker = new Thread(Work); worker.IsBackground = true; worker.SetApartmentState(ApartmentState.STA); worker.Name = "sw-com"; worker.Start(); }
                Job busy = current;
                if (busy != null && !busy.Done.IsSet)
                    throw new BlockedException("SOLIDWORKS is busy with the call '" + busy.Name + "', which started a moment ago from another client of this server. Retry when it ends; sw_status {\"wait_s\": 60} waits for it.");
                current = j; queue.Add(j);
            }
            if (!j.Done.Wait(timeoutMs))
            {
                if (PidGone()) throw new CrashException(CrashReport(name));
                j.Late = true; Interlocked.Exchange(ref late, j);
                throw new BlockedException(LateText(name, timeoutMs));
            }
            if (j.Err != null)
            {
                Exception e = j.Err; while (e is System.Reflection.TargetInvocationException && e.InnerException != null) e = e.InnerException;
                if (e is CrashException) throw new CrashException(e.Message);
                if (LooksDead(e)) throw new CrashException(CrashReport(name));
                throw new Exception(Describe(j.Err), j.Err);
            }
            return j.Result;
        }

        // The answer to a call that outlived its time limit. The call is not stopped (a COM call into SOLIDWORKS cannot be cancelled): it
        // goes on running on the COM thread, its result is kept for sw_status (TakeLateResult), and every other call is refused as busy
        // until it ends. sw_exec keeps its 120 s default (src/Exec.cs, ExecTimeoutMs): while a call waits, the stdio server answers
        // nothing else, so a script stopped by a modal dialog can be answered (sw_dialog) only after the limit; a longer default would
        // lengthen that wait for every script, while a long build can pass timeout_s (up to 600 s).
        static string LateText(string name, int timeoutMs)
        {
            return "'" + name + "' has not returned after " + (timeoutMs / 1000) + " s, its time limit, and is still running inside SOLIDWORKS: the server stopped waiting, " +
                "but the call was not stopped. " + BlockingText() + " If a dialog is listed, answer it with sw_dialog. " +
                "Its result is kept: when the call ends, sw_status shows it once, and sw_status {\"wait_s\": 120} waits up to that many seconds (600 at most) " +
                "and returns as soon as the result is there or a dialog opens. Until then other calls are refused as busy (sw_status and sw_dialog still answer). " +
                "Long work needs a larger timeout_s, up to 600 s" + (name == "sw_exec" ? "; a script that fails after its time limit is not rolled back, as an unattended rollback could delete work done in the meantime." : ".");
        }

        // The call running now on the COM thread has outlived its time limit (the caller was told it is pending).
        public static bool CurrentJobLate() { Job c = current; return c != null && c.Late; }
        // A job is on the COM thread now (the driver lock keeps its hold until it ends; src/Driver.cs).
        public static bool JobRunning() { Job c = current; return c != null && !c.Done.IsSet; }

        // On exit: give a running call a few seconds to finish, so it can switch CommandInProgress off again.
        public static void Shutdown(int ms)
        {
            Job c = current;
            if (c != null && !c.Done.IsSet && !c.Done.Wait(ms))
                Program.Log("exit while '" + c.Name + "' is still pending (" + (int)(DateTime.Now - c.Start).TotalSeconds + " s); if SOLIDWORKS finishes it later, CommandInProgress stays on until the next sw-mcp call switches it off");
        }

        public static string BlockingText()
        {
            List<string> parts = new List<string>();
            foreach (int pid in RunningPids())
            {
                foreach (DialogInfo d in Win.Dialogs(pid)) parts.Add("Open dialog " + d);
                if (!Win.MainWindowEnabled(pid) && parts.Count == 0) { List<string> ow = Win.OtherWindows(pid); parts.Add("The SOLIDWORKS window is disabled by a modal window" + (ow.Count > 0 ? ": " + string.Join(", ", ow.ToArray()) : "") + ". Use sw_dialog action screenshot to see it."); }
            }
            return parts.Count == 0 ? "No dialog is visible; SOLIDWORKS may be computing." : string.Join(" ", parts.ToArray());
        }

        // Result of a call that timed out earlier and has since finished (shown once by sw_status).
        public static string TakeLateResult()
        {
            // Taken once: two sw_status calls under serve-http (they take no driver lock) may ask at the same time, and a newer late
            // call may replace this one meanwhile; only the caller whose exchange clears this very job shows it.
            Job j = late; if (j == null || !j.Done.IsSet) return null;
            if (Interlocked.CompareExchange(ref late, null, j) != j) return null;
            string text; ToolResult tr = j.Result as ToolResult;
            if (j.Err != null) text = "FAILED " + Describe(j.Err);
            else if (tr != null) { StringBuilder sb = new StringBuilder(); foreach (object o in tr.Content) { Dictionary<string, object> c = o as Dictionary<string, object>; if (c != null && (string)c["type"] == "text") sb.Append(c["text"]).Append('\n'); } text = sb.ToString().TrimEnd(); }
            else text = Convert.ToString(j.Result);
            return "Earlier call '" + j.Name + "' finished after its time limit. Its result:\n" + text;
        }
        public static bool WaitPending(int ms) { Job c = current; return c == null || c.Done.Wait(ms); }
        public static string PendingText()
        {
            Job c = current; return c != null && !c.Done.IsSet ? "pending call '" + c.Name + "' for " + (int)(DateTime.Now - c.Start).TotalSeconds + " s" : null;
        }

        static void Work()
        {
            IOleMessageFilter old; CoRegisterMessageFilter(new RetryFilter(), out old);
            foreach (Job j in queue.GetConsumingEnumerable())
            {
                RetryFilter.LimitMs = Math.Min(60000, Math.Max(2000, j.TimeoutMs));
                try { j.Result = j.F(); } catch (Exception e) { j.Err = e; }
                j.Done.Set();
            }
        }

        // ------------------------------------------------------------ CommandInProgress
        // One writer, balanced: true once when the outermost guarded call starts, false once when it ends. The value found is
        // never written back, so a flag left on by a dead client or another server cannot stick. Only touched on the COM thread.
        static int guardDepth;
        public static string GuardFoundOn; // where the flag was found already on, for sw_status
        public static void GuardEnter(string tool)
        {
            if (guardDepth++ != 0) return;
            try
            {
                SW.ISldWorks a = App; bool was = false; try { was = a.CommandInProgress; } catch { }
                if (was) { GuardFoundOn = "'" + tool + "' at " + DateTime.Now.ToString("HH:mm:ss"); Program.Log("CommandInProgress was already ON at the start of " + tool + " (left on by another client or an unfinished call)"); }
                // Options an earlier call could not put back (SOLIDWORKS was busy, or the server died) are retried at every outermost call.
                if (Prefs.HasPending()) { string r = Prefs.RestorePending(a); if (r != null) Program.Log(r); }
                a.CommandInProgress = true;
            }
            catch (CrashException) { guardDepth--; throw; }
            catch { }
        }
        public static void GuardExit()
        {
            if (guardDepth <= 0) { guardDepth = 0; return; }
            if (--guardDepth != 0) return;
            SW.ISldWorks a = app; if (a == null) return;
            try { a.CommandInProgress = false; } catch { }
        }
        // Outside guarded calls the flag must be off, so SOLIDWORKS can finish its own UI work (used before a settle pause).
        public static void EnsureGuardOff()
        {
            SW.ISldWorks a = app; if (guardDepth != 0 || a == null) return;
            try { if (a.CommandInProgress) { a.CommandInProgress = false; GuardFoundOn = "a pause between calls at " + DateTime.Now.ToString("HH:mm:ss"); Program.Log("CommandInProgress was ON between calls; switched off"); } } catch { }
        }

        // Only call on the COM thread (inside Run).
        public static SW.ISldWorks App
        {
            get
            {
                SW.ISldWorks a = app;
                if (a != null)
                {
                    try { a.GetProcessID(); return a; }
                    catch
                    {
                        app = null;
                        if (PidGone())
                        {
                            if (RunningPids().Length == 0) throw new CrashException(CrashReport("the time since the previous call"));
                            // Another SOLIDWORKS is already running: the old one was closed (or crashed) and started again between calls.
                            // Nothing is run on the new session in this call, so a call meant for the old session's documents cannot hit the new one's.
                            string t = "SOLIDWORKS WAS RESTARTED since the previous call: process " + Pid + ", which this server was using, has exited (closed or crashed), and another SOLIDWORKS is running now. Nothing was run. " +
                                "The old session's documents and unsaved work are gone; if it crashed, its record is archived under %LOCALAPPDATA%\\SolidWorks\\CXPA. Call sw_status to see the new session, then repeat the call if it still applies.";
                            Program.Log("RESTART " + t); lastCrash = null;
                            throw new CrashException(t);
                        }
                    }
                }
                IRunningObjectTable rot; IBindCtx ctx; IEnumMoniker en;
                GetRunningObjectTable(0, out rot); CreateBindCtx(0, out ctx); rot.EnumRunning(out en);
                IMoniker[] m = new IMoniker[1];
                while (en.Next(1, m, IntPtr.Zero) == 0)
                {
                    string n = null; try { m[0].GetDisplayName(ctx, null, out n); } catch { continue; }
                    if (n == null || !n.StartsWith("SolidWorks_PID_")) continue;
                    object o; rot.GetObject(m[0], out o); a = (SW.ISldWorks)o; int pid; int.TryParse(n.Substring(15), out pid);
                    int was = Pid; app = a; Pid = pid; lastCrash = null;
                    try { Directory.CreateDirectory(Dir); File.WriteAllText(PidFile, pid.ToString(CultureInfo.InvariantCulture)); } catch { }
                    if (was != pid)
                    {
                        Program.Log("attached to SOLIDWORKS pid " + pid + (was != 0 ? " (previous pid " + was + ")" : ""));
                        // Unsaved documents are known by title only, and a new session reuses titles (Part1...): drop them all.
                        Session.Created.ForgetTitles();
                        string r = Prefs.RestorePending(a); if (r != null) Program.Log(r);
                    }
                    return a;
                }
                if (lastCrash != null) throw new CrashException("SOLIDWORKS is not running: " + lastCrash + ". sw_status shows the crash record." + UserRestarts);
                // A fresh sw-mcp process after a crash: the pid file still names the SOLIDWORKS an earlier process was attached to.
                int fp = FilePid();
                if (fp != 0 && !Alive(fp)) throw new CrashException("SOLIDWORKS is not running. SOLIDWORKS CRASHED (or was closed): process " + fp + ", which sw-mcp last attached to, has exited. " + CrashLines(null) + UserRestarts);
                throw new Exception("SOLIDWORKS is not running (no SolidWorks_PID_ entry in the Running Object Table). Start it, or use sw_session start.");
            }
        }
        public static void Forget() { app = null; }
        public static bool LaunchComplete()
        {
            try
            {
                IRunningObjectTable rot; IBindCtx ctx; IEnumMoniker en;
                GetRunningObjectTable(0, out rot); CreateBindCtx(0, out ctx); rot.EnumRunning(out en);
                IMoniker[] m = new IMoniker[1];
                while (en.Next(1, m, IntPtr.Zero) == 0) { string n = null; try { m[0].GetDisplayName(ctx, null, out n); } catch { continue; } if (n != null && n.StartsWith("SolidWorks_LaunchComplete_PID_")) return true; }
            }
            catch { }
            return false;
        }

        public static SW.IModelDoc2 Doc { get { return App.ActiveDoc as SW.IModelDoc2; } }
        public static SW.IModelDoc2 RequireDoc() { SW.IModelDoc2 d = Doc; if (d == null) throw new Exception("No document is open in SOLIDWORKS."); return d; }
    }

    // SOLIDWORKS options a call changes for its own duration. Each original value is written to pref-restore.txt before it is
    // changed and removed after it is put back; if the server or SOLIDWORKS dies in between, the next attach restores it.
    public static class Prefs
    {
        static readonly string FileName = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "sw-mcp", "pref-restore.txt");
        static List<string> Read() { try { return File.Exists(FileName) ? new List<string>(File.ReadAllLines(FileName)) : new List<string>(); } catch { return new List<string>(); } }
        public static bool HasPending() { try { return File.Exists(FileName); } catch { return false; } } // the file is deleted when it would be empty
        static void Write(List<string> l)
        {
            try { if (l.Count == 0) { if (File.Exists(FileName)) File.Delete(FileName); } else { Directory.CreateDirectory(Path.GetDirectoryName(FileName)); File.WriteAllLines(FileName, l.ToArray()); } } catch { }
        }
        // kind: t = application toggle (value 1/0), d = application double, i = application integer.
        public static void Remember(string kind, int id, string value)
        {
            List<string> l = Read(); string key = kind + " " + id + " "; foreach (string s in l) if (s.StartsWith(key, StringComparison.Ordinal)) return; // keep the first, original value
            l.Add(key + value); Write(l);
        }
        public static void Restored(string kind, int id)
        {
            List<string> l = Read(); string key = kind + " " + id + " "; if (l.RemoveAll(delegate(string s) { return s.StartsWith(key, StringComparison.Ordinal); }) > 0) Write(l);
        }
        // Sets one option and reads it back. An option set while SOLIDWORKS is still finishing a blocked call (a modal dialog just
        // closed) can be dropped without an error (2026-12-11: toggles 10 and 100 stayed off after an "restored" log line), so a
        // value counts as put back only when the read-back matches; otherwise its entry stays for the next call to retry.
        public static bool Put(SW.ISldWorks app, string kind, int id, string value)
        {
            if (kind == "t") { bool v = value == "1"; app.SetUserPreferenceToggle(id, v); return app.GetUserPreferenceToggle(id) == v; }
            if (kind == "d") { double v = double.Parse(value, CultureInfo.InvariantCulture); app.SetUserPreferenceDoubleValue(id, v); return Math.Abs(app.GetUserPreferenceDoubleValue(id) - v) < 1e-9; }
            if (kind == "i") { int v = int.Parse(value, CultureInfo.InvariantCulture); app.SetUserPreferenceIntegerValue(id, v); return app.GetUserPreferenceIntegerValue(id) == v; }
            return false;
        }
        // Put, then drop the pending entry if the value held. Used by sw_exec's finally.
        public static void PutBack(SW.ISldWorks app, string kind, int id, string value) { try { if (Put(app, kind, id, value)) Restored(kind, id); } catch { } }
        public static string RestorePending(SW.ISldWorks app)
        {
            List<string> l = Read();
            if (l.Count == 0) { try { if (File.Exists(FileName) && new FileInfo(FileName).Length == 0) File.Delete(FileName); } catch { } return null; } // an unreadable file is kept
            List<string> done = new List<string>(), left = new List<string>();
            foreach (string s in l)
            {
                string[] p = s.Split(' '); int id;
                if (p.Length < 3 || !int.TryParse(p[1], out id)) continue;
                bool ok = false; try { ok = Put(app, p[0], id, p[2]); } catch { }
                if (ok) done.Add(s); else left.Add(s);
            }
            Write(left);
            return (done.Count > 0 ? "restored SOLIDWORKS options left changed by an interrupted call: " + string.Join(", ", done.ToArray()) : "SOLIDWORKS options left changed by an interrupted call") +
                (left.Count > 0 ? (done.Count > 0 ? "; " : ": ") + "not yet restored (retried at the next call): " + string.Join(", ", left.ToArray()) : "");
        }
    }
}
