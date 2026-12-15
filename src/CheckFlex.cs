// sw_check flex (docs/DESIGN.md E3): moves each parameter to the ends of a range, one case at a time and always from the start state,
// rebuilds, and records what broke (new rebuild errors, sketches no longer fully defined, a change in the number of solid bodies;
// face count and volume are reported). After every case every equation is put back as it was (RestoreEquations, src/Exec.cs), the part
// is rebuilt and checked against the start; at the end, in a finally block, the same again, and the volume is confirmed within the E2
// floor max(0.02, 2.5e-6 x V). A part that does not come back is reported loudly as an error, with the checkpoint taken before the first
// case (a saved part) as the way back; a part that had rebuild problems at the start gets a NOTE, since those are the parts that do not.
// Out of process: equation-table writes and rebuilds only, no selection and no sketch (docs/DESIGN.md 4.6). Parameters are read with the
// library's ParRead and written with Par.Expr and Par.ValueText, as sw_parameters set writes them (src/Params.cs). Parts this server
// created only. sw_check (src/Check.cs) dispatches here with the arguments parameters, ranges and max_cases. C# 5.
// A parameter written in inches ("12in", as Sm.SetIn writes it; P42) is flexed in inches: its range and its cases are in inches, each
// value is written back as a plain decimal with "in", and SOLIDWORKS must then read it as that many inches in mm.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using SolidWorks.Interop.sldworks;
using SwMcp.Shared;

namespace SwMcp
{
    public static partial class Tools
    {
        const int FlexDefaultMaxCases = 40;
        const double FlexDefaultBudgetS = 150;   // no new case starts after this; timeout_s, when given, sets 70 % of it instead

        // One flex case: one parameter set to one value from the start state.
        class FlexCase
        {
            public string Name, Kind, Unit, NotRun;   // NotRun: why the case was not run (max_cases, time, stopped)
            public double From, To;                   // in the parameter's own unit: mm, degrees, a count, or inches (Inch)
            public bool Inch;                         // written "<To>in"; SOLIDWORKS reads To x 25.4 mm
            public bool Ran;
            public List<string> Why = new List<string>();    // what makes the case fail
            public List<string> Info = new List<string>();   // reported, does not fail it
            public bool Clean { get { return Ran && Why.Count == 0; } }
            public string Text() { return Name + " " + SwLib.Ctx.N(From) + " -> " + SwLib.Ctx.N(To) + Unit; }
        }

        static ToolResult CheckFlex(Dictionary<string, object> a)
        {
            if (a == null) a = new Dictionary<string, object>();
            IModelDoc2 doc = Sw.RequireDoc();
            string title = doc.GetTitle();
            // Refused before anything else, whatever the other arguments say (user_file_ok is not honoured: flex is for scratch parts).
            if (!Session.IsCreated(doc))
            {
                string docPath = ""; try { docPath = doc.GetPathName(); } catch { }
                return ToolResult.Error("REFUSED: sw_check flex sets parameters and rebuilds, so it runs only on parts this server created; " + title + (docPath != "" ? " (" + docPath + ")" : " (never saved)") +
                    " was not created by this server, so it counts as the user's own file. Nothing was changed. Flex a copy: sw_session save_as with copy true into " + Session.WorkDir + ", then sw_session open the copy.");
            }
            int docType = doc.GetType();
            if (docType != 1) return ToolResult.Error("sw_check flex works on parts; " + title + " is " + (docType == 2 ? "an assembly" : docType == 3 ? "a drawing" : "not a part") + ". Activate the part with sw_session activate. Nothing was changed.");
            if (OpenSketch.Of(doc) != null) return ToolResult.Error("A sketch is open in " + title + ". sw_check flex rebuilds the part after every change and needs every sketch closed. Nothing was changed.");

            // ---- arguments
            int maxCases = A.I(a, "max_cases", FlexDefaultMaxCases);
            if (maxCases < 1) return ToolResult.Error("max_cases must be at least 1. Nothing was changed.");
            int timeoutS = A.I(a, "timeout_s", 0);
            double budgetS = timeoutS > 0 ? Math.Max(5.0, Math.Min(600, timeoutS) * 0.7) : FlexDefaultBudgetS;
            List<string> asked = new List<string>();
            foreach (string s in A.L(a, "parameters"))
            {
                string t = s.Trim().Trim('"').Trim();
                if (t != "" && !asked.Exists(x => string.Equals(x, t, StringComparison.OrdinalIgnoreCase))) asked.Add(t);
            }
            object rangesObj; a.TryGetValue("ranges", out rangesObj);
            Dictionary<string, object> rangeArgs = rangesObj as Dictionary<string, object>;
            if (rangesObj != null && rangeArgs == null)
                return ToolResult.Error("ranges must be an object that maps a parameter name to [low, high] in the unit the parameter is written in (mm, inches for a value written in inches, degrees or a count), for example {\"plate_w\": [100, 150]}. Nothing was changed.");

            List<SwLib.ParInfo> ps = WithLib(doc, new StringBuilder(), delegate { return SwLib.ParRead.List(); });
            Dictionary<string, SwLib.ParInfo> byName = new Dictionary<string, SwLib.ParInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (SwLib.ParInfo pi in ps) byName[pi.Name] = pi;
            List<string> unknown = new List<string>();
            foreach (string n in asked) if (!byName.ContainsKey(n)) unknown.Add(n);
            Dictionary<string, double[]> ranges = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);
            if (rangeArgs != null)
                foreach (KeyValuePair<string, object> kv in rangeArgs)
                {
                    string rn = kv.Key.Trim().Trim('"').Trim();
                    if (!byName.ContainsKey(rn)) { if (!unknown.Contains(rn)) unknown.Add(rn); continue; }
                    SwLib.ParInfo rp = byName[rn];
                    double[] lohi = FlexPair(kv.Value); double rpIn;
                    if (lohi == null) return ToolResult.Error("ranges: the value for " + rp.Name + " must be [low, high], two numbers in the parameter's own unit (" + (FlexInches(rp, out rpIn) ? "inches, as it is written in inches" : FlexUnitWord(rp.Kind)) + "). Nothing was changed.");
                    if (rp.Kind == "count")
                        foreach (double x in lohi)
                            if (x < 1 || Math.Abs(x - Math.Round(x)) > 1e-9) return ToolResult.Error("ranges: " + rp.Name + " is a count, so both ends must be whole numbers of at least 1, not " + SwLib.Ctx.N(x) + ". Nothing was changed.");
                    ranges[rp.Name] = lohi;
                }
            if (unknown.Count > 0)
                return ToolResult.Error("No parameter named " + string.Join(", ", unknown.Select(u => "'" + u + "'").ToArray()) + " in " + title + ". Its parameters: " +
                    (ps.Count == 0 ? "none" : string.Join(", ", ps.Select(q => q.Name).ToArray())) + ". Nothing was changed.");

            // ---- the cases, parameter by parameter in table order: low end, then high end
            bool everyPlain = asked.Count == 0;
            HashSet<string> wanted = new HashSet<string>(asked, StringComparer.OrdinalIgnoreCase);
            foreach (string rk in ranges.Keys) wanted.Add(rk);
            List<string> skipped = new List<string>(), sameAsNow = new List<string>(), flexed = new List<string>();
            List<FlexCase> plan = new List<FlexCase>();
            foreach (SwLib.ParInfo p in ps)
            {
                if (!everyPlain && !wanted.Contains(p.Name)) continue;
                double inches; bool inch = FlexInches(p, out inches);
                if (!p.IsPlain() && !inch)
                {
                    string ex = p.Expression.Trim();
                    skipped.Add(p.Name + (ex.IndexOf('"') >= 0 ? " (an expression of other parameters, " + ex + ", so it follows them)" : " (not a plain value in mm, in, deg or a number: " + ex + ")"));
                    continue;
                }
                double pv = inch ? inches : p.Value; string pu = inch ? " in" : p.Unit;
                if (everyPlain && !ranges.ContainsKey(p.Name) && p.Drives.Count == 0 && p.UsedBy.Count == 0) { skipped.Add(p.Name + " (drives nothing)"); continue; }
                double[] ends; string why = null;
                if (!ranges.TryGetValue(p.Name, out ends)) ends = inch ? (Math.Abs(inches) < 1e-9 ? new double[] { -0.01, 0.01 } : FlexScale(inches, 0.8, 1.25)) : FlexDefault(p, out why);
                if (ends == null) { skipped.Add(p.Name + " (" + why + ")"); continue; }
                int before = plan.Count;
                foreach (double e0 in ends)
                {
                    double x = Math.Round(e0, 6);
                    if (Math.Abs(x - pv) <= 1e-9 * Math.Max(1, Math.Abs(pv))) { sameAsNow.Add(p.Name + " " + SwLib.Ctx.N(x) + pu); continue; }
                    if (plan.Exists(fc => fc.Name == p.Name && fc.To == x)) continue;   // low == high
                    FlexCase c = new FlexCase(); c.Name = p.Name; c.Kind = p.Kind; c.Unit = pu; c.From = pv; c.To = x; c.Inch = inch; plan.Add(c);
                }
                if (plan.Count > before) flexed.Add(p.Name);
            }
            if (plan.Count == 0)
                return new ToolResult().Text("FLEX: nothing was flexed in " + title + ": " + (ps.Count == 0 ? "the part has no parameters (Par.Set in sw_exec, or sw_parameters add)" : "no parameter gave a case") + "." +
                    (skipped.Count > 0 ? "\nSkipped: " + string.Join("; ", skipped.ToArray()) + "." : "") +
                    (sameAsNow.Count > 0 ? "\nNo case at the value it has now: " + string.Join(", ", sameAsNow.ToArray()) + "." : "") + "\nNothing was changed.");
            for (int i = maxCases; i < plan.Count; i++) plan[i].NotRun = "max_cases " + maxCases;

            // ---- the start state: the part rebuilt
            Stopwatch clock = Stopwatch.StartNew();
            doc.EditRebuild3();
            Snap s0 = Measure.Take(doc);
            flexSt0 = FlexStructOf(doc);   // Phase 12 MR7: faces per feature, dangling relations, symmetry
            List<string> eq0 = s0.Equations;
            if (eq0 == null) return ToolResult.Error("Could not read the equation table of " + title + ", so a flex could not be put back. Nothing was changed.");
            double tol = Math.Max(0.02, 2.5e-6 * Math.Abs(s0.Volume));

            // A checkpoint first (K1), the way back when the equations alone do not bring the part back: a feature that has already lost
            // some of its references can lose the rest in a case and stay broken (seen 2026-12-14: a fillet with missing edges, 183 -> 173
            // faces after its angle went 135 -> 120 -> 135). None for a part never saved; dropped again when the part comes back.
            CheckpointTaken flexCp = Session.AutoCheckpoint(doc, a, "sw_check flex", "before flex", false, false, s0, null);
            if (flexCp != null && flexCp.Refusal != null) return ToolResult.Error(flexCp.Refusal);
            bool flexCpOk = flexCp != null && flexCp.File != null;

            // ---- run; put back in finally
            FlexCase current = null; string stop = null, fault = null, error = null, restoreError = null, endEquations = null, forced = null;
            Exception fatal = null; Snap end = null; List<string> endDiff = null;
            try
            {
                foreach (FlexCase c in plan)
                {
                    if (c.NotRun != null) continue;
                    if (stop != null) { c.NotRun = "stopped: " + stop; continue; }
                    if (clock.Elapsed.TotalSeconds > budgetS) { c.NotRun = "time budget of " + budgetS.ToString("0", CultureInfo.InvariantCulture) + " s used up"; continue; }
                    if (Sw.CurrentJobLate()) { c.NotRun = "the call outlived its time limit"; continue; }
                    current = c;
                    stop = FlexOne(doc, c, s0, eq0, tol);
                    current = null;
                }
            }
            catch (Exception e)
            {
                if (Sw.LooksDead(e)) { fatal = e; throw; }   // SOLIDWORKS is gone: no more calls, Sw.Run reports the crash
                if (Sw.ServerFault(e)) fault = Sw.Describe(e); else error = Sw.Describe(e);
                if (current != null) current.Why.Add(fault != null ? "SOLIDWORKS raised an internal error in this case" : "failed: " + error);
                foreach (FlexCase c in plan) if (!c.Ran && c.NotRun == null) c.NotRun = fault != null ? "SOLIDWORKS raised an internal error" : "stopped by an error";
            }
            finally
            {
                // Every equation back as it was, rebuild, and confirm the part came back. Skipped only when SOLIDWORKS died or faulted
                // (RPC_E_SERVERFAULT: no further rebuild or reading, as sw_exec does).
                if (fatal == null && fault == null)
                {
                    try
                    {
                        endEquations = RestoreEquations(doc, eq0);
                        doc.EditRebuild3();
                        end = Measure.Take(doc);
                        endDiff = FlexDiff(s0, end, tol);
                        if (endDiff.Count > 0)
                        {
                            forced = string.Join(", ", endDiff.ToArray());
                            doc.ForceRebuild3(false);
                            end = Measure.Take(doc);
                            endDiff = FlexDiff(s0, end, tol);
                        }
                    }
                    catch (Exception e)
                    {
                        if (Sw.LooksDead(e)) throw;
                        restoreError = Sw.Describe(e);
                    }
                }
            }

            // ---- the report
            List<FlexCase> ran = plan.Where(fc => fc.Ran).ToList();
            int clean = ran.Count(fc => fc.Clean), notRun = plan.Count(fc => !fc.Ran);
            StringBuilder r = new StringBuilder();
            if (fault != null)
            {
                string left = current == null ? "" : " The parameter " + current.Name + " may still be " + SwLib.Ctx.N(current.To) + current.Unit + "; at the start it read " + (FlexEquationOf(eq0, current.Name) ?? "(not found)") + ".";
                r.Append("FLEX STOPPED: SOLIDWORKS RAISED AN INTERNAL ERROR" + (current != null ? " during the case " + current.Text() : "") + ": " + fault + " Nothing more was done: no putting back, no rebuild, no measuring." + left +
                    " Check SOLIDWORKS with sw_status first; then put the parameter back with sw_parameters set, or close the part discarding changes (sw_session close with discard true) and reopen its saved file.\n");
            }
            bool notBack = fault == null && (restoreError != null || endDiff == null || endDiff.Count > 0);
            if (notBack)
                r.Append("FLEX: THE PART WAS NOT PUT BACK AS IT WAS: " + (restoreError != null ? "putting it back failed: " + restoreError : string.Join("; ", endDiff.ToArray()) + " (after a rebuild and a forced full rebuild)") +
                    ". " + (flexCpOk ? "Checkpoint " + flexCp.Number + " holds the part as it was before the flex: sw_session {\"action\": \"restore\", \"name\": \"" + flexCp.Number + "\"} puts it back. Do that before anything else"
                        : "Check it with sw_inspect before going on" + (s0.Dirty ? " (it had unsaved changes before the flex, and no checkpoint could be taken)" : "; it was saved before the flex, so closing it discarding changes (sw_session close with discard true) and reopening the file gives the start back")) + ".\n");
            else if (fault == null && flexCpOk) { Session.DropCheckpoint(flexCp); flexCpOk = false; }
            if (fault != null && flexCpOk) r.Append("Checkpoint " + flexCp.Number + " holds the part as it was before the flex (sw_session restore, once sw_status shows SOLIDWORKS is well).\n");
            if (s0.Problems.Count > 0)
                r.Append("NOTE: the part had rebuild problems before the flex (" + string.Join("; ", s0.Problems.Take(4).ToArray()) + (s0.Problems.Count > 4 ? "; ..." : "") +
                    "). A feature that has already lost references can lose more in a case and not come back with the value" + (notBack ? ": that is the likely cause here" : "") + ". Fix them first (sw_check health names each), then flex again.\n");
            r.Append("FLEX: " + clean + " of " + ran.Count + " cases rebuild cleanly" + (notRun > 0 ? "; " + notRun + " more not run (listed below)" : "") + ".\n");
            r.Append(title + ": flexed " + (flexed.Count == 0 ? "nothing" : string.Join(", ", flexed.ToArray())) + "; " + ran.Count + " case" + (ran.Count == 1 ? "" : "s") + " in " +
                clock.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s. Each case sets one parameter from the start state, rebuilds and measures, then puts every equation back, rebuilds and checks that the part came back.\n");
            r.Append("Start: volume " + Measure.N(s0.Volume) + " mm3, " + s0.SolidBodies + " solid bod" + (s0.SolidBodies == 1 ? "y" : "ies") + ", " + s0.Faces + " faces; rebuild problems " +
                (s0.Problems.Count == 0 ? "none" : string.Join("; ", s0.Problems.ToArray()) + " (already there: only new ones count)") + "; sketches " +
                (s0.LooseSketches.Count == 0 ? (s0.SketchCount > 0 ? "all fully defined" : "none") : "not fully defined at the start: " + string.Join("; ", s0.LooseSketches.ToArray())) + ".\n");
            if (ran.Count > 0)
            {
                r.Append("Cases:\n");
                foreach (FlexCase c in ran) r.Append("  " + (c.Clean ? "ok    " : "FAIL  ") + c.Text() + ": " + string.Join("; ", c.Why.Concat(c.Info).ToArray()) + "\n");
                r.Append("(ok: no new rebuild error, every sketch as defined as at the start, the same number of solid bodies, and the part exactly as it was after an ordinary rebuild once the value was put back; volume and faces are for reading.)\n");
            }
            if (skipped.Count > 0) r.Append("Skipped: " + string.Join("; ", skipped.ToArray()) + ".\n");
            if (sameAsNow.Count > 0) r.Append("No case at the value it has now: " + string.Join(", ", sameAsNow.ToArray()) + ".\n");
            List<string> reasons = new List<string>();
            foreach (FlexCase c in plan) if (!c.Ran && c.NotRun != null && !reasons.Contains(c.NotRun)) reasons.Add(c.NotRun);
            foreach (string why in reasons) r.Append("Not run (" + why + "): " + string.Join(", ", plan.Where(fc => !fc.Ran && fc.NotRun == why).Select(fc => fc.Text()).ToArray()) + ".\n");
            if (error != null) r.Append("Stopped by an error" + (current != null ? " in the case " + current.Text() : "") + ": " + error + "\n");
            if (fault == null && restoreError == null && end != null)
            {
                if (!notBack)
                {
                    r.Append("Put back: equations as at the start; volume " + Measure.N(end.Volume) + " mm3, the same as at the start (tolerance " + Measure.N(tol) + " mm3); " +
                        end.SolidBodies + " solid bod" + (end.SolidBodies == 1 ? "y" : "ies") + ", " + end.Faces + " faces; rebuild problems " + (end.Problems.Count == 0 ? "none" : string.Join("; ", end.Problems.ToArray())) + ".\n");
                    if (forced != null) r.Append("NOTE: an ordinary rebuild at the end left " + forced + "; the forced full rebuild (ForceRebuild3) put it right.\n");
                }
                if (endEquations != null) r.Append("Equations at the end: " + endEquations + "\n");
                if (end.Dirty && !s0.Dirty) r.Append("The part now has unsaved changes: the equation table was rewritten and put back.\n");
            }
            ToolResult res = new ToolResult().Text(r.ToString().TrimEnd());
            res.IsError = fault != null || notBack;
            return res;
        }

        // One case: set the parameter, rebuild, measure; put every equation back, rebuild, and check that the part came back to the start
        // (an ordinary rebuild first, then a forced one). Returns why no further case should run, or null.
        static string FlexOne(IModelDoc2 doc, FlexCase c, Snap s0, List<string> eq0, double tol)
        {
            c.Ran = true;
            // "96mm", "40.5deg", "3", as sw_parameters set writes them; "9.6in" for a parameter written in inches (P42: a plain decimal,
            // no space, no E notation)
            string rhs = c.Inch ? c.To.ToString("0.######", CultureInfo.InvariantCulture) + "in" : SwLib.Par.ValueText(c.To, c.Kind);
            double want = c.Inch ? c.To * 25.4 : c.To;   // what Par.Get reads back (document units: mm)
            string notSet = null;
            try { WithLib<object>(doc, new StringBuilder(), delegate { SwLib.Par.Expr(c.Name, rhs); return null; }); }
            catch (SwLib.__ScriptFail e) { notSet = e.Message; }
            if (notSet == null)
            {
                double now = double.NaN;
                try { now = WithLib(doc, new StringBuilder(), delegate { return SwLib.Par.Get(c.Name); }); }
                catch (SwLib.__ScriptFail e) { notSet = e.Message; }
                if (notSet == null && !(Math.Abs(now - want) <= 1e-6 * Math.Max(1, Math.Abs(want))))
                    notSet = "after writing " + rhs + " SOLIDWORKS reads " + SwLib.Ctx.N(now) + (c.Inch ? " mm, not " + SwLib.Ctx.N(want) + " mm" : c.Unit);
            }
            if (notSet != null) c.Why.Add("not applied: " + notSet);
            else
            {
                bool rebuilt = doc.EditRebuild3();
                Snap s = Measure.Take(doc);
                HashSet<string> bp = new HashSet<string>(s0.Problems); List<string> warnings = new List<string>(); int errors = 0;
                foreach (string pr in s.Problems)
                {
                    if (bp.Contains(pr)) continue;
                    if (pr.StartsWith("ERROR ", StringComparison.Ordinal)) { c.Why.Add("rebuild error " + pr.Substring(6)); errors++; } else warnings.Add("new rebuild " + pr);
                }
                if (!rebuilt && errors == 0) c.Why.Add("EditRebuild3 returned false");
                HashSet<string> bl = new HashSet<string>(s0.LooseSketches);
                foreach (string k in s.LooseSketches) if (!bl.Contains(k)) c.Why.Add("sketch " + k);
                if (s.SolidBodies != s0.SolidBodies) c.Why.Add("solid bodies " + s0.SolidBodies + " -> " + s.SolidBodies);
                double dv = s.Volume - s0.Volume;
                if (Math.Abs(dv) <= tol && s.Faces == s0.Faces && FlexBoxSame(s0.Box, s.Box)) c.Info.Add("volume and bounding box unchanged");
                else c.Info.Add("volume " + Measure.N(s.Volume) + " mm3 (" + (dv >= 0 ? "+" : "") + Measure.N(dv) + ")");
                c.Info.Add(s.Faces == s0.Faces ? "faces " + s.Faces : "faces " + s0.Faces + " -> " + s.Faces);
                c.Info.AddRange(warnings);
                FlexStruct st = FlexStructOf(doc);
                if (flexSt0 != null)
                {
                    foreach (string k in st.Empty) if (!flexSt0.Empty.Contains(k)) c.Why.Add("feature " + k + " no longer makes any face (it misses the part, or another feature swallowed it)");
                    if (st.Dangling > flexSt0.Dangling) c.Why.Add("dangling relations " + flexSt0.Dangling + " -> " + st.Dangling + " (" + string.Join(", ", st.DanglingIn.ToArray()) + ")");
                    foreach (string p in flexSt0.Sym) if (!st.Sym.Contains(p)) { if (flexSt0.HasMirror) c.Why.Add("no longer symmetric about the " + p); else c.Info.Add("no longer symmetric about the " + p); }
                }
            }

            string back = RestoreEquations(doc, eq0);
            if (notSet != null && back == null) return null;   // nothing was changed, so nothing to rebuild
            doc.EditRebuild3();
            Snap b = Measure.Take(doc);
            List<string> d = FlexDiff(s0, b, tol);
            if (d.Count == 0) return null;
            doc.ForceRebuild3(false);
            b = Measure.Take(doc);
            List<string> d2 = FlexDiff(s0, b, tol);
            if (d2.Count == 0)
            {
                c.Why.Add("once the value was put back an ordinary rebuild left " + string.Join(", ", d.ToArray()) + "; only a forced full rebuild (ForceRebuild3) brought the part back");
                return null;
            }
            c.Why.Add("DID NOT COME BACK when the value was put back: " + string.Join(", ", d2.ToArray()) + (back != null && back.StartsWith("EQUATIONS NOT", StringComparison.Ordinal) ? " (" + back + ")" : ""));
            return "the part did not come back after " + c.Text();
        }

        // Default ends (docs/DESIGN.md E3): length x 0.8 and x 1.25, a zero length +/- 0.2 mm; angle +/- 10 %; count +/- 1, at least 1.
        // A bare number that is whole and at least 1 is taken as a count, any other nonzero one is scaled like a length. Null with the
        // reason when there is no default.
        static double[] FlexDefault(SwLib.ParInfo p, out string why)
        {
            why = null; double v = p.Value;
            if (double.IsNaN(v) || double.IsInfinity(v)) { why = "its value could not be read"; return null; }
            bool zero = Math.Abs(v) < 1e-9, whole = Math.Abs(v - Math.Round(v)) < 1e-9;
            switch (p.Kind)
            {
                case "length": return zero ? new double[] { -0.2, 0.2 } : FlexScale(v, 0.8, 1.25);
                case "angle":
                    if (zero) { why = "a zero angle has no +/- 10 % range; pass one in ranges"; return null; }
                    return FlexScale(v, 0.9, 1.1);
                case "count":
                    if (!whole) { why = "a count that is not a whole number; pass a range"; return null; }
                    return v - 1 >= 1 ? new double[] { v - 1, v + 1 } : new double[] { v + 1 };
                default:
                    if (whole && v >= 1) return v - 1 >= 1 ? new double[] { v - 1, v + 1 } : new double[] { v + 1 };
                    if (zero) { why = "a bare number that is zero; pass a range"; return null; }
                    return FlexScale(v, 0.8, 1.25);
            }
        }

        static double[] FlexScale(double v, double lo, double hi) { double x = v * lo, y = v * hi; return new double[] { Math.Min(x, y), Math.Max(x, y) }; }

        // A parameter written as a plain number of inches ("12in", "0.25in", "-1.5in"; P42), and that number. "1/4in" (which SOLIDWORKS
        // reads wrong), "0.25*1in" and other expressions are not plain and are skipped like any expression.
        static readonly System.Text.RegularExpressions.Regex FlexInchText = new System.Text.RegularExpressions.Regex(@"^-?([0-9]+(\.[0-9]*)?|\.[0-9]+)\s*in$",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        static bool FlexInches(SwLib.ParInfo p, out double inches)
        {
            inches = double.NaN; if (p == null || p.Expression == null) return false;
            string ex = p.Expression.Trim();
            if (!FlexInchText.IsMatch(ex)) return false;
            string num = ex.Substring(0, ex.Length - 2).Trim();
            return double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out inches) && !double.IsNaN(inches) && !double.IsInfinity(inches);
        }

        static string FlexUnitWord(string kind) { return kind == "length" ? "mm" : kind == "angle" ? "degrees" : kind == "count" ? "a whole number" : "a plain number"; }

        // [low, high] from a JSON array of two numbers (or numeric strings), sorted; null when it is anything else.
        static double[] FlexPair(object v)
        {
            if (v == null || v is string || v is IDictionary) return null;
            IEnumerable e = v as IEnumerable; if (e == null) return null;
            List<double> r = new List<double>();
            foreach (object o in e) { double d; if (!FlexNumber(o, out d)) return null; r.Add(d); }
            if (r.Count != 2) return null;
            return new double[] { Math.Min(r[0], r[1]), Math.Max(r[0], r[1]) };
        }

        static bool FlexNumber(object o, out double d)
        {
            d = double.NaN;
            if (o == null || o is bool) return false;
            if (o is string) return double.TryParse(((string)o).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d) && !double.IsNaN(d) && !double.IsInfinity(d);
            try { d = Convert.ToDouble(o, CultureInfo.InvariantCulture); } catch { return false; }
            return !double.IsNaN(d) && !double.IsInfinity(d);
        }

        static bool FlexBoxSame(double[] x, double[] y)
        {
            if (x == null || y == null) return x == null && y == null;
            for (int i = 0; i < 6; i++) if (Math.Abs(x[i] - y[i]) > 1e-3) return false;
            return true;
        }

        // How a state differs from the start: volume beyond the tolerance, solid bodies, faces, box (1 um), equations (spacing ignored,
        // Measure.EqKey), new rebuild problems and sketches newly not fully defined. Empty when it is the start again.
        // Phase 12 MR7: what flex also checks in each case (research report, "flex and suppress tests").
        class FlexStruct { public HashSet<string> Empty = new HashSet<string>(StringComparer.OrdinalIgnoreCase); public int Dangling; public List<string> DanglingIn = new List<string>(); public List<string> Sym = new List<string>(); public bool HasMirror; }
        static FlexStruct flexSt0;
        static FlexStruct FlexStructOf(IModelDoc2 doc)
        {
            FlexStruct r = new FlexStruct();
            try
            {
                IFeature f = doc.FirstFeature() as IFeature;
                while (f != null)
                {
                    string t = "", n = "?"; bool sup = false; try { t = f.GetTypeName2(); n = f.Name; sup = f.IsSuppressed(); } catch { }
                    if (!sup)
                    {
                        if (t.StartsWith("Mirror", StringComparison.Ordinal)) r.HasMirror = true;
                        if (SuppressSolidTypes.Contains(t)) { int fc = -1; try { fc = f.GetFaceCount(); } catch { } if (fc == 0) r.Empty.Add(n); }
                        if (t == "ProfileFeature" || t == "3DProfileFeature")
                        {
                            try { ISketch sk = f.GetSpecificFeature2() as ISketch; object[] dg = sk == null ? null : sk.RelationManager.GetRelations(1) as object[]; int k = dg == null ? 0 : dg.Length; if (k > 0) { r.Dangling += k; r.DanglingIn.Add(n + " " + k); } } catch { }
                        }
                    }
                    f = f.GetNextFeature() as IFeature;
                }
                IMassProperty mp = doc.Extension.CreateMassProperty() as IMassProperty;
                double[] c = mp == null ? null : mp.CenterOfMass as double[];
                double[] box = ((IPartDoc)doc).GetPartBox(true) as double[];
                string[] names = { "Right Plane (x = 0)", "Top Plane (y = 0)", "Front Plane (z = 0)" };
                if (c != null && box != null && box.Length >= 6)
                    for (int i = 0; i < 3; i++) if (Math.Abs(c[i]) < 1e-6 && Math.Abs(box[i] + box[i + 3]) < 1e-6) r.Sym.Add(names[i]);
            }
            catch { }
            return r;
        }

        static List<string> FlexDiff(Snap b, Snap s, double tol)
        {
            List<string> d = new List<string>();
            if (Math.Abs(s.Volume - b.Volume) > tol) d.Add("volume " + Measure.N(b.Volume) + " -> " + Measure.N(s.Volume) + " mm3 (tolerance " + Measure.N(tol) + ")");
            if (s.SolidBodies != b.SolidBodies) d.Add("solid bodies " + b.SolidBodies + " -> " + s.SolidBodies);
            if (s.Faces != b.Faces) d.Add("faces " + b.Faces + " -> " + s.Faces);
            if (!FlexBoxSame(b.Box, s.Box)) d.Add("bounding box " + Measure.BoxText(b.Box) + " -> " + Measure.BoxText(s.Box));
            string eq = Measure.EquationChange(b.Equations, s.Equations); if (eq != null) d.Add(eq);
            HashSet<string> bp = new HashSet<string>(b.Problems); foreach (string pr in s.Problems) if (!bp.Contains(pr)) d.Add("rebuild problem " + pr);
            HashSet<string> bl = new HashSet<string>(b.LooseSketches); foreach (string k in s.LooseSketches) if (!bl.Contains(k)) d.Add("sketch " + k);
            return d;
        }

        // The start text of a parameter's equation, for the fault message.
        static string FlexEquationOf(List<string> eqs, string name)
        {
            foreach (string q in eqs) { string l, rh; if (SwLib.Par.SplitEquation(q, out l, out rh) && string.Equals(l, name, StringComparison.OrdinalIgnoreCase)) return q.Trim(); }
            return null;
        }
    }
}
