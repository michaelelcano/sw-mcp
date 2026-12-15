// sw_check suppress (Phase 12 MR7, 2026-12-14): the robustness test from the research report "SolidWorks modeling best practices":
// each detail feature is suppressed in turn, from the start state, the part rebuilt, and what else went with it or failed recorded;
// then it is unsuppressed and the part checked against the start. A detail that takes other features with it (SOLIDWORKS suppresses
// dependents with their parent) or leaves rebuild errors is tied to by them: details tie to the core, so one can go without the
// others failing. Fillets and chamfers must have no children but other fillets and chamfers. Out of process: IFeature.SetSuppression2
// and rebuilds only, no selection. Parts this server created only; a checkpoint is taken first, as flex does. C# 5.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using SolidWorks.Interop.sldworks;
using SwMcp.Shared;

namespace SwMcp
{
    public static partial class Tools
    {
        static readonly HashSet<string> SuppressSolidTypes = new HashSet<string>(StringComparer.Ordinal)
        { "Extrusion", "Boss", "BossThin", "Cut", "CutThin", "ICE", "Revolution", "RevCut", "RevolutionThin", "HoleWzd", "Sweep", "SweepCut",
          "Blend", "BlendCut", "Rib", "Dome", "Thicken", "Shell", "BaseBody", "Wrap", "Emboss" };
        static bool SuppressFinish(string t) { return t == "Fillet" || t == "VarFillet" || t == "Chamfer" || t == "FullRoundFillet" || t == "FaceFillet"; }
        static bool SuppressCopy(string t) { return t.EndsWith("Pattern", StringComparison.Ordinal) || t.StartsWith("Mirror", StringComparison.Ordinal); }

        static ToolResult CheckSuppress(Dictionary<string, object> a)
        {
            IModelDoc2 doc = Sw.RequireDoc();
            string title = doc.GetTitle();
            if (!Session.IsCreated(doc))
                return ToolResult.Error("REFUSED: sw_check suppress suppresses features and rebuilds, so it runs only on parts this server created; " + title + " counts as the user's own file. Nothing was changed. Check a copy: sw_session save_as with copy true into " + Session.WorkDir + ", then sw_session open the copy.");
            if (doc.GetType() != 1) return ToolResult.Error("sw_check suppress works on parts; " + title + " is not a part. Nothing was changed.");
            if (OpenSketch.Of(doc) != null) return ToolResult.Error("A sketch is open in " + title + ". sw_check suppress rebuilds the part and needs every sketch closed. Nothing was changed.");

            // top-level features in order, with the core (swmcp_core, else the first body feature and every shell)
            List<IFeature> feats = new List<IFeature>();
            { IFeature f = doc.FirstFeature() as IFeature; while (f != null) { feats.Add(f); f = f.GetNextFeature() as IFeature; } }
            HashSet<string> core = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string declared = null; try { declared = SwLib.Rules.Prop(doc, "swmcp_core"); } catch { }
            if (!string.IsNullOrEmpty(declared)) foreach (string n in declared.Split(';')) { if (n.Trim() != "") core.Add(n.Trim()); }
            else
            {
                IFeature first = feats.FirstOrDefault(f => SuppressSolidTypes.Contains(f.GetTypeName2()) && f.GetTypeName2() != "HoleWzd" && !f.IsSuppressed());
                if (first != null) core.Add(first.Name);
                foreach (IFeature f in feats) if (f.GetTypeName2() == "Shell") core.Add(f.Name);
            }
            List<IFeature> targets = feats.Where(f => { string t = f.GetTypeName2(); return !f.IsSuppressed() && !core.Contains(f.Name) && (SuppressSolidTypes.Contains(t) || SuppressFinish(t) || SuppressCopy(t)); }).ToList();
            if (targets.Count == 0) return new ToolResult().Text("SUPPRESS: nothing to check: " + title + " has no detail, fillet, chamfer or pattern feature beside its core (" + string.Join(", ", core.ToArray()) + ").");

            Snap s0 = Measure.Take(doc);
            CheckpointTaken cp = Session.AutoCheckpoint(doc, a, "sw_check suppress", "before suppress", false, false, s0, null);
            if (cp != null && cp.Refusal != null) return ToolResult.Error(cp.Refusal);
            bool cpOk = cp != null && cp.File != null;
            double tol = Math.Max(0.02, 2.5e-6 * Math.Abs(s0.Volume));

            StringBuilder o = new StringBuilder();
            o.Append("Core: " + (core.Count > 0 ? string.Join(", ", core.ToArray()) : "none found") + " (Ft.Core names it). Each feature below was suppressed alone from the start state, the part rebuilt, then put back.\n");
            int bad = 0, run = 0; string lost = null;
            Func<string> State = () => { Snap s = Measure.Take(doc); List<string> d = FlexDiff(s0, s, tol); return d.Count == 0 ? null : string.Join(", ", d.ToArray()); };
            foreach (IFeature f in targets)
            {
                string n = f.Name, t = f.GetTypeName2(); run++;
                List<string> why = new List<string>(), info = new List<string>();
                // fillets and chamfers: no children but other fillets and chamfers (nothing references them)
                if (SuppressFinish(t))
                {
                    object[] ch = null; try { ch = f.GetChildren() as object[]; } catch { }
                    if (ch != null) foreach (object x in ch) { IFeature c = x as IFeature; if (c == null) continue; string ct = c.GetTypeName2(); if (!SuppressFinish(ct)) why.Add("'" + c.Name + "' [" + ct + "] is built on it"); }
                }
                HashSet<string> before = new HashSet<string>(feats.Where(x => x.IsSuppressed()).Select(x => x.Name), StringComparer.OrdinalIgnoreCase);
                bool done = false; try { done = f.SetSuppression2(0, 1, null); } catch (Exception e) { why.Add("could not be suppressed (" + e.Message + ")"); }
                if (done)
                {
                    doc.EditRebuild3();
                    Snap s = Measure.Take(doc);
                    HashSet<string> bp = new HashSet<string>(s0.Problems);
                    // more solid bodies without it: some other feature was held to the part only through it (a rail hanging off a seat)
                    if (s.SolidBodies > s0.SolidBodies) why.Add("without it the part falls apart into " + s.SolidBodies + " solid bodies: another feature is attached to the part only through it; make the two one feature or attach the other to the core");
                    foreach (string pr in s.Problems) if (!bp.Contains(pr) && pr.StartsWith("ERROR ", StringComparison.Ordinal)) why.Add("rebuild error " + pr.Substring(6));
                    HashSet<string> own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    try { IFeature sub = f.GetFirstSubFeature() as IFeature; while (sub != null) { own.Add(sub.Name); sub = sub.GetNextSubFeature() as IFeature; } } catch { }
                    // a sketch that went with a feature that also went is that feature's own: one line, for the feature
                    foreach (IFeature x in feats)
                    {
                        if (x == f || before.Contains(x.Name) || !x.IsSuppressed()) continue;
                        try { IFeature sub = x.GetFirstSubFeature() as IFeature; while (sub != null) { own.Add(sub.Name); sub = sub.GetNextSubFeature() as IFeature; } } catch { }
                    }
                    foreach (IFeature x in feats)
                    {
                        if (x == f || before.Contains(x.Name) || own.Contains(x.Name) || !x.IsSuppressed()) continue;
                        if (why.Any(w => w.StartsWith("'" + x.Name + "' ", StringComparison.Ordinal))) continue;   // already named as built on it
                        string xt = x.GetTypeName2();
                        if (SuppressFinish(xt)) { info.Add("its fillet or chamfer '" + x.Name + "' went with it"); continue; }   // finishing on its edges: expected
                        if (SuppressCopy(xt)) { info.Add("its copy '" + x.Name + "' went with it"); continue; }                 // a pattern or mirror of it: expected
                        why.Add("'" + x.Name + "' [" + xt + "] went with it (it depends on " + n + ")");
                    }
                    info.Add("volume " + Measure.N(s0.Volume) + " -> " + Measure.N(s.Volume) + " mm3");
                    try { f.SetSuppression2(2, 1, null); } catch { }   // unsuppress with its dependents
                    doc.EditRebuild3();
                    string back = State();
                    if (back != null) { try { doc.ForceRebuild3(false); } catch { } back = State(); }
                    if (back != null) { why.Add("DID NOT COME BACK when unsuppressed: " + back); lost = n; }
                }
                if (why.Count > 0) bad++;
                o.Append((why.Count == 0 ? "ok   " : "FAIL ") + n + " [" + t + "]" + (why.Count > 0 ? ": " + string.Join("; ", why.ToArray()) : "") + (info.Count > 0 ? " (" + string.Join("; ", info.ToArray()) + ")" : "") + "\n");
                if (lost != null) break;
            }
            if (lost != null)
                o.Append("THE PART DID NOT COME BACK after '" + lost + "' was unsuppressed; the remaining features were not checked. " + (cpOk ? "Checkpoint " + cp.Number + " holds the part as it was: sw_session {\"action\": \"restore\", \"name\": \"" + cp.Number + "\"}." : "Check it with sw_inspect before going on.") + "\n");
            else if (cpOk) Session.DropCheckpoint(cp);
            o.Append(bad == 0 ? "SUPPRESS: all " + run + " clean: each detail can go without another failing." : "SUPPRESS: " + bad + " of " + run + " take other features with them or fail. Fix: tie each named dependent to the core or a plane instead (sw_check health R30, R31).");
            ToolResult r = new ToolResult().Text(o.ToString().TrimEnd()); r.IsError = bad > 0 || lost != null; return r;
        }
    }
}
