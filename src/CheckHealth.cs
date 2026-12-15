// sw_check health (docs/DESIGN.md E1): section 5's modeling rules on the active part, through SwLib.Rules.Check (lib/Rules.cs), the same
// code a script reaches with Expect.Healthy. Read-only (no selection, no sketch opened, nothing written), so it runs out of process and is
// allowed on a part this server did not create. sw_check (src/Check.cs) dispatches here with the arguments feature and verbose.
// On an assembly (X2, X3): the library's assembly rules (SwLib.AsmRead.Problems, lib/AsmRead.cs), printed in the part check's format:
// a first line with what was read, the findings ERROR first, then NOTE and INFO, and the same closing HEALTH line. C# 5.
using System;
using System.Collections.Generic;
using System.Text;
using SolidWorks.Interop.sldworks;

namespace SwMcp
{
    public static partial class Tools
    {
        static ToolResult CheckHealth(Dictionary<string, object> a)
        {
            if (a == null) a = new Dictionary<string, object>();
            IModelDoc2 doc = Sw.RequireDoc();
            int type = doc.GetType();
            string feature = A.S(a, "feature", "").Trim(); if (feature == "") feature = null;
            bool verbose = A.B(a, "verbose", false);
            if (type == 2) return CheckHealthAsm(doc, feature, verbose);
            if (type != 1)
                return ToolResult.Error("sw_check health works on parts and assemblies; the active document '" + doc.GetTitle() + "' is " + (type == 3 ? "a drawing" : "not a part or an assembly") +
                    ". Activate the part or assembly with sw_session activate. Nothing was done.");
            StringBuilder o = new StringBuilder();
            SwLib.HealthReport r;
            try { r = WithLib(doc, o, delegate { return SwLib.Rules.Check(doc, feature); }); }
            catch (SwLib.__ScriptFail e) { return ToolResult.Error("sw_check health: " + e.Message + (o.Length > 0 ? "\n" + o.ToString().TrimEnd() : "")); }
            if (feature == null) HealthSeen(doc, r.Verdict);   // a whole-part check: sw_inspect outline (D4) shows this verdict while the part is unchanged
            string text = r.Text(verbose);
            if (o.Length > 0) text = o.ToString().TrimEnd() + "\n" + text;
            return new ToolResult().Text(text);
        }

        // The assembly's findings from SwLib.AsmRead.Problems: "ERROR <rule> <subject>: <text> Fix: <fix>" or "NOTE <rule> <subject>: <text>"
        // (INFO the same), empty when clean. feature keeps a finding whose subject (the text before its first ": ") contains it. The counts
        // on the first line come from the API directly (GetComponentCount, the MateGroup's sub-features, P70), so they read even when the
        // library finds nothing to say.
        static ToolResult CheckHealthAsm(IModelDoc2 doc, string feature, bool verbose)
        {
            string title = doc.GetTitle();
            StringBuilder o = new StringBuilder(); List<string> found;
            try { found = WithLib(doc, o, delegate { return SwLib.AsmRead.Problems(doc); }); }
            catch (SwLib.__ScriptFail e) { return ToolResult.Error("sw_check health: " + e.Message + (o.Length > 0 ? "\n" + o.ToString().TrimEnd() : "")); }
            if (found == null) found = new List<string>();
            // top level only, as AsmRead.Problems checks them (review 2026-12-12, finding 10): a part inside a sub-assembly is not checked here
            int comps = 0; try { comps = ((IAssemblyDoc)doc).GetComponentCount(true); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
            int mates = AsmMateCount(doc);
            string[] levels = { "ERROR", "NOTE", "INFO" }; int[] count = new int[3]; List<string>[] by = { new List<string>(), new List<string>(), new List<string>() };
            List<string> other = new List<string>(); int matched = 0;
            foreach (string raw in found)
            {
                string line = (raw ?? "").Trim(); if (line == "") continue;
                if (feature != null)
                {
                    int colon = line.IndexOf(": ", StringComparison.Ordinal);
                    string subject = colon > 0 ? line.Substring(0, colon) : line;
                    if (subject.IndexOf(feature, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    matched++;
                }
                int k = -1; for (int i = 0; i < 3; i++) if (line.StartsWith(levels[i] + " ", StringComparison.Ordinal)) k = i;
                if (k < 0) other.Add(line); else { by[k].Add(line); count[k]++; }
            }
            List<string> lines = new List<string>();
            lines.Add("Health of '" + title + "': " + comps + (comps == 1 ? " component, " : " components, ") + mates + (mates == 1 ? " mate" : " mates") +
                (feature != null ? "; only findings whose subject contains '" + feature + "' (" + matched + " match)" : "") + ".");
            for (int i = 0; i < 3; i++) lines.AddRange(by[i]);
            lines.AddRange(other);   // a line with no level the library may add (kept, not counted)
            if (verbose)
            {
                lines.Add("Checked:");
                lines.Add("  the assembly rules of lib/AsmRead.cs (AsmRead.Problems) on " + comps + " top-level components and " + mates + " mates");
                lines.Add("Not checked here: the parts' own rules (R1 to R27), and the components and mates inside sub-assemblies. Open a part or sub-assembly (sw_session open) and run sw_check health there; interference and clearance are sw_check interference and clearance.");
            }
            lines.Add(count[0] > 0 ? "HEALTH: " + count[0] + " errors" : "HEALTH: clean (" + count[1] + " notes, " + count[2] + " info)");
            string text = string.Join("\n", lines.ToArray());
            if (o.Length > 0) text = o.ToString().TrimEnd() + "\n" + text;
            return new ToolResult().Text(text);
        }

        // The mates of an assembly: the sub-features of its MateGroup feature(s) (P70, p70_assembly.py Mates()).
        internal static int AsmMateCount(IModelDoc2 doc)
        {
            int n = 0, guard = 0;
            try
            {
                IFeature f = doc.FirstFeature() as IFeature;
                while (f != null && guard++ < 20000)
                {
                    if (f.GetTypeName2() == "MateGroup") { IFeature m = f.GetFirstSubFeature() as IFeature; int g2 = 0; while (m != null && g2++ < 20000) { n++; m = m.GetNextSubFeature() as IFeature; } }
                    f = f.GetNextFeature() as IFeature;
                }
            }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
            return n;
        }
    }
}
