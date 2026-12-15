// sw_check compare (docs/DESIGN.md E5): the active part's single solid body against a body of a STEP file, both ways, with temporary
// bodies only; a port of an earlier comparison script. The STEP bodies are moved by `transform` (16 numbers, a 4x4 matrix row by row with
// the translation in mm as the 4th, 8th and 12th numbers, applied to the STEP bodies; omitted = identity), and the result is MATCH when
// each one-way difference (part minus STEP, STEP minus part) is at most `tolerance` mm3 (default 0.01, T1's criterion).
// It imports a file and makes bodies, so it runs inside SOLIDWORKS: a built-in script that calls SwLib.Bodies.Compare (lib/Bodies.cs),
// compiled as sw_exec compiles scripts and run through the in-process host (SwMcpHost) as one call. Without the host nothing is done.
// G1: the comparison is temporary use of the STEP geometry; the part is measured before and after and must come back unchanged, and no
// imported document may be left open. sw_check (src/Check.cs) dispatches here with the arguments path, transform, tolerance and the
// optional body (part of the STEP body's name). C# 5.
using System;
using System.CodeDom.Compiler;
using System.Collections;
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
        const double CompareDefaultTolerance = 0.01; // mm3 each way (DESIGN 8, T1: "leaves nothing either way (< 0.01 mm3)")
        const int CompareTimeoutMs = 180000;         // a large STEP import can take a while

        static ToolResult CheckCompare(Dictionary<string, object> a)
        {
            if (a == null) a = new Dictionary<string, object>();
            Stopwatch_ clock = new Stopwatch_();

            // ---- arguments, all checked before SOLIDWORKS is touched
            string path = A.S(a, "path", "").Trim().Trim('"').Trim();
            if (path == "") return ToolResult.Error("sw_check compare needs path: the full path of a STEP file (.step or .stp) on this machine. Nothing was done.");
            string ext = "";
            try { ext = Path.GetExtension(path).ToLowerInvariant(); if (!Path.IsPathRooted(path)) ext = null; } catch { ext = null; }
            if (ext == null) return ToolResult.Error("path must be a full path on this machine (for example " + Session.WorkDir + "\\part.step), not '" + path + "'. Nothing was done.");
            if (ext != ".step" && ext != ".stp") return ToolResult.Error("sw_check compare reads STEP files only (.step, .stp), not " + Path.GetFileName(path) + ". Nothing was done.");
            if (!File.Exists(path)) return ToolResult.Error("STEP file not found: " + path + ". Nothing was done.");
            double[] m; string bad = CompareTransformArg(a, out m);
            if (bad != null) return ToolResult.Error(bad + ". Nothing was done.");
            double tol; bad = CompareToleranceArg(a, out tol);
            if (bad != null) return ToolResult.Error(bad + ". Nothing was done.");
            string body = A.S(a, "body", "").Trim(); if (body == "") body = null;

            // ---- the part and the host
            IModelDoc2 doc = Sw.RequireDoc();
            string title = doc.GetTitle(); int docType = doc.GetType();
            if (docType != 1) return ToolResult.Error("sw_check compare works on a part with one solid body; " + title + " is " + (docType == 2 ? "an assembly" : docType == 3 ? "a drawing" : "not a part") + ". Activate the part with sw_session activate. Nothing was done.");
            if (OpenSketch.Of(doc) != null) return ToolResult.Error("A sketch is open in " + title + "; close it first (sw_exec, or the sketch's own Close()). Nothing was done.");
            string hostNote; bool hostBusy; object host = Host.Find(Sw.Pid, out hostNote, out hostBusy);
            if (host == null && hostBusy)
                return ToolResult.Error("The in-process host is loaded, but " + (hostNote ?? "SOLIDWORKS did not accept the call").TrimEnd('.', ' ') + ". Nothing was done. Look with sw_status and sw_dialog, then retry.");
            if (host == null)
                return ToolResult.Error("sw_check compare imports the STEP file and makes temporary bodies, which this server does only inside SOLIDWORKS, and " +
                    (hostNote ?? "the in-process host is not available").TrimEnd('.', ' ') + ". Nothing was done.\n" +
                    "Fix: load the host with sw_session action load_host, then call sw_check compare again. The same comparison is the library call " +
                    "SwLib.Bodies.Compare(path, transform, tolerance, body) in an sw_exec script, which needs the host too.");

            string header = "sw_check compare: " + title + " against " + path + (body != null ? " (STEP bodies whose name contains '" + body + "')" : "") + "\n" +
                "transform (4x4, row by row, mm, applied to the STEP bodies): " + SwLib.Bodies.MatrixText(m) + "; tolerance " + CompareNum(tol) + " mm3 each way.";
            string code = "return SwLib.Bodies.Compare(" + CompareCs(path) + ", " + CompareCsDoubles(m) + ", " + CompareNum(tol) + ", " + CompareCs(body) + ").Verdict;";
            CompilerResults cr; string compileErr = CompileScript(code, "", out cr);
            if (compileErr != null) return ToolResult.Error(header + "\nThe comparison script did not compile (an sw-mcp build problem; nothing was run):\n" + compileErr);

            // ---- run inside SOLIDWORKS
            ISldWorks app = Sw.App;
            Snap before = Measure.Take(doc);
            List<string> docsBefore = CompareDocTitles(app);
            Dictionary<string, string> disk = Session.DiskStamps(app);
            Session.Settle(doc, 300, true); // let SOLIDWORKS finish pending UI work first, as sw_exec does
            ScriptOutcome o; Dictionary<string, object> raw;
            Sw.GuardEnter("sw_check compare");
            try
            {
                Dictionary<string, object> req = new Dictionary<string, object>();
                req["doc_title"] = before == null ? title : before.Title;
                req["deadline_ms"] = Math.Max(1000, TimeoutMs(a, CompareTimeoutMs) - (int)clock.Ms - 5000);
                req["keep_selection_after"] = false;
                try { o = Host.Run(host, ScriptPath(cr), req, out raw); }
                catch (Exception e)
                {
                    if (Sw.LooksDead(e))
                        return ToolResult.Error(Sw.CrashReport("sw_check compare") + "\n" + header + "\nThe comparison was running inside SOLIDWORKS (in-process host); its output went with the process. The part was not saved by this call.");
                    string dc0 = Session.DiskChanges(disk);
                    return ToolResult.Error(header + "\nThe call to the in-process host failed: " + Sw.Describe(e) + ". Whether the comparison ran, and how far, is unknown. " +
                        "Check with sw_status that " + title + " is the active document and that no imported document was left open." + (dc0 != null ? "\n" + dc0 : ""));
                }
            }
            finally { Sw.GuardExit(); }

            StringBuilder output = new StringBuilder(o.Output ?? "");
            string failure = o.Failed ? o.ErrorText() : null;
            // An access violation inside SOLIDWORKS (caught by the host): no more reads, as sw_exec does.
            if (o.Corrupted) return InternalFault(failure, output, disk, o.Ms, true, o.FaultIn ?? (o.HostError != null ? "preparing the run" : null), o.HostError ?? o.SketchNote);
            if (o.HostError != null)
            {
                string dc1 = Session.DiskChanges(disk);
                return ToolResult.Error(header + "\nThe in-process host did not run the comparison: " + o.HostError + (dc1 != null ? "\n" + dc1 : ""));
            }

            // ---- after: the part must be active and unchanged, and nothing imported left open
            StringBuilder sb = new StringBuilder(header + "\n");
            if (failure != null) sb.Append("COMPARE FAILED (no verdict): " + failure + "\n");
            string text = output.ToString().Replace("\r\n", "\n").TrimEnd();
            if (text.Length > 0) sb.Append(Clip(text, 12000) + "\n");
            bool problem = failure != null;
            IModelDoc2 now = null; try { now = app.ActiveDoc as IModelDoc2; } catch { }
            Snap after = Measure.Take(now);
            string delta = Measure.Delta(before, after);
            if (after != null && before != null && after.Title == before.Title && delta.StartsWith("Measured change: none", StringComparison.Ordinal))
                sb.Append("The part was not changed: " + delta.Replace("\r\n", "\n").Split('\n')[0] + "\n");
            else { problem = true; sb.Append("WARNING: the comparison should leave the part as it was, but:\n" + delta + "\n"); }
            List<string> left = CompareDocTitles(app).Where(t => !docsBefore.Contains(t)).ToList();
            if (left.Count > 0) { problem = true; sb.Append("WARNING: documents left open by the import: " + string.Join(", ", left.ToArray()) + ". Close them without saving.\n"); }
            string dc = Session.DiskChanges(disk); if (dc != null) { problem = true; sb.Append(dc + "\n"); }
            sb.Append("(" + o.Ms + " ms; ran inside SOLIDWORKS through SwMcpHost as one call" + (o.Returned != null && failure == null ? "; verdict " + o.Returned : "") + ")");
            if (problem) return ToolResult.Error(sb.ToString());
            return new ToolResult().Text(sb.ToString());
        }

        // transform: absent or null = identity; else 16 numbers row by row (or 4 rows of 4), rigid, last row 0, 0, 0, 1.
        static string CompareTransformArg(Dictionary<string, object> a, out double[] m)
        {
            m = null; object o; if (!a.TryGetValue("transform", out o) || o == null) return null;
            List<object> items = new List<object>();
            string s = o as string;
            if (s != null)
            {
                foreach (string p in s.Replace("[", " ").Replace("]", " ").Split(new char[] { ',', ';', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)) items.Add(p);
                if (items.Count == 0) return null;
            }
            else
            {
                IEnumerable e = o as IEnumerable;
                if (e == null) return "transform must be an array of 16 numbers: a 4x4 matrix row by row, with the translation (x, y, z in mm) as the 4th, 8th and 12th numbers and the last row 0, 0, 0, 1";
                foreach (object x in e)
                {
                    IEnumerable row = x as IEnumerable;
                    if (row != null && !(x is string)) { foreach (object y in row) items.Add(y); } // 4 rows of 4
                    else items.Add(x);
                }
            }
            double[] r = new double[items.Count];
            for (int i = 0; i < items.Count; i++)
            {
                try { r[i] = Convert.ToDouble(items[i], CultureInfo.InvariantCulture); }
                catch { return "transform number " + (i + 1) + " ('" + Convert.ToString(items[i], CultureInfo.InvariantCulture) + "') is not a number"; }
            }
            string bad = SwLib.Bodies.CheckMatrix(r); if (bad != null) return bad;
            m = SwLib.Bodies.IsIdentity(r) ? null : r;
            return null;
        }

        static string CompareToleranceArg(Dictionary<string, object> a, out double tol)
        {
            tol = CompareDefaultTolerance; object o; if (!a.TryGetValue("tolerance", out o) || o == null) return null;
            try { tol = Convert.ToDouble(o, CultureInfo.InvariantCulture); }
            catch { return "tolerance must be a number: the largest volume in mm3 each one-way difference may have for MATCH (default " + CompareNum(CompareDefaultTolerance) + ")"; }
            if (double.IsNaN(tol) || double.IsInfinity(tol) || tol < 0) return "tolerance must be a volume in mm3, 0 or more, not " + CompareNum(tol);
            return null;
        }

        // A C# literal for a string (verbatim) or null.
        static string CompareCs(string s) { return s == null ? "null" : "@\"" + s.Replace("\"", "\"\"") + "\""; }
        static string CompareNum(double v) { return v.ToString("R", CultureInfo.InvariantCulture); }
        static string CompareCsDoubles(double[] m)
        {
            if (m == null) return "null";
            return "new double[] { " + string.Join(", ", m.Select(v => CompareNum(v)).ToArray()) + " }";
        }

        static List<string> CompareDocTitles(ISldWorks app)
        {
            List<string> r = new List<string>();
            try
            {
                object[] docs = app.GetDocuments() as object[];
                if (docs != null) foreach (object d in docs) { try { r.Add(((IModelDoc2)d).GetTitle()); } catch { } }
            }
            catch { }
            return r;
        }
    }
}
