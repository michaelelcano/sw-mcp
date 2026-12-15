// sw_exec: compile a C# snippet with the in-box compiler and run it against the live session. When the SwMcpHost add-in is
// loaded (addin\HostAddin.cs) the script runs INSIDE SOLIDWORKS as one call on its main thread, so SOLIDWORKS cannot return to its
// message loop between the script's API calls (the 2027 SP0 crash of 2026-12-10), and a sketch left open is closed in that same
// call; otherwise it runs out of process, as before, and scripts that open or edit sketches are refused unless
// allow_out_of_process_sketch is true.
using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CSharp;
using SolidWorks.Interop.sldworks;
using SwMcp.Shared;

namespace SwMcp
{
    public static partial class Tools
    {
        // The generated script. Self-contained: it references only the Framework and the SOLIDWORKS interop assemblies, never
        // sw-mcp.exe, so it loads the same way inside SOLIDWORKS and in this process (and cannot reach Session.Created). The names
        // __Script, __Init, __Run, __Done, __ScriptFail and the #line file names "code" / "members" are the contract with
        // shared\ScriptRunner.cs (HostIds); a host loaded in SOLIDWORKS keeps its copy of that contract until SOLIDWORKS restarts.
        // The modeling library (lib\*.cs, namespace SwLib: Sk, Par, Ft, SkRead) is compiled into every script from the copies embedded
        // in sw-mcp.exe; its #line file names "lib/<file>" make the runner treat its frames as helpers, so a failure is reported at the
        // script line that called the library. SwLib.__ScriptFail keeps the runner's type name __ScriptFail.
        const string Head = @"
using System; using System.Collections.Generic; using System.Linq; using System.Text; using System.IO; using System.Globalization; using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks; using SolidWorks.Interop.swconst; using SwLib;
using Environment = System.Environment;
public static class __Script {
  public static ISldWorks app; public static IModelDoc2 doc; public static StringBuilder __out;
  public static void __Init(object a, object d, StringBuilder o) { app = (ISldWorks)a; doc = d as IModelDoc2; __out = o; SwLib.Ctx.Init(a, d, o); }
  public static void __Done() { app = null; doc = null; __out = null; SwLib.Ctx.Reset(); }
  static void print(object o) { __out.AppendLine(o == null ? ""null"" : (o is double ? ((double)o).ToString(""R"", CultureInfo.InvariantCulture) : (o is Array ? string.Join("", "", ((Array)o).Cast<object>().Select(x => Convert.ToString(x, CultureInfo.InvariantCulture)).ToArray()) : Convert.ToString(o, CultureInfo.InvariantCulture)))); }
  static void print(string f, object a0, params object[] rest) { object[] all = new object[rest.Length + 1]; all[0] = a0; Array.Copy(rest, 0, all, 1, rest.Length); __out.AppendLine(string.Format(CultureInfo.InvariantCulture, f, all)); }
  static double mm(double v) { return v / 1000.0; }
  static double deg(double v) { return v * Math.PI / 180.0; }
  static void Fail(string message) { throw new SwLib.__ScriptFail(message); }
  static IFeature Feat(string name) { IFeature f = doc.FirstFeature() as IFeature; while (f != null) { if (f.Name == name) return f; IFeature s = f.GetFirstSubFeature() as IFeature; while (s != null) { if (s.Name == name) return s; s = s.GetNextSubFeature() as IFeature; } f = f.GetNextFeature() as IFeature; } return null; }
  static List<IFace2> Faces() { List<IFace2> r = new List<IFace2>(); object[] bodies = ((IPartDoc)doc).GetBodies2(0, true) as object[]; if (bodies != null) foreach (object b in bodies) { object[] fs = ((IBody2)b).GetFaces() as object[]; if (fs != null) foreach (object f in fs) r.Add((IFace2)f); } return r; }
  static IFace2 PlanarFace(double nx, double ny, double nz) { double l = Math.Sqrt(nx * nx + ny * ny + nz * nz); nx /= l; ny /= l; nz /= l; IFace2 best = null; double bp = double.MinValue, ba = 0;
    foreach (IFace2 f in Faces()) { ISurface s = f.GetSurface() as ISurface; if (s == null || !s.IsPlane()) continue; double[] n = f.Normal as double[]; if (n == null || n[0] * nx + n[1] * ny + n[2] * nz < 0.999) continue; double[] b = f.GetBox() as double[]; double p = ((b[0] + b[3]) * nx + (b[1] + b[4]) * ny + (b[2] + b[5]) * nz) / 2; double a = f.GetArea(); if (p > bp + 1e-9 || (Math.Abs(p - bp) <= 1e-9 && a > ba)) { best = f; bp = p; ba = a; } } return best; }
  static bool Select(object entity) { return Select(entity, false); }
  static bool Select(object entity, bool append) { if (entity == null) return false; IFeature f = entity as IFeature; if (f != null) return f.Select2(append, 0); IEntity e = entity as IEntity; if (e != null) return e.Select4(append, null); ISketchSegment sg = entity as ISketchSegment; if (sg != null) return sg.Select4(append, null); ISketchPoint sp = entity as ISketchPoint; if (sp != null) return sp.Select4(append, null); return false; }
  public static object __Run() {
#line 1 ""code""
";
        const string Mid = @"
#line default
    ; return null; }
#line 1 ""members""
";
        const string Tail = @"
#line default
}";
        static string scriptDir; static int scriptN;
        const int ExecTimeoutMs = 120000;

        // Compiles code (+ members) into a uniquely named assembly in %TEMP%\sw-mcp-scripts. Returns null, or the error text
        // (nothing was run). Names are unique across sw-mcp processes: SOLIDWORKS keeps every script assembly it loaded, and a
        // second assembly with the same name would resolve to the first one.
        public static string CompileScript(string code, string members, out CompilerResults cr)
        {
            if (scriptDir == null)
            {
                scriptDir = Path.Combine(Path.GetTempPath(), "sw-mcp-scripts"); Directory.CreateDirectory(scriptDir);
                foreach (string f in Directory.GetFiles(scriptDir)) { try { if (File.GetLastWriteTime(f) < DateTime.Now.AddHours(-6)) File.Delete(f); } catch { } } // files SOLIDWORKS still holds stay
            }
            string src = Head + code + Mid + (members ?? "") + Tail;
            List<string> sources = new List<string>(); sources.Add(src); List<string> libNames = new List<string>();
            foreach (KeyValuePair<string, string> lf in LibSources()) { libNames.Add(lf.Key); sources.Add("#line 1 \"lib/" + lf.Key + "\"\n" + lf.Value); }
            sources.Add(HostConfig.ScriptFacts());   // the host settings the library needs (vendor folder, work folder): lib/Vendor.cs HostFacts (Y1)
            CompilerParameters cp = new CompilerParameters(); cp.GenerateExecutable = false; cp.GenerateInMemory = false; cp.IncludeDebugInformation = true; cp.TreatWarningsAsErrors = false; cp.WarningLevel = 0;
            cp.OutputAssembly = Path.Combine(scriptDir, "swmcp_" + Process_Id() + "_" + (scriptN++) + "_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".dll");
            cp.ReferencedAssemblies.Add("System.dll"); cp.ReferencedAssemblies.Add("System.Core.dll"); cp.ReferencedAssemblies.Add("System.Drawing.dll"); cp.ReferencedAssemblies.Add("System.Xml.dll"); cp.ReferencedAssemblies.Add("Microsoft.CSharp.dll");
            cp.ReferencedAssemblies.Add(typeof(ISldWorks).Assembly.Location); cp.ReferencedAssemblies.Add(typeof(SolidWorks.Interop.swconst.swDocumentTypes_e).Assembly.Location);
            using (CSharpCodeProvider prov = new CSharpCodeProvider()) cr = prov.CompileAssemblyFromSource(cp, sources.ToArray());
            if (!cr.Errors.HasErrors) return null;
            StringBuilder e = new StringBuilder("Compile errors (nothing was run):\n"); string[] lines = code.Split('\n'), mlines = (members ?? "").Split('\n');
            foreach (CompilerError er in cr.Errors)
            {
                if (er.IsWarning) continue;
                bool inCode = er.FileName != null && er.FileName.EndsWith(HostIds.CodeFile), inMembers = er.FileName != null && er.FileName.EndsWith(HostIds.MembersFile);
                string lib = er.FileName != null && er.FileName.Replace('\\', '/').IndexOf("lib/", StringComparison.Ordinal) >= 0 ? er.FileName.Replace('\\', '/').Substring(er.FileName.Replace('\\', '/').IndexOf("lib/", StringComparison.Ordinal)) : null;
                e.Append("  " + (inCode ? "line " + er.Line : inMembers ? "members line " + er.Line : lib != null ? "library " + lib + " line " + er.Line + " (an sw-mcp build problem, or a name in the script that hides a library name)" : "wrapper") + ": " + er.ErrorNumber + " " + er.ErrorText);
                if (inCode && er.Line >= 1 && er.Line <= lines.Length) e.Append("\n      > " + lines[er.Line - 1].Trim());
                if (inMembers && er.Line >= 1 && er.Line <= mlines.Length) e.Append("\n      > " + mlines[er.Line - 1].Trim());
                e.Append("\n");
            }
            e.Append("Check signatures with sw_api_docs. Remember C# 5 syntax and that `out` arguments need declared variables.");
            return e.ToString();
        }
        public static string ScriptPath(CompilerResults cr) { return !string.IsNullOrEmpty(cr.PathToAssembly) ? cr.PathToAssembly : cr.CompiledAssembly.Location; }

        // The library sources embedded by build.ps1 as resources "SwLib.<file>.cs", in name order.
        static List<KeyValuePair<string, string>> libSources;
        public static List<KeyValuePair<string, string>> LibSources()
        {
            if (libSources != null) return libSources;
            List<KeyValuePair<string, string>> r = new List<KeyValuePair<string, string>>(); Assembly asm = Assembly.GetExecutingAssembly();
            List<string> names = new List<string>(asm.GetManifestResourceNames()); names.Sort(StringComparer.Ordinal);
            foreach (string n in names)
            {
                if (!n.StartsWith("SwLib.", StringComparison.Ordinal) || !n.EndsWith(".cs", StringComparison.Ordinal)) continue;
                using (Stream s = asm.GetManifestResourceStream(n)) using (StreamReader rd = new StreamReader(s, Encoding.UTF8)) r.Add(new KeyValuePair<string, string>(n.Substring(6), rd.ReadToEnd()));
            }
            if (r.Count == 0) throw new InvalidOperationException("sw-mcp.exe carries no modeling library (resources SwLib.*.cs); rebuild it with build.ps1");
            libSources = r; return r;
        }

        // The first line of code or members that opens or edits a sketch ("line 3: doc.SketchManager.InsertSketch(true);"), or null.
        // I2: Ft.EdgeFlange draws its profile in the sketch SOLIDWORKS makes on the edge (Sk.Edit inside the library), so it counts too.
        static readonly Regex SketchCalls = new Regex(@"\b(InsertSketch|Insert3DSketch|EditSketch|FullyDefineSketch|HoleWizard)\w*\s*\(|\bSk\s*\.\s*(Begin|Edit)\b|\bFt\s*\.\s*(Hole|Slot|EdgeFlange)\b", RegexOptions.CultureInvariant);
        public static string SketchCall(string code, string members) { return FirstMatch(SketchCalls, code, members); }

        // Calls that change sketches or features already in the part (DESIGN 4.9 b). A failed script cannot be undone by deleting what it
        // added, so sw_exec saves the document first and, on failure, closes it without saving and reopens the saved file. Phase 3 adds
        // the tree edits of C11 (Ft.RollTo and RollToEnd move the rollback bar, Ft.MoveAfter reorders, Ft.Folder files existing features:
        // features added above existing ones cannot be taken out by deleting what is new) and A9's Rough.Keep (renames, hides and files
        // the user's sketch and writes the part's swmcp_rough property).
        static readonly Regex EditCalls = new Regex(@"\bSk\s*\.\s*Edit\b|\bFt\s*\.\s*(Edit|Delete|Suppress|SuppressWhen|Unsuppress|RollTo|RollToEnd|MoveAfter|Folder)\b|\bPar\s*\.\s*(Rename|Delete)\b|\bRough\s*\.\s*Keep\b", RegexOptions.CultureInvariant);
        public static string EditCall(string code, string members) { return FirstMatch(EditCalls, code, members); }

        // Automatic dimensioning (R17): nothing in a part comes from it. The assistant chooses every relation and named dimension; Close() and
        // s.Missing() list exactly what is still free (DESIGN A8).
        static readonly Regex AutoDimCalls = new Regex(@"\b(FullyDefineSketch|AutoDimension\w*|AutoDefine)\s*\(", RegexOptions.CultureInvariant);
        public static string AutoDimCall(string code, string members) { return FirstMatch(AutoDimCalls, code, members); }

        // Inside SOLIDWORKS these take SOLIDWORKS down or block it: threads, tasks and timers the script starts (an unhandled exception
        // there terminates sldworks.exe, and they run after the call, when the script's app/doc are null), Environment.Exit/FailFast and
        // Kill (end the process), MessageBox, ShowDialog and console reads (block its UI), Application.DoEvents/Run (run SOLIDWORKS'
        // message loop in the middle of the script: the gap that crashed 2027 SP0). I2 adds await (its continuation runs on another thread
        // after the call, like a task) and Process.WaitForExit (blocks SOLIDWORKS' UI until another program ends). A text check, like the
        // sketch check.
        static readonly Regex HostUnsafeCalls = new Regex(
            @"\bnew\s+(System\.Threading\.)?Thread\s*\(|\bThreadPool\s*\.|\bnew\s+(System\.(Threading|Timers|Windows\.Forms)\.)?Timer\s*\(|" +
            @"\bTask\s*\.\s*(Run|Factory|Delay)\b|\bnew\s+(System\.Threading\.Tasks\.)?Task\s*(<[^>]*>)?\s*\(|\bParallel\s*\.|\.\s*(ContinueWith|BeginInvoke)\s*\(|" +
            @"\bEnvironment\s*\.\s*(Exit|FailFast)\s*\(|\.\s*Kill\s*\(|\bMessageBox\s*\.\s*Show\s*\(|\.\s*ShowDialog\s*\(|" +
            @"\bApplication\s*\.\s*(Exit|ExitThread|Run|DoEvents)\s*\(|\bConsole\s*\.\s*(Read|ReadLine|ReadKey)\s*\(|" +
            @"\bawait\b|\.\s*WaitForExit\s*\(", RegexOptions.CultureInvariant);
        public static string HostUnsafeCall(string code, string members) { return FirstMatch(HostUnsafeCalls, code, members); }

        // The checks above read code only: string and character literals and comments are blanked first (line breaks kept), so a note
        // such as Ft.Note("Slots", "parts await the strap width") is not taken for a call. The line reported is the original.
        static string FirstMatch(Regex r, string code, string members)
        {
            string[] raw = { code ?? "", members ?? "" }; string[] label = { "line ", "members line " };
            for (int p = 0; p < 2; p++)
            {
                string[] orig = raw[p].Split('\n'), bare = CodeOnly(raw[p]).Split('\n');
                for (int i = 0; i < bare.Length && i < orig.Length; i++) if (r.IsMatch(bare[i])) return label[p] + (i + 1) + ": " + orig[i].Trim();
            }
            return null;
        }

        // C# text with the insides of "...", @"...", '...', // and /* */ replaced by spaces; quotes and line breaks stay.
        internal static string CodeOnly(string s)
        {
            char[] c = (s ?? "").ToCharArray(); int i = 0, n = c.Length;
            while (i < n)
            {
                if (c[i] == '/' && i + 1 < n && c[i + 1] == '/') { while (i < n && c[i] != '\n') { c[i] = ' '; i++; } continue; }
                if (c[i] == '/' && i + 1 < n && c[i + 1] == '*')
                {
                    c[i] = ' '; c[i + 1] = ' '; i += 2;
                    while (i < n && !(c[i] == '*' && i + 1 < n && c[i + 1] == '/')) { if (c[i] != '\n') c[i] = ' '; i++; }
                    if (i < n) { c[i] = ' '; if (i + 1 < n) c[i + 1] = ' '; i += 2; }
                    continue;
                }
                if (c[i] == '@' && i + 1 < n && c[i + 1] == '"')
                {
                    i += 2;
                    while (i < n) { if (c[i] == '"') { if (i + 1 < n && c[i + 1] == '"') { c[i] = ' '; c[i + 1] = ' '; i += 2; continue; } break; } if (c[i] != '\n') c[i] = ' '; i++; }
                    i++; continue;
                }
                if (c[i] == '"' || c[i] == '\'')
                {
                    char q = c[i]; i++;
                    while (i < n && c[i] != q && c[i] != '\n') { if (c[i] == '\\' && i + 1 < n && c[i + 1] != '\n') { c[i] = ' '; i++; } c[i] = ' '; i++; }
                    i++; continue;
                }
                i++;
            }
            return new string(c);
        }

        // A script that touches a motion study can leave SOLIDWORKS' prompt "Update Initial Animation State" on its way: it opens up to
        // 1 s after the script has returned. Session.MotionCloseGuard waits that long when a close follows such a script at once.
        static ToolResult Exec(Dictionary<string, object> a)
        {
            bool motion = (A.S(a, "code", "") + A.S(a, "members", "")).IndexOf("MotionStud", StringComparison.Ordinal) >= 0;
            try { return ExecBody(a); }
            finally { if (motion) Session.MotionScriptEndUtc = DateTime.UtcNow; }
        }
        static ToolResult ExecBody(Dictionary<string, object> a)
        {
            Stopwatch_ clock = new Stopwatch_(); int limitMs = TimeoutMs(a, ExecTimeoutMs);
            string code = A.S(a, "code", ""), members = A.S(a, "members", ""); if (code.Trim() == "") return ToolResult.Error("code is empty.");
            // before compiling, so a call to the removed AutoDefine is explained rather than reported as a compile error
            string auto = AutoDimCall(code, members);
            if (auto != null) return ToolResult.Error("REFUSED: the script asks SOLIDWORKS to dimension a sketch automatically (" + auto + "). Nothing in a part comes from automatic dimensioning (R17): " +
                "choose each relation and named dimension for what the design means. Close() and s.Missing() list exactly what is still free. Nothing was run.");
            CompilerResults cr; string compileErr = CompileScript(code, members, out cr); if (compileErr != null) return ToolResult.Error(compileErr);

            ISldWorks app = Sw.App; IModelDoc2 doc = app.ActiveDoc as IModelDoc2;
            string refuse = Session.UserFileRefusal(doc, a, "sw_exec"); if (refuse != null) return ToolResult.Error(refuse);
            string hostNote; bool hostBusy; object host = Host.Find(Sw.Pid, out hostNote, out hostBusy);
            if (host == null && hostBusy)
                return ToolResult.Error("The in-process host is loaded, but " + (hostNote ?? "SOLIDWORKS did not accept the call").TrimEnd('.', ' ') + ". Nothing was run (not out of process either). Look with sw_status and sw_dialog, then retry.");
            if (host != null)
            {
                string bad = HostUnsafeCall(code, members);
                if (bad != null) return ToolResult.Error(HostUnsafeRefusal(bad));
            }
            if (host == null && !A.B(a, "allow_out_of_process_sketch", false))
            {
                string hit = SketchCall(code, members);
                if (hit != null) return ToolResult.Error(SketchRefusal(hit, hostNote));
            }
            // Let SOLIDWORKS finish pending UI work (a CommandManager rebuild after a document switch, repaints) before the script
            // can open a sketch, and drop a selection left by earlier calls. CommandInProgress is still off here.
            if (doc != null) Session.Settle(doc, 300, !A.B(a, "keep_selection", false));
            string editHit = EditCall(code, members); a.Remove("__restore_from"); a.Remove("__saved_note");
            if (editHit != null)
            {
                string why = null, path = doc == null ? "" : doc.GetPathName();
                if (doc == null) why = "no document is open";
                else if (!Session.IsCreated(doc)) why = doc.GetTitle() + " was not created by this server, and a failed edit is undone by reopening the saved file, which would throw away the user's unsaved work";
                else if (path == "") why = doc.GetTitle() + " has never been saved: save it first (sw_session save_as), so a failed edit can be undone from the file";
                if (why != null) return ToolResult.Error("REFUSED: the script edits existing sketches or features (" + editHit + "), and " + why + ". Nothing was run.");
                if (doc.GetSaveFlag())
                {
                    // M17: the save below writes the open changes into the part's file; a copy of that file is kept first as a checkpoint.
                    CheckpointTaken kDisk = Session.AutoCheckpoint(doc, a, "sw_exec", "file before save by sw_exec", true, false);
                    if (kDisk != null && kDisk.Refusal != null) return ToolResult.Error(kDisk.Refusal.Replace("Nothing was changed.", "Nothing was run."));
                    int err = 0, warn = 0;
                    if (!doc.Save3(1, ref err, ref warn))
                    {
                        Session.DropCheckpoint(kDisk);
                        return ToolResult.Error("The script edits existing sketches or features (" + editHit + "), so the document is saved first as the restore point, but the save failed (error " + err + "). Nothing was run.");
                    }
                    a["__saved_note"] = (kDisk != null ? kDisk.Line + "\n" : "") + "Saved " + path + " first: the script edits existing sketches or features, and a failure is undone by reopening that file.";
                }
                a["__restore_from"] = path;
            }
            // K1 and K2: the part's D5a state before the script (the light result compares with it) and the checkpoint of that state.
            // None on a part with no features yet (needFeatures), on a document this server did not create, or with checkpoint false.
            a.Remove("__checkpoint"); a.Remove("__deep_before");
            SwLib.TrackSnap kDeep = doc != null && doc.GetType() == 1 ? Light.Before(doc) : null;
            if (kDeep != null) a["__deep_before"] = kDeep;
            CheckpointTaken kCp = Session.AutoCheckpoint(doc, a, "sw_exec", null, false, true, null, kDeep);
            if (kCp != null && kCp.Refusal != null) return ToolResult.Error(kCp.Refusal.Replace("Nothing was changed.", "Nothing was run."));
            if (kCp != null) a["__checkpoint"] = kCp;
            Dictionary<string, string> disk = Session.DiskStamps(app);
            Sw.GuardEnter("sw_exec");
            bool normalSet = false; double oldAnim = -1; List<int> prefsOff = new List<int>(), prefsOn = new List<int>();
            bool? oldAddToDB = null, oldInfer = null;
            try
            {
                // No dialogs and no prompts while the script dimensions: no value box on a new dimension (10), no "make it driven?" prompt
                // on an over-defining one (100), which then comes back driven (101) for the library to detect and delete (PROBES P7).
                foreach (int t in PrefsOff) { try { if (app.GetUserPreferenceToggle(t)) { Prefs.Remember("t", t, "1"); app.SetUserPreferenceToggle(t, false); prefsOff.Add(t); } } catch { } }
                foreach (int t in PrefsOn) { try { if (!app.GetUserPreferenceToggle(t)) { Prefs.Remember("t", t, "0"); app.SetUserPreferenceToggle(t, true); prefsOn.Add(t); } } catch { } }
                // K2 (P38): no What's Wrong dialog at a rebuild while the script runs; put back by the prefsOff loop in finally.
                { int kShow = Light.ErrorsOff(app); if (kShow >= 0) prefsOff.Add(kShow); }
                if (doc != null) { try { oldAddToDB = doc.SketchManager.AddToDB; oldInfer = doc.SketchManager.AutoInference; } catch { } }
                // Fewer view changes and animations while the script sketches: no auto-rotate normal to the sketch, no view animation.
                try { if (app.GetUserPreferenceToggle(PrefAutoNormal)) { Prefs.Remember("t", PrefAutoNormal, "1"); app.SetUserPreferenceToggle(PrefAutoNormal, false); normalSet = true; } } catch { }
                try { double v = app.GetUserPreferenceDoubleValue(PrefAnimSpeed); if (v != 0) { Prefs.Remember("d", PrefAnimSpeed, v.ToString("R", CultureInfo.InvariantCulture)); app.SetUserPreferenceDoubleValue(PrefAnimSpeed, 0); oldAnim = v; } } catch { }
                if (host != null) return RunInHost(a, code, members, ScriptPath(cr), host, app, doc, disk, Math.Max(1000, limitMs - (int)clock.Ms));
                return RunScript(a, code, members, cr, app, doc, disk);
            }
            finally
            {
                if (normalSet) Prefs.PutBack(app, "t", PrefAutoNormal, "1");
                foreach (int t in prefsOff) Prefs.PutBack(app, "t", t, "1");
                foreach (int t in prefsOn) Prefs.PutBack(app, "t", t, "0");
                if (oldAddToDB.HasValue) { try { IModelDoc2 d2 = app.ActiveDoc as IModelDoc2; if (d2 != null && OpenSketch.Of(d2) == null) { d2.SketchManager.AddToDB = oldAddToDB.Value; d2.SketchManager.AutoInference = oldInfer.Value; } } catch { } }
                if (oldAnim >= 0) Prefs.PutBack(app, "d", PrefAnimSpeed, oldAnim.ToString("R", CultureInfo.InvariantCulture));
                Sw.GuardExit();
            }
        }
        const int PrefAutoNormal = 477; // swUserPreferenceToggle_e.swAutoNormalToSketchMode
        const int PrefAnimSpeed = 38;   // swUserPreferenceDoubleValue_e.swViewAnimationSpeed
        static readonly int[] PrefsOff = { 10, 100 }; // swInputDimValOnCreate, swSketchOverdefiningDimsPromptToSetState
        static readonly int[] PrefsOn = { 101 };      // swSketchOverdefiningDimsSetDrivenByDefault

        static string SketchRefusal(string hit, string hostNote)
        {
            return "REFUSED: the script opens or edits a sketch (" + hit + ") and would run out of process, because " + (hostNote ?? "the in-process host is not available").TrimEnd('.', ' ') + ". Nothing was run.\n" +
                "Why: SOLIDWORKS 2027 SP0 crashed twice on 2026-12-10 (access violation) on exactly this from out of process: a plane selected, InsertSketch, then sketch geometry, each a separate call. " +
                "Between those calls SOLIDWORKS returns to its message loop, a CommandManager button update walks the selection and calls into an already freed reference-geometry object. " +
                "Inside SOLIDWORKS (SwMcpHost) the whole script is one call and that gap does not exist.\n" +
                "Fix: load the host with sw_session action load_host (registered once by the user with addin\\register-host.ps1 from an elevated PowerShell), then call sw_exec again. " +
                "Only if the user accepts the crash risk and has saved other work: pass allow_out_of_process_sketch true.";
        }

        static string HostUnsafeRefusal(string hit)
        {
            return "REFUSED: the script would run inside SOLIDWORKS (in-process host) and contains " + hit + ". Nothing was run.\n" +
                "Inside SOLIDWORKS an unhandled exception on a thread, task or timer callback the script starts terminates SOLIDWORKS (and such code runs after the script's call ended, when app and doc are null); " +
                "Environment.Exit, FailFast and Kill end SOLIDWORKS; MessageBox, ShowDialog and console reads block its window; Application.DoEvents or Run run SOLIDWORKS' message loop in the middle of the script, the gap that crashed 2027 SP0. " +
                "Do the work inline, in one pass, and print or return the result.";
        }

        // "Fail: message at line 3: Fail(...)", "NullReferenceException: ... (inside helper PlanarFace) at line 2: ...".
        static string FailureText(ScriptOutcome o, string code, string members)
        {
            string s = o.ErrorText();
            if (o.IsCom && o.HResult == Sw.ServerFaultCode) s += " " + Sw.ServerFaultNote;
            if (o.Helper != null && !o.IsFail) s += " (inside helper " + o.Helper + ")";
            if (o.Where == "wrapper") s += " (in the script wrapper, before the code ran)";
            if (o.Line > 0)
            {
                bool m = o.Where == "members"; string[] lines = (m ? members ?? "" : code).Split('\n');
                s += " at " + (m ? "members line " : "line ") + o.Line + (o.Line <= lines.Length ? ": " + lines[o.Line - 1].Trim() : "");
            }
            return s;
        }

        // ------------------------------------------------------------ inside SOLIDWORKS
        // The host reported an access violation or native exception it caught in a rollback step: nothing more is done to the model.
        class HostFaultException : Exception
        {
            public readonly string Stage;
            public HostFaultException(string stage, string message) : base(message) { Stage = stage; }
        }
        static void CheckHostFault(Dictionary<string, object> hr, string step)
        {
            if (!HostJson.B(hr, "corrupted")) return;
            throw new HostFaultException("rolling back (" + (HostJson.S(hr, "fault_stage") ?? step) + ")", "The host reported: " + (HostJson.S(hr, "host_error") ?? "an access violation or native exception"));
        }

        static ToolResult RunInHost(Dictionary<string, object> a, string code, string members, string dll, object host, ISldWorks app, IModelDoc2 doc, Dictionary<string, string> disk, int remainingMs)
        {
            Snap before = Measure.Take(doc);
            Dictionary<string, object> req = new Dictionary<string, object>();
            req["doc_title"] = before == null ? "" : before.Title;
            // After every script the host closes a sketch left open and clears the selection inside the same call (keep_selection_after
            // keeps the selection when no sketch was left open); past this deadline it leaves both alone, as sw-mcp then reports the call pending.
            req["deadline_ms"] = remainingMs;
            req["keep_selection_after"] = A.B(a, "keep_selection_after", false);
            Stopwatch_ call = new Stopwatch_(); ScriptOutcome o; Dictionary<string, object> raw;
            try { o = Host.Run(host, dll, req, out raw); }
            catch (Exception e)
            {
                if (Sw.LooksDead(e)) return Crashed(null, new StringBuilder(), disk, call.Ms, true);
                StringBuilder sb = new StringBuilder("The call to the in-process host failed: " + Sw.Describe(e) + ". Whether the script ran, and how far, is unknown; nothing was rebuilt, rolled back or measured. Check the model with sw_status and sw_inspect.");
                string dc0 = Session.DiskChanges(disk); if (dc0 != null) sb.Append("\n" + dc0);
                Program.Log("sw_exec: host call failed: " + Sw.Describe(e));
                return ToolResult.Error(sb.ToString());
            }
            string failure = o.Failed ? FailureText(o, code, members) : null;
            StringBuilder output = new StringBuilder(o.Output ?? "");
            // An access violation in the script, in the host's own steps after it, or before it started: no more reads or changes.
            if (o.Corrupted) return InternalFault(failure, output, disk, o.Ms, true, o.FaultIn ?? (o.HostError != null ? "preparing the run" : null), o.HostError ?? o.SketchNote);
            if (o.HostError != null)
            {
                string dc1 = Session.DiskChanges(disk);
                return ToolResult.Error("The in-process host did not run the script: " + o.HostError + (dc1 != null ? "\n" + dc1 : ""));
            }
            const string how = "ran inside SOLIDWORKS through SwMcpHost, on its main thread, as one COM call";
            try { return AfterScript(a, app, doc, before, o.Returned, failure, output, disk, o.Ms, host, o.SketchClosed, o.SketchNote, o.SketchLeftOpen, how); }
            catch (HostFaultException hf) { return InternalFault(failure, output, disk, o.Ms, true, hf.Stage, hf.Message); }
            catch (Exception e) { return AfterFailure(e, failure, output, disk, o.Ms); }
        }

        // ------------------------------------------------------------ out of process
        static ToolResult RunScript(Dictionary<string, object> a, string code, string members, CompilerResults cr, ISldWorks app, IModelDoc2 doc, Dictionary<string, string> disk)
        {
            Snap before = Measure.Take(doc);
            ScriptOutcome o = ScriptRunner.Run(cr.CompiledAssembly, app, doc);
            if (o.HostError != null) return ToolResult.Error("The compiled script could not be started: " + o.HostError);
            string failure = o.Failed ? FailureText(o, code, members) : null;
            StringBuilder output = new StringBuilder(o.Output ?? "");
            Exception scriptErr = o.Error;
            if (scriptErr != null && !o.IsFail && Sw.LooksDead(scriptErr)) return Crashed(failure, output, disk, o.Ms, false);
            if (scriptErr != null && Sw.ServerFault(scriptErr)) return InternalFault(failure, output, disk, o.Ms, false, null, null);
            try { return AfterScript(a, app, doc, before, o.Returned, failure, output, disk, o.Ms, null, false, null, false, "ran out of process; no in-process host, see sw_status"); }
            catch (Exception e) { return AfterFailure(e, failure, output, disk, o.Ms); }
        }

        static ToolResult AfterFailure(Exception e, string failure, StringBuilder output, Dictionary<string, string> disk, long ms)
        {
            if (Sw.LooksDead(e)) return Crashed(failure, output, disk, ms, false);
            StringBuilder sb = new StringBuilder();
            if (failure != null) sb.Append("SCRIPT FAILED: " + failure + "\n");
            sb.Append("Reading the model after the script failed: " + Sw.Describe(e) + ". Nothing " + (Sw.ServerFault(e) ? "more was done (no further rebuild, rollback or measuring)" : "was rolled back") + "; check the model with sw_status.\n");
            if (output.Length > 0) sb.Append("Output:\n" + Clip(output.ToString().Replace("\r\n", "\n").TrimEnd(), 12000) + "\n");
            string dc = Session.DiskChanges(disk); if (dc != null) sb.Append(dc + "\n");
            return ToolResult.Error(sb.ToString().TrimEnd());
        }

        // SOLIDWORKS died under the script: report where the script was, what it printed, and the crash record. Nothing else is touched.
        static ToolResult Crashed(string failure, StringBuilder output, Dictionary<string, string> disk, long ms, bool inProcess)
        {
            StringBuilder sb = new StringBuilder(Sw.CrashReport("sw_exec"));
            if (inProcess) sb.Append("\nThe script was running inside SOLIDWORKS (in-process host); what it printed went with the process.");
            else sb.Append("\nThe script " + (failure != null ? "was stopped at: " + failure : "had finished or had not reported an error when the connection was lost") + ".");
            if (output.Length > 0) sb.Append("\nOutput before it stopped:\n" + Clip(output.ToString().Replace("\r\n", "\n").TrimEnd(), 12000));
            string dc = Session.DiskChanges(disk); if (dc != null) sb.Append("\n" + dc);
            sb.Append("\nNothing was rolled back: the document went with the process. (" + ms + " ms)");
            Program.Log("sw_exec stopped by the crash at: " + (failure ?? (inProcess ? "(in-process script, no result)" : "(no script error recorded)")));
            return ToolResult.Error(sb.ToString());
        }

        // SOLIDWORKS is alive but raised an internal error: out of process RPC_E_SERVERFAULT in an API call of the script; inside
        // SOLIDWORKS an access violation or native exception the host caught, in the script (faultIn "script" or null) or in the host's
        // own step after it (closing a sketch left open, a rollback step: faultIn names it, hostNote is the host's account). SOLIDWORKS
        // may be unstable, so nothing more is done to it: no rebuild, no rollback, no measuring.
        static ToolResult InternalFault(string failure, StringBuilder output, Dictionary<string, string> disk, long ms, bool inProcess, string faultIn, string hostNote)
        {
            bool inScript = faultIn == null || faultIn == "script";
            StringBuilder sb = new StringBuilder();
            if (failure != null) sb.Append("SCRIPT FAILED: " + failure + "\n");
            else if (!inScript) sb.Append("The script itself ran to the end.\n");
            if (!inProcess) sb.Append("SOLIDWORKS RAISED AN INTERNAL ERROR (RPC_E_SERVERFAULT) inside that API call. ");
            else if (inScript) sb.Append("SOLIDWORKS RAISED AN ACCESS VIOLATION OR NATIVE EXCEPTION inside that API call of the script; the in-process host caught it so SOLIDWORKS did not go down. ");
            else sb.Append("SOLIDWORKS RAISED AN ACCESS VIOLATION OR NATIVE EXCEPTION while the in-process host was " + faultIn + ", not in the script's own code; the host caught it so SOLIDWORKS did not go down. ");
            sb.Append("It is still running but may be unstable: " + Host.FaultAdvice + " " +
                "Nothing more was rebuilt or rolled back and the model was not measured, so as not to touch SOLIDWORKS further; whatever was done before the fault is still in the model. Check it with sw_status when the user is ready.\n");
            if (!string.IsNullOrEmpty(hostNote)) sb.Append(hostNote.TrimEnd() + "\n");
            if (output.Length > 0) sb.Append("Output:\n" + Clip(output.ToString().Replace("\r\n", "\n").TrimEnd(), 12000) + "\n");
            string dc = Session.DiskChanges(disk); if (dc != null) sb.Append(dc + "\n");
            sb.Append("(" + ms + " ms)");
            Program.Log("sw_exec: " + (inProcess ? "native exception inside SOLIDWORKS" + (inScript ? "" : " while the host was " + faultIn) : "RPC_E_SERVERFAULT") + " at: " + (failure ?? "(script finished)"));
            return ToolResult.Error(sb.ToString());
        }

        // sketchLeftOpen: the script ended with a sketch open (the host closed it in the same call, see sketchNote). That is reported as
        // an error even when the script succeeded: SOLIDWORKS 2027 SP0 crashed with a sketch open between calls.
        static ToolResult AfterScript(Dictionary<string, object> a, ISldWorks app, IModelDoc2 doc, Snap before, string returned, string failure, StringBuilder output, Dictionary<string, string> disk, long ms,
            object host, bool closedByHost, string sketchNote, bool sketchLeftOpen, string how)
        {
            string rebuildNote = "";
            IModelDoc2 now = app.ActiveDoc as IModelDoc2;
            // A host loaded before 2026-12-11 (2 pm) takes a drawing sheet's own sketch for an open sketch (shared/OpenSketch.cs).
            if (sketchLeftOpen && now != null && now.GetType() == 3) { bool real = true; try { real = OpenSketch.Of(now) != null; } catch { } if (!real) { sketchLeftOpen = false; sketchNote = null; closedByHost = false; } }
            // The same document: the same COM object, or the same title and the same path (two open documents never share a path,
            // and unsaved documents never share a title). A different file with the same title does not count.
            bool sameDoc = now != null && doc != null && before != null && (object.ReferenceEquals(now, doc) || (now.GetTitle() == before.Title && now.GetPathName() == before.Path));
            // C11: a script that moved the rollback bar (Ft.RollTo, EditRollback) and did not put it back leaves every feature below it
            // out of play, and the next call would build above them. After every script the bar goes back to the end of the tree, in a
            // part this server created or when the script itself moved the bar; in the user's own part otherwise it is only reported.
            string rollNote = null;
            if (now != null && now.GetType() == 1)
            {
                try { rollNote = RollToEndIfUp(now, Session.IsCreated(now) || RollCalls.IsMatch(A.S(a, "code", "") + "\n" + A.S(a, "members", ""))); }
                catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; rollNote = "ROLLBACK BAR NOT CHECKED: " + e.Message + ". If features show as rolled back, Ft.RollToEnd() puts them back in play."; }
            }
            if (now != null && A.B(a, "rebuild", true) && now.GetType() != 3)
            {
                try
                {
                    // A rebuild drops the selection (P68, 2026-12-11), so with keep_selection_after a part that needs no rebuild is left alone.
                    bool keepAfter = A.B(a, "keep_selection_after", false); int needs = 1;
                    if (keepAfter) { try { needs = now.Extension.NeedsRebuild2; } catch { } }
                    if (OpenSketch.Of(now) == null) { if (!keepAfter || needs != 0) now.EditRebuild3(); }
                    else rebuildNote = "\nA sketch is still open for editing. Close it in the same script that opened it (doc.SketchManager.InsertSketch(true), or Insert3DSketch(true) for a 3D sketch): " +
                        "SOLIDWORKS 2027 SP0 has crashed with a sketch open between calls.";
                }
                catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
            }
            Snap after = Measure.Take(now);

            StringBuilder sb = new StringBuilder(); string rolled = null, notRolled = null;
            if (failure != null)
            {
                if (A.B(a, "keep_on_error", false)) notRolled = "kept on request (keep_on_error)";
                else if (now == null) notRolled = "no document is active";
                else if (!sameDoc) notRolled = "the active document changed during the script (" + (before == null ? "none" : before.Title) + " -> " + now.GetTitle() + "); only the document the script started on is ever rolled back";
                else if (now.GetType() == 3) notRolled = "drawings are not rolled back";
                else if (Sw.CurrentJobLate()) notRolled = "the call outlived its time limit, and an unattended rollback could delete work done in the meantime";
                else if (!Session.IsCreated(now)) notRolled = "this document was not created by this server (user_file_ok), so nothing in it is deleted automatically";
                else if (A.S(a, "__restore_from", "") != "") { rolled = RestoreFromFile(app, now, A.S(a, "__restore_from", ""), ref after); rebuildNote = ""; }
                else rolled = Rollback(now, before, ref after, ref rebuildNote, host, closedByHost);
                sb.Append("SCRIPT FAILED: " + failure + "\n");
                if (rolled != null) sb.Append(rolled + "\n" + RerunHint(a) + "\n");
                else if (notRolled != null) sb.Append("NOT ROLLED BACK: " + notRolled + ". Whatever the script added or changed is still in the model; see the measured change below.\n");
                else sb.Append("The script added no features. Changes it made to existing dimensions or features, if any, are kept; check the measured change below.\n");
                if (sketchNote != null && rolled == null) sb.Append(sketchNote + "\n");
            }
            else if (sketchLeftOpen || sketchNote != null)
                sb.Append((sketchLeftOpen ? "SKETCH LEFT OPEN: the script ran to the end but left a sketch open. " : "") + (sketchNote ?? "") +
                    (sketchLeftOpen ? " Close every sketch in the script that opened it (doc.SketchManager.InsertSketch(true), or Insert3DSketch(true) for a 3D sketch)." : "") + "\n");
            if (A.S(a, "__saved_note", "") != "") sb.Append(A.S(a, "__saved_note", "") + "\n");
            if (rollNote != null) sb.Append(rollNote + "\n");
            if (output.Length > 0) sb.Append("Output:\n" + Clip(output.ToString().Replace("\r\n", "\n").TrimEnd(), 12000) + "\n");
            if (returned != null) sb.Append("Returned: " + Clip(returned, 4000) + "\n");
            // K2: a script that ran to the end on the part it started on ends with the light result (rebuild problems first, the
            // checkpoint, D5a's Changed: lines, the measured change, one image; a call that changed nothing drops its checkpoint).
            // Otherwise the measured change, and the checkpoint stays as the way back.
            CheckpointTaken kCp = a.ContainsKey("__checkpoint") ? a["__checkpoint"] as CheckpointTaken : null;
            bool kLight = failure == null && sameDoc && !sketchLeftOpen && now != null && now.GetType() == 1;
            if (kLight) sb.Append(Light.Result(now, before, after, a.ContainsKey("__deep_before") ? a["__deep_before"] as SwLib.TrackSnap : null, null, kCp));
            else { if (kCp != null && kCp.Line != null) sb.Append(kCp.Line + "\n"); sb.Append(Measure.Delta(before, after, sameDoc)); }
            sb.Append(rebuildNote);
            string dc = Session.DiskChanges(disk); if (dc != null) sb.Append("\n" + dc);
            try { int cmd; string pm; bool ui; app.GetRunningCommandInfo(out cmd, out pm, out ui); if (!string.IsNullOrEmpty(pm)) sb.Append("\nA PropertyManager page is open: '" + pm + "'."); } catch { }
            sb.Append("\n(" + ms + " ms; " + how + ")");
            ToolResult res = new ToolResult().Text(sb.ToString()); res.IsError = failure != null || dc != null || sketchLeftOpen || rebuildNote != "";
            if (kLight) Light.Picture(res, now, a, true);   // sw_exec: the whole part (render "changed": the changed area)
            if (A.B(a, "save", false))
            {
                string noSave = failure != null ? "the script failed" : !sameDoc ? "the active document is not the one the script started on"
                    : sketchLeftOpen || rebuildNote != "" ? "a sketch was left open" : dc != null ? "a file this server did not create changed on disk during the call" : null;
                SaveAfterScript(res, app, now, noSave);
            }
            return res;
        }

        // Issue 9: a failed script is undone as a whole, so a long build is lost with it; the result says how to keep the work next time.
        static string RerunHint(Dictionary<string, object> a)
        {
            CheckpointTaken kCp = a.ContainsKey("__checkpoint") ? a["__checkpoint"] as CheckpointTaken : null;
            return "To avoid rerunning a whole build: split it into several sw_exec calls, as a failure undoes only what its own call added; or pass keep_on_error true, " +
                "which keeps what ran before the failing line, and continue from there in the next call. " +
                (kCp != null && kCp.Line != null ? "The checkpoint taken before this call (below) is the way back with sw_session restore."
                    : "On a part this server created, saved once (sw_session save_as) and with at least one feature, every sw_exec takes a checkpoint first, the way back with sw_session restore.");
        }

        // Issue 15: save true writes the part after a script that ran cleanly, with sw_session save's guards: only a part this server
        // created, already saved once (so the file is its own), never the user's file (user_file_ok does not extend to saving); other
        // files are watched as in every call. A part never saved gets the save_as hint instead; nothing is written then.
        static void SaveAfterScript(ToolResult res, ISldWorks app, IModelDoc2 doc, string blocked)
        {
            string path = ""; if (blocked == null && doc == null) blocked = "no document is active";
            if (blocked == null && doc.GetType() != 1) blocked = "save true saves parts only, and " + doc.GetTitle() + " is " + (doc.GetType() == 2 ? "an assembly" : doc.GetType() == 3 ? "a drawing" : "not a part");
            if (blocked == null) { try { path = doc.GetPathName(); } catch { } }
            if (blocked == null && string.IsNullOrEmpty(path))
                blocked = doc.GetTitle() + " has never been saved, and the first save needs a path: sw_session save_as with a path in " + Session.WorkDir + " saves it (then save true works)";
            if (blocked == null && !Session.Created.Contains(path))
                blocked = path + " was not created by this server, so save true never writes it; sw_session save with user_file_ok true saves it, only when the user asked for that file to be saved";
            if (blocked != null) { res.Text("NOT SAVED (save true): " + blocked + ". Nothing was written."); res.IsError = true; return; }
            if (!doc.GetSaveFlag()) { res.Text("Nothing to save (save true): " + path + " has no unsaved changes."); return; }
            string dr = Session.DirtyUserReferences(app, doc);
            if (dr != null) { res.Text("NOT SAVED (save true): " + dr); res.IsError = true; return; }
            Dictionary<string, string> disk = Session.DiskStamps(app); disk.Remove(path);
            int err = 0, warn = 0; bool ok = false; string why = null;
            try { ok = doc.Save3(1, ref err, ref warn); }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; why = Sw.Describe(e); }
            string dc = Session.DiskChanges(disk);
            if (!ok)
            {
                res.Text("NOT SAVED (save true): the save failed (" + (why ?? "error " + (Enum.GetName(typeof(SolidWorks.Interop.swconst.swFileSaveError_e), err) ?? err.ToString()) + ", warning " + warn) + "). " + Sw.BlockingText() + (dc != null ? "\n" + dc : ""));
                res.IsError = true; return;
            }
            res.Text("Saved " + path + " (save true)." + (dc != null ? "\n" + dc : "")); if (dc != null) res.IsError = true;
        }

        // C11: scripts that move the rollback bar themselves.
        static readonly Regex RollCalls = new Regex(@"\bFt\s*\.\s*RollTo\b|\bEditRollback\b", RegexOptions.CultureInvariant);   // also InvokeMember("EditRollback", ...) (P35 step 12)

        // null when no feature is rolled back; else what was found and done. move false only reports. IFeature.IsRolledBack and
        // IFeatureManager.EditRollback are called late bound (P35 checks both on 2027 SP0).
        static string RollToEndIfUp(IModelDoc2 doc, bool move)
        {
            List<string> up = RolledBackNames(doc);
            if (up.Count == 0) return null;
            string which = "'" + up[0] + "'" + (up.Count > 1 ? " and " + (up.Count - 1) + " more feature" + (up.Count == 2 ? "" : "s") + " below it" : "");
            if (!move) return "ROLLBACK BAR UP: " + which + " are out of play (rolled back). This server did not create the part and the script did not move the bar, so it was left where it is; Ft.RollToEnd() puts them back in play.";
            object r = null; string err = null; object fm = doc.FeatureManager;
            try { r = fm.GetType().InvokeMember("EditRollback", BindingFlags.InvokeMethod, null, fm, new object[] { RollEnum("swMoveRollbackBarToEnd", 1), "" }); }
            catch (Exception e)
            {
                Exception x = e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;
                if (Sw.LooksDead(e) || Sw.ServerFault(e) || Sw.LooksDead(x) || Sw.ServerFault(x)) throw;
                err = x.Message;
            }
            List<string> still = RolledBackNames(doc);
            if (still.Count == 0) return "ROLLED TO THE END: the script left the rollback bar above " + which + "; it was moved to the end of the tree, so every feature is in play again.";
            return "ROLLBACK BAR STILL UP: the script left it above " + which + ", and moving it to the end did not take (EditRollback " + (err ?? "returned " + (r == null ? "nothing" : Convert.ToString(r, CultureInfo.InvariantCulture))) + "); '" + still[0] + "' is still rolled back. Ft.RollToEnd() in the next script, or drag the bar to the end in SOLIDWORKS.";
        }

        // Top-level features below the rollback bar, in tree order.
        static List<string> RolledBackNames(IModelDoc2 doc)
        {
            List<string> l = new List<string>();
            IFeature f = doc.FirstFeature() as IFeature; int guard = 0;
            while (f != null && guard++ < 20000)
            {
                string t = ""; try { t = f.GetTypeName2(); } catch { }
                if (!Measure.Hidden(t) && t != "OriginProfileFeature")
                {
                    object v = null; try { v = f.GetType().InvokeMember("IsRolledBack", BindingFlags.InvokeMethod, null, f, null); } catch { }
                    if (v is bool && (bool)v) l.Add(f.Name);
                }
                f = f.GetNextFeature() as IFeature;
            }
            return l;
        }

        // An swconst enum value by name, the fallback when the interop does not carry it.
        static int RollEnum(string name, int fallback)
        {
            try
            {
                Type t = typeof(SolidWorks.Interop.swconst.swDocumentTypes_e).Assembly.GetType("SolidWorks.Interop.swconst.swMoveRollbackBarTo_e");
                if (t != null && Enum.IsDefined(t, name)) return Convert.ToInt32(Enum.Parse(t, name), CultureInfo.InvariantCulture);
            }
            catch { }
            return fallback;
        }

        // Takes out what a failed script left behind in the document it started on: an open sketch, and the features it added
        // (found by feature ID, so renamed or retyped existing features are never taken for new ones). Deletes only what was
        // selected (no children, no absorbed features), refuses when existing features depend on new ones, and checks the result.
        // With the in-process host, closing the sketch and select + delete run inside SOLIDWORKS as single calls (the host usually
        // closed the sketch already, inside the script's own call: closedByHost).
        // DESIGN 4.9 (b): close the document without keeping the script's changes and open the file saved before the script.
        static string RestoreFromFile(ISldWorks app, IModelDoc2 now, string path, ref Snap after)
        {
            string title = now.GetTitle();
            try { if (OpenSketch.Of(now) != null) now.SketchManager.InsertSketch(true); } catch { } // a sketch the script left open (its edits go with the document)
            string twin = Session.OtherWithTitle(app, now);
            if (twin != null) return "NOT RESTORED: " + twin + " is also open with the title '" + title + "', and SOLIDWORKS cannot open " + path + " again while it is, so the document was not closed and the script's changes are still in it. Close that document, then close this one discarding changes (sw_session close with discard true) and open " + path + ".";
            string mnote; string mwhy = Session.MotionCloseGuard(app, now, out mnote);   // never closed with a motion study showing
            if (mwhy != null) return "NOT RESTORED: " + mwhy + " The document was not closed, so the script's changes are still in it.";
            string own = ""; try { own = now.GetPathName(); } catch { }
            app.CloseDoc(own != "" ? own : title);   // by path
            foreach (IModelDoc2 d in Session.OpenDocs(app)) { string dp = ""; try { dp = d.GetPathName(); } catch { } if (string.Equals(dp, path, StringComparison.OrdinalIgnoreCase)) return "NOT RESTORED: " + title + " did not close, so the script's changes are still in it. Close it discarding changes (sw_session close with discard true) and open " + path + "."; }
            int err = 0, warn = 0; IModelDoc2 re = app.OpenDoc6(path, Session.DocType(path), 1, "", ref err, ref warn);
            if (re == null) return "RESTORE INCOMPLETE: " + title + " was closed without keeping the script's changes, but reopening " + path + " failed (error " + err + "). The file is as saved before the script; open it with sw_session open.";
            Session.Activate(app, re.GetTitle()); Session.Settle(re, 500, true);
            after = Measure.Take(re);
            return "RESTORED FROM " + path + ": the document was closed without keeping the script's changes and reopened as saved before the script.";
        }

        static string Rollback(IModelDoc2 now, Snap before, ref Snap after, ref string rebuildNote, object host, bool closedByHost)
        {
            bool closed = closedByHost; if (closedByHost) rebuildNote = "";
            ISketch sk = OpenSketch.Of(now);
            if (sk != null)
            {
                bool is3d = false; try { is3d = sk.Is3D(); } catch { }
                if (host != null)
                {
                    Dictionary<string, object> hr = Host.Rollback(host, now.GetTitle(), true, null, false);
                    CheckHostFault(hr, "closing the sketch the script left open");
                    string he = HostJson.S(hr, "host_error");
                    if (he != null) { after = Measure.Take(now); return "ROLLBACK SKIPPED: the in-process host did not close the sketch the script left open (" + he + "), so no features were deleted. Close it (doc.SketchManager." + (is3d ? "Insert3DSketch" : "InsertSketch") + "(true)) and check the model."; }
                }
                else
                {
                    try { if (is3d) now.SketchManager.Insert3DSketch(true); else now.SketchManager.InsertSketch(true); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
                }
                if (OpenSketch.Of(now) != null)
                {
                    after = Measure.Take(now);
                    return "ROLLBACK SKIPPED: the " + (is3d ? "3D " : "") + "sketch the script left open did not close, so nothing was deleted. Close it (doc.SketchManager." + (is3d ? "Insert3DSketch" : "InsertSketch") + "(true)) and check the model.";
                }
                closed = true; rebuildNote = "";
            }
            // Equations first: an added link to a dimension of a feature about to be deleted would disable the whole equation table
            // (PROBES P8), and restoring changed values before the delete lets the check below compare like with like.
            // A script that linked or unlinked an equation file (Par.Link, Par.Unlink) gets the link put back first: RestoreEquations
            // restores the texts only, and the linked file's equations would come back with the link.
            string lb = LinkBack(now, before.EqLinked, before.EqFile);
            string eq = RestoreEquations(now, before.Equations);
            if (lb != null) eq = eq == null ? lb : lb + " " + eq;
            Snap mid = Measure.Take(now);
            HashSet<int> had = new HashSet<int>(before.Ids); had.Remove(0);
            HashSet<int> added = new HashSet<int>(); List<string> addedNames = new List<string>();
            for (int i = 0; i < mid.Ids.Count; i++) if (mid.Ids[i] != 0 && !had.Contains(mid.Ids[i]) && added.Add(mid.Ids[i])) addedNames.Add(mid.Features[i]);
            if (added.Count == 0)
            {
                if (!closed && eq == null) return null;
                now.EditRebuild3(); after = Measure.Take(now);
                if (!closed) return eq;
                return (eq != null ? eq + "\n" : "") + "Closed the sketch the script left open" + (closedByHost ? " (inside SOLIDWORKS, in the script's own call)" : "") + "; the script added no features (edits it made to an existing sketch are kept as far as they got).";
            }

            // Existing features that now depend on a new one (a redefined end condition, a feature inserted above them) would be
            // deleted with it: leave everything in place then.
            List<string> dependents = new List<string>();
            Measure.Walk(now, delegate(IFeature f, int depth)
            {
                int id = 0; try { id = f.GetID(); } catch { } if (!added.Contains(id)) return;
                object[] ch = null; try { ch = f.GetChildren() as object[]; } catch { }
                if (ch != null) foreach (object co in ch) { IFeature c = co as IFeature; if (c == null) continue; int cid = 0; try { cid = c.GetID(); } catch { } if (had.Contains(cid)) dependents.Add(c.Name + " (depends on " + f.Name + ")"); }
            });
            if (dependents.Count > 0)
            {
                if (closed) now.EditRebuild3();
                after = Measure.Take(now);
                return (eq != null ? eq + "\n" : "") + "ROLLBACK SKIPPED: existing features now depend on what the script added: " + string.Join(", ", dependents.ToArray()) + ". Deleting the script's features would take them along, so nothing was deleted. Still in the model from the script: " + string.Join(", ", addedNames.ToArray()) + ".";
            }

            int sel = 0; bool del;
            if (host != null)
            {
                // Select by ID + DeleteSelection2(0) + rebuild inside SOLIDWORKS as one call: no message loop runs with the selection.
                Dictionary<string, object> hr = Host.Rollback(host, now.GetTitle(), false, added, true);
                CheckHostFault(hr, "deleting the script's features");
                string he = HostJson.S(hr, "host_error") ?? HostJson.S(hr, "delete_error");
                if (he != null)
                {
                    after = Measure.Take(now); List<string> still = new List<string>();
                    for (int i = 0; i < after.Ids.Count; i++) if (added.Contains(after.Ids[i])) still.Add(after.Features[i]);
                    return (eq != null ? eq + "\n" : "") + "ROLLBACK NOT COMPLETED: the in-process host reported: " + he + ". The script had added: " + string.Join(", ", addedNames.ToArray()) +
                        "; still in the model now: " + (still.Count == 0 ? "none of them" : string.Join(", ", still.ToArray())) + ". Check the measured change below.";
                }
                sel = (int)HostJson.L(hr, "selected", 0); del = HostJson.B(hr, "deleted");
            }
            else
            {
                now.ClearSelection2(true);
                Measure.Walk(now, delegate(IFeature f, int depth) { int id = 0; try { id = f.GetID(); } catch { } if (added.Contains(id) && f.Select2(true, 0)) sel++; });
                del = sel > 0 && now.Extension.DeleteSelection2(0); // 0: exactly the selection; the walk already selected absorbed new sketches
                now.ClearSelection2(true); now.EditRebuild3();
            }
            Snap fin = Measure.Take(now); after = fin;

            // DeleteSelection2(0) on an extrude selected together with its absorbed sketch deletes the extrude and leaves the sketch
            // (seen live 2026-12-11, t08: "2 of 2 selected, DeleteSelection2 returned True", Sketch4 still present). Anything the script
            // added that is still there is deleted again, at most twice more; these are only features the script itself added.
            for (int pass = 0; pass < 2; pass++)
            {
                HashSet<int> left = new HashSet<int>();
                foreach (int id in fin.Ids) if (id != 0 && added.Contains(id)) left.Add(id);
                if (left.Count == 0) break;
                if (host != null)
                {
                    Dictionary<string, object> hr2 = Host.Rollback(host, now.GetTitle(), false, left, true);
                    CheckHostFault(hr2, "deleting what the first pass left");
                    if ((HostJson.S(hr2, "host_error") ?? HostJson.S(hr2, "delete_error")) != null) break;
                }
                else
                {
                    now.ClearSelection2(true); int s2 = 0;
                    Measure.Walk(now, delegate(IFeature f, int depth) { int id = 0; try { id = f.GetID(); } catch { } if (left.Contains(id) && f.Select2(true, 0)) s2++; });
                    if (s2 > 0) now.Extension.DeleteSelection2(0);
                    now.ClearSelection2(true); now.EditRebuild3();
                }
                fin = Measure.Take(now); after = fin;
            }

            HashSet<int> midIds = new HashSet<int>(mid.Ids), finIds = new HashSet<int>(fin.Ids);
            List<string> remaining = new List<string>(), extra = new List<string>(), lostByRollback = new List<string>(), lostByScript = new List<string>();
            for (int i = 0; i < fin.Ids.Count; i++) { int id = fin.Ids[i]; if (id == 0) continue; if (added.Contains(id)) remaining.Add(fin.Features[i]); else if (!had.Contains(id)) extra.Add(fin.Features[i]); }
            for (int i = 0; i < before.Ids.Count; i++) { int id = before.Ids[i]; if (id == 0) continue; if (!midIds.Contains(id)) lostByScript.Add(before.Features[i]); else if (!finIds.Contains(id)) lostByRollback.Add(before.Features[i]); }

            StringBuilder r = new StringBuilder(); if (eq != null) r.Append(eq + "\n");
            if (lostByRollback.Count > 0) r.Append("ROLLBACK REMOVED EXISTING FEATURES: " + string.Join(", ", lostByRollback.ToArray()) + ". Do not save this document: close it with discard and reopen it.\n");
            if (remaining.Count > 0) r.Append("ROLLBACK INCOMPLETE: still present: " + string.Join(", ", remaining.ToArray()) + " (" + sel + " of " + added.Count + " selected, DeleteSelection2 returned " + del + ").\n");
            if (lostByRollback.Count == 0 && remaining.Count == 0)
            {
                List<string> diffs = Differences(before, fin);
                if (lostByScript.Count > 0) diffs.Insert(0, "the script deleted existing features: " + string.Join(", ", lostByScript.ToArray()));
                if (extra.Count > 0) diffs.Insert(0, "features that were not there before remain: " + string.Join(", ", extra.ToArray()));
                r.Append("ROLLED BACK" + (host != null ? " (inside SOLIDWORKS)" : "") + ": removed " + string.Join(", ", addedNames.ToArray()) + (diffs.Count == 0
                    ? "; feature IDs, names, volume, surface, faces, bounding box and rebuild problems match the state before the script."
                    : "; BUT the model still differs from before: " + string.Join("; ", diffs.ToArray()) + ". The script also changed existing features or dimensions; see the measured change."));
            }
            return r.ToString().TrimEnd();
        }

        // Puts the equation table back as it was before the script: deletes equations whose text is new, re-inserts missing ones at
        // their old index, evaluates. Returns what it did, or null when nothing differed. Out of process is fine: no selection, no sketch.
        static string RestoreEquations(IModelDoc2 doc, List<string> before)
        {
            if (before == null || OpenSketch.Of(doc) != null) return null;
            List<string> now = Measure.Equations(doc); if (now == null || Measure.EquationChange(before, now) == null) return null;
            IEquationMgr em = doc.GetEquationMgr() as IEquationMgr; if (em == null) return null;
            // Keyed by the left side (a variable or a dimension): a changed equation is rewritten in place, never deleted, because deleting
            // a variable that other equations name breaks them and SOLIDWORKS then refuses to add it back (seen live 2026-12-11, t09).
            Dictionary<string, int> beforeAt = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < before.Count; i++) { string l, r; if (SwLib.Par.SplitEquation(before[i], out l, out r) && !beforeAt.ContainsKey(l)) beforeAt[l] = i; }
            int rewritten = 0, deleted = 0, inserted = 0; List<string> failed = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); List<int> added = new List<int>();
            for (int i = 0; i < now.Count; i++)
            {
                string l, r; int at;
                if (!SwLib.Par.SplitEquation(now[i], out l, out r) || !beforeAt.TryGetValue(l, out at) || !seen.Add(l)) { if (!before.Exists(x => Measure.EqKey(x) == Measure.EqKey(now[i]))) added.Add(i); continue; }
                if (Measure.EqKey(now[i]) == Measure.EqKey(before[at])) continue;
                try { em.set_Equation(i, before[at]); } catch { }
                // read back as SOLIDWORKS means it: it rewrites the spacing around '=' (Measure.EqKey), so a plain compare would call a good restore refused
                string back = null; try { back = em.get_Equation(i); } catch { }
                if (back != null && Measure.EqKey(back) == Measure.EqKey(before[at])) rewritten++; else failed.Add(before[at]);
            }
            for (int k = added.Count - 1; k >= 0; k--) { try { if (em.Delete(added[k]) >= 0) deleted++; } catch { } } // links to new features go before they do
            List<string> cur = Measure.Equations(doc) ?? new List<string>();
            for (int i = 0; i < before.Count; i++)
            {
                if (cur.Exists(x => Measure.EqKey(x) == Measure.EqKey(before[i]))) continue; string l, r; if (SwLib.Par.SplitEquation(before[i], out l, out r) && cur.Exists(e => { string l2, r2; return SwLib.Par.SplitEquation(e, out l2, out r2) && string.Equals(l2, l, StringComparison.OrdinalIgnoreCase); })) continue;
                int at2 = -1; try { at2 = em.Add2(Math.Min(i, cur.Count), before[i], true); } catch { }
                if (at2 < 0) failed.Add(before[i]); else inserted++;
                cur = Measure.Equations(doc) ?? cur;
            }
            try { em.EvaluateAll(); } catch { }
            string left = Measure.EquationChange(before, Measure.Equations(doc));
            return (left == null ? "EQUATIONS RESTORED" : "EQUATIONS NOT FULLY RESTORED (" + left + ")") + ": " + rewritten + " rewritten as they were, " + deleted + " the script added deleted, " + inserted + " put back" +
                (failed.Count > 0 ? "; SOLIDWORKS refused: " + string.Join(" | ", failed.ToArray()) : "") + ".";
        }

        static List<string> Differences(Snap b, Snap a)
        {
            List<string> d = new List<string>();
            string eqc = Measure.EquationChange(b.Equations, a.Equations); if (eqc != null) d.Add(eqc);
            if (Math.Abs(a.Volume - b.Volume) > 1e-6 * Math.Max(1, b.Volume)) d.Add("volume " + Measure.N(b.Volume) + " -> " + Measure.N(a.Volume) + " mm3");
            if (Math.Abs(a.Area - b.Area) > 1e-6 * Math.Max(1, b.Area)) d.Add("surface " + Measure.N(b.Area) + " -> " + Measure.N(a.Area) + " mm2");
            if (a.SolidBodies != b.SolidBodies) d.Add("solid bodies " + b.SolidBodies + " -> " + a.SolidBodies);
            if (a.Faces != b.Faces) d.Add("faces " + b.Faces + " -> " + a.Faces);
            if (Measure.BoxText(a.Box) != Measure.BoxText(b.Box)) d.Add("bounding box " + Measure.BoxText(b.Box) + " -> " + Measure.BoxText(a.Box));
            HashSet<string> bp = new HashSet<string>(b.Problems), ap = new HashSet<string>(a.Problems);
            foreach (string p in a.Problems) if (!bp.Contains(p)) d.Add("new rebuild problem " + p);
            foreach (string p in b.Problems) if (!ap.Contains(p)) d.Add("rebuild problem gone: " + p);
            Dictionary<int, string> bn = new Dictionary<int, string>(); for (int i = 0; i < b.Ids.Count; i++) if (b.Ids[i] != 0) bn[b.Ids[i]] = b.Features[i];
            for (int i = 0; i < a.Ids.Count; i++) { string was; if (a.Ids[i] != 0 && bn.TryGetValue(a.Ids[i], out was) && was != a.Features[i]) d.Add("renamed or retyped " + was + " -> " + a.Features[i]); }
            return d;
        }

        static string Clip(string s, int max) { return s.Length <= max ? s : s.Substring(0, max) + "\n... (" + (s.Length - max) + " more characters cut)"; }
        static int Process_Id() { return System.Diagnostics.Process.GetCurrentProcess().Id; }
        class Stopwatch_ { System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew(); public long Ms { get { return w.ElapsedMilliseconds; } } }
    }
}
