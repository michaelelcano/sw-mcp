// sw_check interference: does the active part overlap another part placed beside it? The other part is a .SLDPRT or a STEP file
// (a STEP of an assembly brings every component's bodies, as placed in it), moved into the active part's frame by `transform` (the
// same 16 numbers as compare). The overlap of every pair of solid bodies is measured on temporary bodies with the compare machinery
// (lib/Bodies.cs: Pieces with OpIntersect; when SOLIDWORKS returns no common body, the part's volume minus "part minus other", as
// Bodies.Compare works it out). The result is INTERFERENCE: none when the total is at most `tolerance` mm3 (default 0.01), else the
// pieces with their boxes and volumes; when no two bounding boxes overlap, their gap is printed as a lower bound on the clearance.
// With path this is a check of one pair placed by a matrix, not an assembly tool: no mates, no components, no assembly document.
// X4 (P73): with an assembly active and no path, CheckInterfereAsm runs SOLIDWORKS' own interference detection on its components, and
// sw_check clearance (CheckClearance, below) measures the smallest distance between each pair of them; both read only, out of process.
// Like compare it makes bodies, so it runs inside SOLIDWORKS as a built-in script through the in-process host, and it must leave the
// part unchanged and no document open that was not open before: a .SLDPRT that is not open is opened read-only and silently and
// closed again; one that is open already is read as it is (unsaved changes included) and left open. sw_check (src/Check.cs)
// dispatches here with the arguments path, transform, tolerance and body. C# 5.
using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SolidWorks.Interop.sldworks;
using SwMcp.Shared;

namespace SwMcp
{
    public static partial class Tools
    {
        const double InterfereDefaultTolerance = 0.01; // mm3: a shared face or a tangent touch can leave a sliver of mass-property noise
        const int InterfereTimeoutMs = 180000;         // as compare: a STEP import or opening a large part can take a while

        // The script's own members, compiled beside the one-line code. Uses only the library's public calls (Bodies.All, StepBodies,
        // Copy, Apply, Xf, Pieces, Volume, Box, BoxText) and the opening calls of the API (OpenDoc6, CloseDoc, ActivateDoc3).
        const string InterfereMembers = @"
static string __Interfere(string path, double[] m, double tol, string filter, bool isOpen)
{
  IModelDoc2 part = doc; string title = part.GetTitle(), partPath = part.GetPathName();
  if (part.SketchManager.ActiveSketch != null) Fail(""a sketch is still open in '"" + title + ""': Close() it first"");
  if (Bodies.All().Count == 0) Fail(""'"" + title + ""' has no visible solid body"");
  string ext = Path.GetExtension(path).ToLowerInvariant(), file = Path.GetFileName(path);
  List<IBody2> other = ext == "".step"" || ext == "".stp"" ? Bodies.StepBodies(path, filter) : __PartBodies(path, filter, title, partPath, isOpen);
  if (m != null) { MathTransform xf = Bodies.Xf(m); foreach (IBody2 b in other) Bodies.Apply(b, xf); }
  IModelDoc2 now = app.ActiveDoc as IModelDoc2;
  if (now == null || now.GetTitle() != title) Fail(""'"" + title + ""' is not the active document after reading "" + file);
  List<IBody2> mine = Bodies.All();
  double vMine = 0, vOther = 0; foreach (IBody2 b in mine) vMine += Bodies.Volume(b); foreach (IBody2 b in other) vOther += Bodies.Volume(b);
  print(""Interference of '"" + title + ""' with "" + file + (filter != null ? "" (bodies whose name contains '"" + filter + ""')"" : """") + ""; temporary bodies only, neither part is changed:"");
  print(""  transform applied to "" + file + "" (4x4, row by row, mm): "" + Bodies.MatrixText(m));
  print(""  part: "" + mine.Count + "" solid bod"" + (mine.Count == 1 ? ""y"" : ""ies"") + "", "" + SwLib.Ctx.N(vMine) + "" mm3, box "" + __BoxOf(mine));
  print(""  other: "" + other.Count + "" solid bod"" + (other.Count == 1 ? ""y"" : ""ies"") + "", "" + SwLib.Ctx.N(vOther) + "" mm3, box "" + __BoxOf(other) + (m == null ? """" : "" after the transform""));
  double total = 0, gap = double.MaxValue; int pieces = 0, pairs = 0; List<string> spots = new List<string>();
  for (int i = 0; i < mine.Count; i++)
    for (int j = 0; j < other.Count; j++)
    {
      double[] a = Bodies.Box(mine[i]), b = Bodies.Box(other[j]);
      double g = __Gap(a, b); if (g > 0) { gap = Math.Min(gap, g); continue; }
      gap = 0; pairs++;
      int err; List<IBody2> com = Bodies.Pieces(mine[i], other[j], Bodies.OpIntersect, out err);
      if (com != null)
      {
        foreach (IBody2 x in com)
        {
          double v = Bodies.Volume(x); if (v <= 1e-6) continue; total += v; pieces++;
          if (spots.Count < 8) spots.Add(""part body "" + (i + 1) + "" x other body "" + (j + 1) + "": "" + __Vol(v) + "" mm3, box "" + Bodies.BoxText(x)); else if (spots.Count == 8) spots.Add(""..."");
        }
        continue;
      }
      // no common body from SOLIDWORKS: the part body's volume minus what is left of it after taking the other away (as Compare)
      int cerr; List<IBody2> cut = Bodies.Pieces(mine[i], other[j], Bodies.OpCut, out cerr);
      if (cut == null) Fail(""the overlap of part body "" + (i + 1) + "" with "" + file + "" body "" + (j + 1) + "" could not be measured: SOLIDWORKS returned no body for the common volume (error code "" + err + "") nor for the difference (error code "" + cerr + ""). Nothing was changed."");
      double vi = Bodies.Volume(mine[i]), left = 0; foreach (IBody2 x in cut) left += Bodies.Volume(x);
      double c = vi - left; if (c <= Math.Max(1e-6, 2.5e-6 * vi)) continue;   // within the mass-property noise of the body (E2's floor)
      total += c; pieces++;
      if (spots.Count < 8) spots.Add(""part body "" + (i + 1) + "" x other body "" + (j + 1) + "": "" + __Vol(c) + "" mm3 (no common body from SOLIDWORKS, error code "" + err + ""; worked out as the body minus 'body minus other')""); else if (spots.Count == 8) spots.Add(""..."");
    }
  foreach (string sp in spots) print(""  overlap: "" + sp);
  if (total <= tol)
  {
    print(""INTERFERENCE: none (overlap "" + __Vol(total) + "" mm3; tolerance "" + __Vol(tol) + "" mm3)"");
    if (pairs == 0 && gap < double.MaxValue) print(""CLEARANCE: no two bounding boxes overlap; the nearest are "" + SwLib.Ctx.N(gap) + "" mm apart, so the bodies are at least that far apart (the true gap can be larger)."");
    else print(""CLEARANCE: not measured ("" + pairs + "" pair(s) of bodies have overlapping bounding boxes; they may touch without overlapping)."");
    return ""none"";
  }
  print(""INTERFERENCE: "" + pieces + (pieces == 1 ? "" piece, "" : "" pieces, "") + __Vol(total) + "" mm3 (tolerance "" + __Vol(tol) + "" mm3)"");
  return ""overlap"";
}

// Temporary copies of a part file's visible solid bodies, in that part's own coordinates. isOpen: the file is an open document (the
// server checked): its bodies as they are now, and it stays open. Otherwise it is opened read-only and silently, read, and closed.
static List<IBody2> __PartBodies(string path, string filter, string title, string partPath, bool isOpen)
{
  IModelDoc2 src = null; bool opened = false; List<IBody2> r = new List<IBody2>(); List<string> seen = new List<string>();
  try
  {
    object[] docs = app.GetDocuments() as object[];
    if (docs != null) foreach (object o in docs) { IModelDoc2 d = o as IModelDoc2; if (d != null && string.Equals(d.GetPathName(), path, StringComparison.OrdinalIgnoreCase)) src = d; }
    if (src == null)
    {
      if (isOpen) Fail(Path.GetFileName(path) + "" was open when the check started and is not open now"");
      int err = 0, warn = 0;
      src = app.OpenDoc6(path, 1, 3, """", ref err, ref warn) as IModelDoc2;   // swDocPART; swOpenDocOptions_Silent | ReadOnly
      if (src == null) Fail(""SOLIDWORKS could not open "" + Path.GetFileName(path) + "" (OpenDoc6 error "" + err + "", warning "" + warn + "")"");
      opened = true;
    }
    if (src.GetType() != 1) Fail(Path.GetFileName(path) + "" is not a part"");
    object[] bs = ((IPartDoc)src).GetBodies2(0, true) as object[];
    if (bs != null) foreach (object o in bs)
    {
      IBody2 b = (IBody2)o; string n = """"; try { n = b.Name; } catch { }
      seen.Add(n + "" "" + SwLib.Ctx.N(Bodies.Volume(b)) + "" mm3"");
      if (filter != null && n.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
      r.Add(Bodies.Copy(b));
    }
  }
  finally
  {
    try { if (opened && src != null) app.CloseDoc(src.GetPathName()); } catch { }
    try
    {
      IModelDoc2 now = app.ActiveDoc as IModelDoc2;
      if (now == null || now.GetTitle() != title || now.GetPathName() != partPath) { int e2 = 0; app.ActivateDoc3(title, false, 1, ref e2); }
    }
    catch { }
  }
  if (seen.Count == 0) Fail(Path.GetFileName(path) + "" has no visible solid body"");
  if (r.Count == 0) Fail(""no body in "" + Path.GetFileName(path) + "" matches '"" + filter + ""'; its bodies: "" + string.Join(""; "", seen.ToArray()));
  print(""Part "" + Path.GetFileName(path) + "": "" + seen.Count + "" solid bod"" + (seen.Count == 1 ? ""y"" : ""ies"") + "" ("" + string.Join(""; "", seen.ToArray()) + ""), kept "" + r.Count +
    (filter != null ? "" matching '"" + filter + ""'"" : """") + (opened ? ""; opened read-only and closed again."" : ""; read as it is open in SOLIDWORKS (unsaved changes included), and left open.""));
  return r;
}

static double __Gap(double[] a, double[] b)
{
  double s = 0; for (int k = 0; k < 3; k++) { double d = Math.Max(b[k] - a[k + 3], a[k] - b[k + 3]); if (d > 0) s += d * d; }
  return Math.Sqrt(s);
}

static string __BoxOf(List<IBody2> bs)
{
  double[] u = null;
  foreach (IBody2 b in bs) { double[] x = Bodies.Box(b); if (u == null) u = (double[])x.Clone(); else for (int k = 0; k < 3; k++) { u[k] = Math.Min(u[k], x[k]); u[k + 3] = Math.Max(u[k + 3], x[k + 3]); } }
  return u == null ? ""(none)"" : ""["" + string.Join("", "", u.Select(v => SwLib.Ctx.N(v)).ToArray()) + ""]"";
}

static string __Vol(double v) { if (Math.Abs(v) >= 1) return SwLib.Ctx.N(v); double r = Math.Round(v, 6); if (r == 0) r = 0; return r.ToString(""0.######"", CultureInfo.InvariantCulture); }
";

        static ToolResult CheckInterfere(Dictionary<string, object> a)
        {
            if (a == null) a = new Dictionary<string, object>();
            Stopwatch_ clock = new Stopwatch_();

            // ---- arguments, all checked before SOLIDWORKS is touched
            string path = A.S(a, "path", "").Trim().Trim('"').Trim();
            if (path == "")
            {
                // X4: no path with an assembly active checks the assembly's own components (read only, out of process, under the guard).
                IModelDoc2 act = null; int actType = 0;
                try { act = Sw.Doc; if (act != null) actType = act.GetType(); }
                catch (CrashException) { throw; }
                catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; act = null; }
                if (act != null && actType == 2) { IModelDoc2 asmDoc = act; return Fast("sw_check interference", delegate { return CheckInterfereAsm(a, asmDoc); }); }
                return ToolResult.Error("sw_check interference needs path: the full path of the other part, a .SLDPRT or a STEP file (.step or .stp) on this machine. Nothing was done. " +
                    "(With an assembly as the active document and no path, it checks every pair of the assembly's components.)");
            }
            string ext = "";
            try { ext = Path.GetExtension(path).ToLowerInvariant(); if (!Path.IsPathRooted(path)) ext = null; else path = Path.GetFullPath(path); } catch { ext = null; }
            if (ext == null) return ToolResult.Error("path must be a full path on this machine (for example " + Session.WorkDir + "\\lid.SLDPRT), not '" + path + "'. Nothing was done.");
            if (ext == ".sldasm")
                return ToolResult.Error("sw_check interference with path checks the active part against one other part placed by a matrix; it is not an assembly tool (no mates, no components). " +
                    "Export the assembly to STEP and pass that (its bodies come in where the assembly places them), or check the assembly itself: open it (sw_session open), " +
                    "make it the active document and call sw_check interference without path, which checks every pair of its components where the assembly places them. Nothing was done.");
            if (ext == ".slddrw")   // unchanged by X4
                return ToolResult.Error("sw_check interference checks the active part against one other part placed by a matrix; it is not an assembly tool (no mates, no components). " +
                    "Export the assembly to STEP and pass that (its bodies come in where the assembly places them), or check the parts pair by pair. Nothing was done.");
            if (ext != ".sldprt" && ext != ".step" && ext != ".stp") return ToolResult.Error("sw_check interference reads a part (.SLDPRT) or a STEP file (.step, .stp), not " + Path.GetFileName(path) + ". Nothing was done.");
            if (!File.Exists(path)) return ToolResult.Error("File not found: " + path + ". Nothing was done.");
            double[] m; string bad = CompareTransformArg(a, out m);
            if (bad != null) return ToolResult.Error(bad + ". Nothing was done.");
            double tol; string tolBad = InterfereTolerance(a, out tol);
            if (tolBad != null) return ToolResult.Error(tolBad);
            string body = A.S(a, "body", "").Trim(); if (body == "") body = null;

            // ---- the part, the other file and the host
            IModelDoc2 doc = Sw.RequireDoc();
            string title = doc.GetTitle(); int docType = doc.GetType();
            if (docType == 2) return ToolResult.Error("sw_check interference with path checks the active part against another part; " + title + " is an assembly. " +
                "Call sw_check interference without path to check every pair of its components, or activate a part (sw_session activate) to check it against " + Path.GetFileName(path) + ". Nothing was done.");
            if (docType != 1) return ToolResult.Error("sw_check interference works on a part; " + title + " is " + (docType == 3 ? "a drawing" : "not a part") +
                ". Activate the part with sw_session activate. Nothing was done.");
            if (OpenSketch.Of(doc) != null) return ToolResult.Error("A sketch is open in " + title + "; close it first (sw_exec, or the sketch's own Close()). Nothing was done.");
            ISldWorks app = Sw.App;
            // SOLIDWORKS opens one document per file name: an open document with the same file name but another path blocks the open.
            bool isOpen = false;
            if (ext == ".sldprt")
            {
                string fileName = Path.GetFileName(path);
                object[] docs = app.GetDocuments() as object[];
                if (docs != null) foreach (object o in docs)
                {
                    IModelDoc2 d = o as IModelDoc2; if (d == null) continue;
                    int dt = 0; try { dt = d.GetType(); } catch { }
                    if (dt != 1) continue;   // a drawing or assembly may share the part's name (bracket.SLDDRW beside bracket.SLDPRT)
                    string dp = ""; try { dp = d.GetPathName(); } catch { }
                    if (dp != "" && string.Equals(HostConfig.Canonical(dp), HostConfig.Canonical(path), StringComparison.OrdinalIgnoreCase)) { isOpen = true; path = dp; continue; }
                    string dn = dp != "" ? Path.GetFileName(dp) : d.GetTitle();
                    if (string.Equals(Path.GetFileNameWithoutExtension(dn), Path.GetFileNameWithoutExtension(fileName), StringComparison.OrdinalIgnoreCase))
                        return ToolResult.Error("Another open document is named " + d.GetTitle() + (dp != "" ? " (" + dp + ")" : "") + ", and SOLIDWORKS cannot open two documents with the same file name, so " + path +
                            " could not be read. Close that document first, or export " + fileName + " to STEP and pass that. Nothing was done.");
                }
            }
            string hostNote; bool hostBusy; object host = Host.Find(Sw.Pid, out hostNote, out hostBusy);
            if (host == null && hostBusy)
                return ToolResult.Error("The in-process host is loaded, but " + (hostNote ?? "SOLIDWORKS did not accept the call").TrimEnd('.', ' ') + ". Nothing was done. Look with sw_status and sw_dialog, then retry.");
            if (host == null)
                return ToolResult.Error("sw_check interference makes temporary bodies, which this server does only inside SOLIDWORKS, and " +
                    (hostNote ?? "the in-process host is not available").TrimEnd('.', ' ') + ". Nothing was done.\nFix: load the host with sw_session action load_host, then call sw_check interference again.");

            string header = "sw_check interference: " + title + " against " + path + (body != null ? " (bodies whose name contains '" + body + "')" : "") + "\n" +
                "transform (4x4, row by row, mm, applied to the other part): " + SwLib.Bodies.MatrixText(m) + "; tolerance " + CompareNum(tol) + " mm3.";
            string code = "return __Interfere(" + CompareCs(path) + ", " + CompareCsDoubles(m) + ", " + CompareNum(tol) + ", " + CompareCs(body) + ", " + (isOpen ? "true" : "false") + ");";
            CompilerResults cr; string compileErr = CompileScript(code, InterfereMembers, out cr);
            if (compileErr != null) return ToolResult.Error(header + "\nThe interference script did not compile (an sw-mcp build problem; nothing was run):\n" + compileErr);

            // ---- run inside SOLIDWORKS
            Snap before = Measure.Take(doc);
            List<string> docsBefore = CompareDocTitles(app);
            Dictionary<string, string> disk = Session.DiskStamps(app);
            Session.Settle(doc, 300, true); // let SOLIDWORKS finish pending UI work first, as sw_exec does
            ScriptOutcome o2; Dictionary<string, object> raw;
            Sw.GuardEnter("sw_check interference");
            try
            {
                Dictionary<string, object> req = new Dictionary<string, object>();
                req["doc_title"] = before == null ? title : before.Title;
                req["deadline_ms"] = Math.Max(1000, TimeoutMs(a, InterfereTimeoutMs) - (int)clock.Ms - 5000);
                req["keep_selection_after"] = false;
                try { o2 = Host.Run(host, ScriptPath(cr), req, out raw); }
                catch (Exception e)
                {
                    if (Sw.LooksDead(e))
                        return ToolResult.Error(Sw.CrashReport("sw_check interference") + "\n" + header + "\nThe check was running inside SOLIDWORKS (in-process host); its output went with the process. The part was not saved by this call.");
                    string dc0 = Session.DiskChanges(disk);
                    return ToolResult.Error(header + "\nThe call to the in-process host failed: " + Sw.Describe(e) + ". Whether the check ran, and how far, is unknown. " +
                        "Check with sw_status that " + title + " is the active document and that no other document was left open." + (dc0 != null ? "\n" + dc0 : ""));
                }
            }
            finally { Sw.GuardExit(); }

            StringBuilder output = new StringBuilder(o2.Output ?? "");
            string failure = o2.Failed ? o2.ErrorText() : null;
            if (o2.Corrupted) return InternalFault(failure, output, disk, o2.Ms, true, o2.FaultIn ?? (o2.HostError != null ? "preparing the run" : null), o2.HostError ?? o2.SketchNote);
            if (o2.HostError != null)
            {
                string dc1 = Session.DiskChanges(disk);
                return ToolResult.Error(header + "\nThe in-process host did not run the check: " + o2.HostError + (dc1 != null ? "\n" + dc1 : ""));
            }

            // ---- after: the part must be active and unchanged, and nothing left open that was not open before
            StringBuilder sb = new StringBuilder(header + "\n");
            if (failure != null) sb.Append("INTERFERENCE CHECK FAILED (no verdict): " + failure + "\n");
            string text = output.ToString().Replace("\r\n", "\n").TrimEnd();
            if (text.Length > 0) sb.Append(Clip(text, 12000) + "\n");
            bool problem = failure != null;
            IModelDoc2 now = null; try { now = app.ActiveDoc as IModelDoc2; } catch { }
            Snap after = Measure.Take(now);
            string delta = Measure.Delta(before, after);
            if (after != null && before != null && after.Title == before.Title && delta.StartsWith("Measured change: none", StringComparison.Ordinal))
                sb.Append("The part was not changed: " + delta.Replace("\r\n", "\n").Split('\n')[0] + "\n");
            else { problem = true; sb.Append("WARNING: the check should leave the part as it was, but:\n" + delta + "\n"); }
            List<string> left = CompareDocTitles(app).Where(t => !docsBefore.Contains(t)).ToList();
            if (left.Count > 0) { problem = true; sb.Append("WARNING: documents left open by the check: " + string.Join(", ", left.ToArray()) + ". Close them without saving.\n"); }
            string dc = Session.DiskChanges(disk); if (dc != null) { problem = true; sb.Append(dc + "\n"); }
            sb.Append("(" + o2.Ms + " ms; ran inside SOLIDWORKS through SwMcpHost as one call" + (o2.Returned != null && failure == null ? "; verdict " + o2.Returned : "") + ")");
            if (problem) return ToolResult.Error(sb.ToString());
            return new ToolResult().Text(sb.ToString());
        }

        // tolerance (both interference checks): the overlap in mm3 that still counts as none; the refusal, or null.
        static string InterfereTolerance(Dictionary<string, object> a, out double tol)
        {
            tol = InterfereDefaultTolerance; object to;
            if (a.TryGetValue("tolerance", out to) && to != null)
            {
                try { tol = Convert.ToDouble(to, CultureInfo.InvariantCulture); }
                catch { return "tolerance must be a number: the largest overlap in mm3 that still counts as none (default " + CompareNum(InterfereDefaultTolerance) + "). Nothing was done."; }
                if (double.IsNaN(tol) || double.IsInfinity(tol) || tol < 0) return "tolerance must be a volume in mm3, 0 or more, not " + CompareNum(tol) + ". Nothing was done.";
            }
            return null;
        }

        // ---------------------------------------------------------------- X4: interference on an assembly (P73)
        // SOLIDWORKS' own interference detection (IAssemblyDoc.InterferenceDetectionManager) over every pair of components where the
        // assembly places them. Coincidence is not counted (TreatCoincidenceAsInterference false: two plates touching on a face read
        // nothing, P73), and volumes are exact (P73: 4679.2 mm3 for two plates overlapping 30 x 4 x 40 less two half holes, worked out by
        // hand; 1 to 2 s on three components). Every result is read before Done(), which releases the manager and is called whatever
        // happens. Read only (nothing selected, made or saved), so it runs out of process under the guard, on the user's assembly too.
        // The manager's options are the assembly's own (its Interference Detection dialog): each one the check depends on is set for the
        // call and put back before Done(), so hidden components and the parts inside sub-assemblies count, as AsmParts counts them, and
        // the user's settings stay as they were (review 2026-12-12, finding 4). GetInterferences is one blocking call that cannot be
        // stopped, so an assembly over InterfereMaxComponents parts is refused before it starts (finding 7; clearance caps itself too).
        const int InterfereMaxComponents = 150;

        static ToolResult CheckInterfereAsm(Dictionary<string, object> a, IModelDoc2 doc)
        {
            string title = doc.GetTitle();
            List<string> partOnly = new List<string>();
            foreach (string k in new string[] { "transform", "body" }) { object v; if (a.TryGetValue(k, out v) && v != null) partOnly.Add(k); }
            if (partOnly.Count > 0)
                return ToolResult.Error("sw_check interference on the assembly " + title + " checks its components where the assembly places them; " + string.Join(" and ", partOnly.ToArray()) +
                    (partOnly.Count == 1 ? " belongs" : " belong") + " to the part check with path. Leave " + (partOnly.Count == 1 ? "it" : "them") + " out. Nothing was done.");
            double tol; string tolBad = InterfereTolerance(a, out tol); if (tolBad != null) return ToolResult.Error(tolBad);
            if (OpenSketch.Of(doc) != null) return ToolResult.Error("A sketch is open in " + title + "; close it first. Nothing was done.");
            Stopwatch_ clock = new Stopwatch_();
            int n = AsmParts(doc).Count;
            if (n > InterfereMaxComponents)
                return ToolResult.Error("sw_check interference on " + title + ": " + n + " components, more than the " + InterfereMaxComponents + " this check runs in one call (SOLIDWORKS' interference detection cannot be stopped once started). Check a sub-assembly, or suppress what is not in question. Nothing was checked.");
            bool dirtyBefore = false; try { dirtyBefore = doc.GetSaveFlag(); } catch { }
            List<string> found = new List<string>(), small = new List<string>(); double total = 0; int counted = 0, centres = 0;
            List<string> optNotes = new List<string>(), optBad = new List<string>(); List<KeyValuePair<string, Action>> undo = new List<KeyValuePair<string, Action>>();
            IInterferenceDetectionMgr m = null;
            try
            {
                m = ((IAssemblyDoc)doc).InterferenceDetectionManager;
                if (m == null) return ToolResult.Error("SOLIDWORKS gave no interference detection for " + title + " (IAssemblyDoc.InterferenceDetectionManager returned null). Nothing was checked.");
                IInterferenceDetectionMgr mm = m;
                InterfereOption("treat coincidence as interference", delegate { return mm.TreatCoincidenceAsInterference; }, delegate(bool on) { mm.TreatCoincidenceAsInterference = on; }, false, undo, optNotes, optBad);
                InterfereOption("ignore hidden bodies/components", delegate { return mm.IgnoreHiddenBodies; }, delegate(bool on) { mm.IgnoreHiddenBodies = on; }, false, undo, optNotes, optBad);
                InterfereOption("treat sub-assemblies as components", delegate { return mm.TreatSubAssembliesAsComponents; }, delegate(bool on) { mm.TreatSubAssembliesAsComponents = on; }, false, undo, optNotes, optBad);
                InterfereOption("include multibody part interferences", delegate { return mm.IncludeMultibodyPartInterferences; }, delegate(bool on) { mm.IncludeMultibodyPartInterferences = on; }, false, undo, optNotes, optBad);
                object[] all = m.GetInterferences() as object[];
                if (all != null) foreach (object io in all)
                {
                    IInterference it = io as IInterference; if (it == null) continue;
                    double v = it.Volume * 1e9;
                    string who = InterferencePair(it.Components as object[]);
                    if (v <= tol) { small.Add(who + " (" + AsmVol(v) + " mm3)"); continue; }
                    counted++; total += v;
                    string centre = InterferenceCentre(it); if (centre != null) centres++;
                    found.Add("  " + who + ": " + AsmVol(v) + " mm3" + (centre != null ? ", overlap centre " + centre + " mm" : ""));
                }
            }
            finally
            {
                // the options as they were, in reverse order, before Done() releases the manager
                for (int i = undo.Count - 1; i >= 0; i--)
                {
                    try { undo[i].Value(); } catch (Exception e) { if (Sw.LooksDead(e)) throw; optBad.Add("'" + undo[i].Key + "' could not be put back (" + Sw.Describe(e) + "); set it again in the Interference Detection dialog"); }
                }
                if (m != null) { try { m.Done(); } catch { } }
            }

            StringBuilder sb = new StringBuilder("sw_check interference: " + title + ", every pair of its " + n + " components where the assembly places them " +
                "(SOLIDWORKS' interference detection; faces that touch are not interference; hidden components and the parts inside sub-assemblies count; tolerance " + CompareNum(tol) + " mm3):\n");
            foreach (string f in found) sb.Append(f + "\n");
            if (counted > 0 && centres < counted) sb.Append("  (the overlap centre is given where SOLIDWORKS returns the overlap as a body)\n");
            if (small.Count > 0) sb.Append("  not counted, at or under the tolerance: " + string.Join("; ", small.ToArray()) + "\n");
            sb.Append(counted == 0 ? "INTERFERENCE: none (" + n + " components)\n" : "INTERFERENCE: " + counted + " pairs, " + AsmVol(total) + " mm3\n");
            bool dirtyNow = false; try { dirtyNow = doc.GetSaveFlag(); } catch { }
            foreach (string o in optNotes) sb.Append("Note: " + o + ".\n");
            foreach (string o in optBad) sb.Append("WARNING: " + o + ".\n");
            if (!dirtyBefore && dirtyNow) sb.Append("Note: the check marked the assembly as changed (the interference detection settings, " + (undo.Count > 0 ? "set for the check and put back" : "read by the check") + "); no geometry was changed and nothing was saved.\n");
            sb.Append("(" + clock.Ms + " ms; out of process; nothing was saved)");
            ToolResult res = new ToolResult().Text(sb.ToString()); res.IsError = optBad.Count > 0; return res;
        }

        // One option of the interference manager set to want for the check; its put-back (the value it had) is added to undo. An option
        // that cannot be read is left alone (noted: the result follows the assembly's own setting); one that cannot be set is a warning.
        static void InterfereOption(string name, Func<bool> get, Action<bool> set, bool want, List<KeyValuePair<string, Action>> undo, List<string> notes, List<string> bad)
        {
            bool was;
            try { was = get(); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; notes.Add("the option '" + name + "' could not be read, so it was left as the assembly has it and the result follows it"); return; }
            if (was == want) return;
            try { set(want); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; bad.Add("the option '" + name + "' is " + (was ? "on" : "off") + " in this assembly and could not be turned " + (want ? "on" : "off") + " for the check (" + Sw.Describe(e) + "), so the result follows it"); return; }
            undo.Add(new KeyValuePair<string, Action>(name, delegate { set(was); }));
        }

        // "Base plate / Pin": the components of one interference, by instance name.
        static string InterferencePair(object[] cs)
        {
            if (cs == null || cs.Length == 0) return "(components not given)";
            List<string> names = new List<string>(); foreach (object o in cs) { IComponent2 c = o as IComponent2; names.Add(c == null ? "?" : CompName(c)); }
            return string.Join(" / ", names.ToArray());
        }

        // "(x, y, z)" in assembly mm: the centre of the overlap body's box, when SOLIDWORKS gives the overlap as a body; null otherwise.
        // P73 read Volume and Components only, so the body is reached late bound (GetInterferenceBody, else InterferenceBody) and a
        // member this install does not have only drops the centre.
        static string InterferenceCentre(IInterference it)
        {
            object bo = LateCall(it, "GetInterferenceBody"); if (bo == null) bo = LateGet(it, "InterferenceBody");
            IBody2 b = bo as IBody2; if (b == null) return null;
            double[] x = null; try { x = b.GetBodyBox() as double[]; } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
            if (x == null || x.Length < 6) return null;
            return "(" + SwLib.Ctx.N((x[0] + x[3]) * 500) + ", " + SwLib.Ctx.N((x[1] + x[4]) * 500) + ", " + SwLib.Ctx.N((x[2] + x[5]) * 500) + ")";
        }

        // mm3 for the assembly checks: always one decimal from 1 mm3 up (71.2, 3840.0, as P73 printed them), else up to 6 decimals.
        static string AsmVol(double v) { return Math.Abs(v) >= 1 ? Math.Round(v, 1).ToString("0.0", CultureInfo.InvariantCulture) : SwLib.Ctx.N(v, 6); }

        // The components the assembly checks look at, in the order SOLIDWORKS lists them: every component (in sub-assemblies too,
        // IAssemblyDoc.GetComponents(false)) less suppressed ones and sub-assemblies themselves (their parts are listed on their own).
        static List<IComponent2> AsmParts(IModelDoc2 doc)
        {
            List<IComponent2> r = new List<IComponent2>();
            object[] cs = ((IAssemblyDoc)doc).GetComponents(false) as object[];
            if (cs != null) foreach (object o in cs)
            {
                IComponent2 c = o as IComponent2; if (c == null) continue;
                bool sup = false; string p = "";
                try { sup = c.IsSuppressed(); p = c.GetPathName() ?? ""; } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
                if (sup || p.EndsWith(".sldasm", StringComparison.OrdinalIgnoreCase)) continue;
                r.Add(c);
            }
            return r;
        }

        // ---------------------------------------------------------------- X4: clearance on an assembly (P73)
        // The smallest distance between each pair of components: both selected (IComponent2.Select4), IMeasure.Calculate(null) with
        // ArcOption 1, IMeasure.Distance in metres (P73: 0.1 mm measured as 0.1 for the pin in its hole, 27.0002 mm for the free pin above
        // the plate). A pair at most ClearanceTouchMm apart touches (a mate face to face, or an overlap, which sw_check interference tells
        // apart): counted, not listed. A pair closer than min_mm and not touching is listed. At most ClearanceMaxComponents components
        // (435 measures); the rest are named and not measured, and no pair is started in the last 20 s of the time limit. The selection
        // is cleared before and after each pair; nothing else changes.
        const double ClearanceDefaultMm = 0.3;   // mm: the printed-fit rule (DESIGN X4: the default from the CAD rules page)
        const double ClearanceTouchMm = 0.0005;  // mm: at or under this, two components touch
        const int ClearanceMaxComponents = 30;

        static ToolResult CheckClearance(Dictionary<string, object> a)
        {
            if (a == null) a = new Dictionary<string, object>();
            double min = ClearanceDefaultMm; object mo;
            if (a.TryGetValue("min_mm", out mo) && mo != null)
            {
                try { min = Convert.ToDouble(mo, CultureInfo.InvariantCulture); }
                catch { return ToolResult.Error("min_mm must be a number: the clearance in mm under which a pair of components that does not touch is listed (default " + SwLib.Ctx.N(ClearanceDefaultMm) + "). Nothing was done."); }
                if (double.IsNaN(min) || double.IsInfinity(min) || min <= 0) return ToolResult.Error("min_mm must be a distance in mm above 0, not " + SwLib.Ctx.N(min) + ". Nothing was done.");
            }
            IModelDoc2 doc = Sw.RequireDoc(); string title = doc.GetTitle(); int type = doc.GetType();
            if (type != 2)
                return ToolResult.Error("sw_check clearance measures between the components of an assembly; the active document '" + title + "' is " + (type == 1 ? "a part" : type == 3 ? "a drawing" : "not an assembly") +
                    ". Activate the assembly with sw_session activate" + (type == 1 ? ", or check this part against another with sw_check interference and path (it gives the gap when their boxes do not overlap)" : "") + ". Nothing was done.");
            if (OpenSketch.Of(doc) != null) return ToolResult.Error("A sketch is open in " + title + "; close it first. Nothing was done.");
            Stopwatch_ clock = new Stopwatch_();
            List<IComponent2> comps = AsmParts(doc); List<string> beyond = new List<string>(); int all = comps.Count;
            if (comps.Count > ClearanceMaxComponents) { for (int i = ClearanceMaxComponents; i < comps.Count; i++) beyond.Add(CompName(comps[i])); comps = comps.GetRange(0, ClearanceMaxComponents); }
            int pairs = comps.Count * (comps.Count - 1) / 2, budget = TimeoutMs(a, CheckClearanceTimeoutMs) - 20000;
            List<string> under = new List<string>(), touching = new List<string>(), failed = new List<string>(); int measured = 0, late = 0;
            try
            {
                for (int i = 0; i < comps.Count; i++)
                    for (int j = i + 1; j < comps.Count; j++)
                    {
                        if (clock.Ms > budget) { late++; continue; }
                        string who = CompName(comps[i]) + " / " + CompName(comps[j]); double d;
                        string err = MeasureBetween(doc, comps[i], comps[j], out d);
                        if (err != null) { failed.Add(who + " (" + err + ")"); continue; }
                        measured++;
                        if (d <= ClearanceTouchMm) touching.Add(who);
                        else if (d < min) under.Add("  " + who + ": " + SwLib.Ctx.N(d) + " mm");
                    }
            }
            finally { try { doc.ClearSelection2(true); } catch { } }

            StringBuilder sb = new StringBuilder("sw_check clearance: " + title + ", " + all + " components, " + pairs + " pairs, each measured by IMeasure (smallest distance); pairs under min_mm " + SwLib.Ctx.N(min) + " mm that do not touch are listed:\n");
            foreach (string u in under) sb.Append(u + "\n");
            if (touching.Count > 0)
                sb.Append("Touching (0 mm: a mate face to face, or an overlap, which sw_check interference tells apart): " + touching.Count + " pairs" +
                    (touching.Count <= 10 ? ": " + string.Join("; ", touching.ToArray()) : ", " + string.Join("; ", touching.GetRange(0, 10).ToArray()) + " and " + (touching.Count - 10) + " more") + ".\n");
            if (failed.Count > 0) sb.Append("NOT MEASURED: " + string.Join("; ", failed.ToArray()) + ".\n");
            if (late > 0) sb.Append("NOT MEASURED: " + late + " pairs, not started near the time limit (timeout_s raises it).\n");
            if (beyond.Count > 0)
                sb.Append("Only the first " + ClearanceMaxComponents + " of " + all + " components were measured; not measured: " + (beyond.Count <= 12 ? string.Join(", ", beyond.ToArray()) : string.Join(", ", beyond.GetRange(0, 12).ToArray()) + " and " + (beyond.Count - 12) + " more") + ".\n");
            int missed = failed.Count + late; string scope = beyond.Count > 0 ? " of the first " + ClearanceMaxComponents + " components" : "";
            if (under.Count > 0) sb.Append("CLEARANCE: " + under.Count + " pairs under " + SwLib.Ctx.N(min) + " mm and not touching (" + measured + " pairs measured" + (missed > 0 ? ", " + missed + " not measured" : "") + ")\n");
            else if (missed > 0) sb.Append("CLEARANCE: no measured pair" + scope + " is under " + SwLib.Ctx.N(min) + " mm, but " + missed + " of " + pairs + " pairs were not measured\n");
            else sb.Append("CLEARANCE: all pairs" + scope + " >= " + SwLib.Ctx.N(min) + " mm or touching (" + measured + " pairs)\n");
            sb.Append("(" + clock.Ms + " ms; the selection was cleared; nothing was changed)");
            ToolResult r = new ToolResult().Text(sb.ToString()); r.IsError = missed > 0; return r;
        }

        // One pair: both components selected, IMeasure's smallest distance in mm (P73). The reason it could not be measured, or null.
        static string MeasureBetween(IModelDoc2 doc, IComponent2 c1, IComponent2 c2, out double mm)
        {
            mm = double.NaN;
            try
            {
                doc.ClearSelection2(true);
                if (!c1.Select4(false, null, false)) return "could not select " + CompName(c1);
                if (!c2.Select4(true, null, false)) return "could not select " + CompName(c2);
                IMeasure ms = doc.Extension.CreateMeasure(); if (ms == null) return "CreateMeasure returned null";
                ms.ArcOption = 1;
                if (!ms.Calculate(null)) return "IMeasure.Calculate returned false";
                double d = ms.Distance;
                if (double.IsNaN(d) || d < 0)
                {
                    // Two components that touch or overlap give Distance -1 with IsIntersect true (T9, 2026-12-14: the six face-to-face
                    // pairs of the food camera module): that is 0 mm, which interference tells apart from an overlap.
                    bool hit = false; try { hit = ms.IsIntersect; } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
                    if (!hit) return "IMeasure gave no distance";
                    mm = 0; return null;
                }
                mm = d * 1000; return null;
            }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; return Sw.Describe(e); }
            finally { try { doc.ClearSelection2(true); } catch { } }
        }
    }
}
