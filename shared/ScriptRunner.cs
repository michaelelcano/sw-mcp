// Compiled into BOTH sw-mcp.exe (out-of-process sw_exec) and SwMcpHost.dll (in-process sw_exec, inside SOLIDWORKS):
// the identifiers of the host, the contract with the generated script wrapper (Exec.cs builds its source), the runner that
// executes a compiled script, and the JSON the two sides exchange. Keep it small and stable: a SwMcpHost.dll loaded in
// SOLIDWORKS is only replaced when SOLIDWORKS restarts (a .NET assembly cannot be unloaded). C# 5.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Web.Script.Serialization;
using SolidWorks.Interop.sldworks;

namespace SwMcp.Shared
{
    public static class HostIds
    {
        public const string AddinClsid = "DB1473F5-AF7B-48DE-BFB8-0716509ABC1E";      // SwMcpHost.HostAddin (RegAsm /codebase, SOLIDWORKS AddIns key)
        public const string HostIid = "C8F69972-6D03-4C08-BAA9-B8B280265496";         // ISwMcpHost (IDispatch; no type library needed)
        public const string HostObjectClsid = "A24D68E2-1058-4BDD-889D-811255EFC365"; // SwMcpHost.HostObject (not creatable; reached through the ROT)
        public const string ProgId = "SwMcp.Host";
        public const string MonikerPrefix = "SwMcpHost_PID_";  // + SOLIDWORKS process id; item moniker in the Running Object Table
        public const string MonikerDelimiter = "!";
        public const int Protocol = 2;                         // bumped when the Run/Rollback JSON or the script contract changes
        public const string Version = "1.1.0";                 // 1.1.0: calls dispatched by COM on the main thread (no relay); sketch closed after every script
        // The generated script: public static class __Script { __Init(object app, object doc, StringBuilder out); object __Run(); __Done(); },
        // a top-level exception class __ScriptFail thrown by Fail(), and #line file names "code" and "members".
        public const string ScriptType = "__Script", InitMethod = "__Init", RunMethod = "__Run", DoneMethod = "__Done", FailType = "__ScriptFail";
        public const string CodeFile = "code", MembersFile = "members";
        public const string DllName = "SwMcpHost.dll";
    }

    public static class HostJson
    {
        static JavaScriptSerializer New() { JavaScriptSerializer j = new JavaScriptSerializer(); j.MaxJsonLength = int.MaxValue; j.RecursionLimit = 50; return j; }
        public static string Write(object o) { return New().Serialize(o); }
        public static Dictionary<string, object> Read(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Trim() == "null") return new Dictionary<string, object>();
            Dictionary<string, object> d = New().Deserialize<Dictionary<string, object>>(s);
            return d ?? new Dictionary<string, object>();
        }
        public static string S(Dictionary<string, object> d, string k) { object o; return d != null && d.TryGetValue(k, out o) && o != null ? Convert.ToString(o, CultureInfo.InvariantCulture) : null; }
        public static bool B(Dictionary<string, object> d, string k) { object o; if (d == null || !d.TryGetValue(k, out o) || o == null) return false; if (o is bool) return (bool)o; string s = Convert.ToString(o, CultureInfo.InvariantCulture).ToLowerInvariant(); return s == "true" || s == "1"; }
        public static long L(Dictionary<string, object> d, string k, long def) { object o; try { return d != null && d.TryGetValue(k, out o) && o != null ? Convert.ToInt64(o, CultureInfo.InvariantCulture) : def; } catch { return def; } }
        public static List<int> Ints(Dictionary<string, object> d, string k)
        {
            List<int> r = new List<int>(); object o; if (d == null || !d.TryGetValue(k, out o) || o == null || o is string) return r;
            IEnumerable e = o as IEnumerable; if (e == null) return r;
            foreach (object x in e) { try { r.Add(Convert.ToInt32(x, CultureInfo.InvariantCulture)); } catch { } }
            return r;
        }
        // Last resort when even the serializer fails: hand-built host_error (and corrupted) fields.
        public static string ErrorJson(string message) { return ErrorJson(message, false); }
        public static string ErrorJson(string message, bool corrupted)
        {
            StringBuilder sb = new StringBuilder("{\"host_error\":\"");
            foreach (char c in message ?? "") { if (c == '"' || c == '\\') sb.Append('\\').Append(c); else if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4")); else sb.Append(c); }
            return sb.Append(corrupted ? "\",\"corrupted\":true}" : "\"}").ToString();
        }
    }

    // What running one script produced. Error (the exception object) only exists in the process that ran the script.
    // SketchLeftOpen: a sketch was open when the script ended (the host then closes it in the same call; SketchClosed says whether
    // that worked). FaultIn: where an access violation or native exception was caught ("script", or the host's own step after it).
    public class ScriptOutcome
    {
        public string Output = "", Returned, ErrorType, ErrorMessage, Where = "", Helper, HostError, SketchNote, FaultIn;
        public bool Failed, IsFail, IsCom, Corrupted, SketchClosed, SketchLeftOpen;
        public int HResult, Line;
        public long Ms;
        public Exception Error;

        public Dictionary<string, object> ToDict()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["output"] = Output ?? ""; d["returned"] = Returned; d["failed"] = Failed; d["is_fail"] = IsFail; d["is_com"] = IsCom; d["corrupted"] = Corrupted;
            d["error_type"] = ErrorType; d["error_message"] = ErrorMessage; d["hresult"] = HResult; d["line"] = Line; d["where"] = Where ?? ""; d["helper"] = Helper;
            d["ms"] = Ms; d["host_error"] = HostError; d["sketch_closed"] = SketchClosed; d["sketch_note"] = SketchNote;
            d["sketch_left_open"] = SketchLeftOpen; d["fault_in"] = FaultIn;
            return d;
        }
        public static ScriptOutcome FromDict(Dictionary<string, object> d)
        {
            ScriptOutcome o = new ScriptOutcome();
            o.Output = HostJson.S(d, "output") ?? ""; o.Returned = HostJson.S(d, "returned"); o.Failed = HostJson.B(d, "failed"); o.IsFail = HostJson.B(d, "is_fail");
            o.IsCom = HostJson.B(d, "is_com"); o.Corrupted = HostJson.B(d, "corrupted"); o.ErrorType = HostJson.S(d, "error_type"); o.ErrorMessage = HostJson.S(d, "error_message");
            o.HResult = (int)HostJson.L(d, "hresult", 0); o.Line = (int)HostJson.L(d, "line", 0); o.Where = HostJson.S(d, "where") ?? ""; o.Helper = HostJson.S(d, "helper");
            o.Ms = HostJson.L(d, "ms", 0); o.HostError = HostJson.S(d, "host_error"); o.SketchClosed = HostJson.B(d, "sketch_closed"); o.SketchNote = HostJson.S(d, "sketch_note");
            o.SketchLeftOpen = HostJson.B(d, "sketch_left_open"); o.FaultIn = HostJson.S(d, "fault_in");
            return o;
        }
        // "Fail: message", "COM error 0x80004005: message" or "NullReferenceException: message".
        public string ErrorText()
        {
            if (!Failed) return null;
            if (IsFail) return "Fail: " + ErrorMessage;
            if (IsCom) return "COM error 0x" + HResult.ToString("X8") + ": " + ErrorMessage;
            return (ErrorType ?? "Exception") + ": " + ErrorMessage;
        }
    }

    public static class ScriptRunner
    {
        // Runs a compiled script: __Init(app, doc, output), __Run(), __Done(). Never throws. Access violations and other native
        // exceptions are caught too (HandleProcessCorruptedStateExceptions): inside SOLIDWORKS an exception that escaped would
        // take SOLIDWORKS down; it is reported as Corrupted instead, and the caller must not touch the model further.
        [HandleProcessCorruptedStateExceptions, SecurityCritical]
        public static ScriptOutcome Run(Assembly asm, object app, object doc)
        {
            ScriptOutcome o = new ScriptOutcome(); StringBuilder output = new StringBuilder(); Stopwatch w = Stopwatch.StartNew();
            MethodInfo done = null; object ret = null; bool ran = false;
            try
            {
                Type t = asm == null ? null : asm.GetType(HostIds.ScriptType);
                MethodInfo init = t == null ? null : t.GetMethod(HostIds.InitMethod, BindingFlags.Public | BindingFlags.Static);
                MethodInfo run = t == null ? null : t.GetMethod(HostIds.RunMethod, BindingFlags.Public | BindingFlags.Static);
                done = t == null ? null : t.GetMethod(HostIds.DoneMethod, BindingFlags.Public | BindingFlags.Static);
                if (init == null || run == null || run.ReturnType != typeof(object) || run.GetParameters().Length != 0)
                    o.HostError = "the assembly is not an sw-mcp script (" + HostIds.ScriptType + "." + HostIds.InitMethod + " / " + HostIds.RunMethod + " missing); it was built by a different sw-mcp version";
                else
                {
                    bool initOk = false;
                    try { init.Invoke(null, new object[] { app, doc, output }); initOk = true; }
                    catch (TargetInvocationException tie) { Record(o, tie.InnerException ?? tie, asm); o.Where = "wrapper"; }
                    if (initOk)
                    {
                        // A delegate, not MethodInfo.Invoke: the exception arrives unwrapped with the script's own stack frames.
                        Func<object> f = (Func<object>)Delegate.CreateDelegate(typeof(Func<object>), run);
                        ran = true;
                        ret = f();
                    }
                }
            }
            catch (Exception ex) { Record(o, ex, asm); if (!ran) o.Where = "wrapper"; }
            o.Ms = w.ElapsedMilliseconds;
            if (!o.Failed && o.HostError == null && ret != null)
            {
                try { o.Returned = Show(ret); } catch (Exception ex) { o.Returned = "(the returned value could not be read: " + ex.GetType().Name + ": " + ex.Message + ")"; }
            }
            try { if (done != null) done.Invoke(null, null); }
            catch (Exception x)
            {
                Exception inner = x is TargetInvocationException && x.InnerException != null ? x.InnerException : x;
                if (inner is AccessViolationException || inner is SEHException) { o.Corrupted = true; if (!o.Failed) { o.Failed = true; o.Error = inner; o.ErrorType = inner.GetType().Name; o.ErrorMessage = inner.Message; o.Where = "wrapper"; } }
            }
            try { o.Output = output.ToString(); } catch { o.Output = ""; }
            return o;
        }

        static void Record(ScriptOutcome o, Exception ex, Assembly asm)
        {
            o.Failed = true; o.Error = ex;
            try
            {
                o.ErrorType = ex.GetType().Name; o.ErrorMessage = ex.Message;
                o.IsFail = ex.GetType().Name == HostIds.FailType;
                COMException c = ex as COMException; o.IsCom = c != null; o.HResult = c != null ? c.ErrorCode : ex.HResult;
                o.Corrupted = ex is AccessViolationException || ex is SEHException;
            }
            catch { }
            // The innermost frame in the script's own code or members gives the line; a helper of the wrapper above it is named.
            try
            {
                StackFrame[] frames = new StackTrace(ex, true).GetFrames();
                if (frames != null) foreach (StackFrame f in frames)
                {
                    MethodBase m = f.GetMethod(); if (m == null || asm == null || m.Module.Assembly != asm) continue;
                    string file = f.GetFileName() ?? ""; int line = f.GetFileLineNumber();
                    string where = file.EndsWith(HostIds.CodeFile, StringComparison.OrdinalIgnoreCase) ? "code" : file.EndsWith(HostIds.MembersFile, StringComparison.OrdinalIgnoreCase) ? "members" : "";
                    if (where == "") { if (o.Helper == null && m.Name != HostIds.RunMethod) o.Helper = PlainName(m.Name); continue; }
                    if (line > 0) { o.Line = line; o.Where = where; break; }
                }
            }
            catch { }
        }
        // "<print>b__0" (a lambda inside print) -> "print".
        static string PlainName(string n) { int a = n.IndexOf('<'), b = n.IndexOf('>'); return a == 0 && b > 1 ? n.Substring(1, b - 1) : n; }

        // A returned value as text: features by name and type, arrays element by element.
        public static string Show(object o)
        {
            if (o == null) return null;
            if (o is string) return (string)o;
            if (o is double) return ((double)o).ToString("R", CultureInfo.InvariantCulture);
            Array arr = o as Array; if (arr != null) { List<string> p = new List<string>(); foreach (object x in arr) p.Add(Show(x) ?? "null"); return "[" + string.Join(", ", p.ToArray()) + "]"; }
            if (o.GetType().IsCOMObject) { IFeature f = o as IFeature; return f != null ? "Feature '" + f.Name + "' [" + f.GetTypeName2() + "]" : "(COM object)"; }
            return Convert.ToString(o, CultureInfo.InvariantCulture);
        }
    }
}
