// Editing a feature in place (docs/DESIGN.md C11, PROBES P19): the feature keeps its name, its place in the tree, its children and the
// names of its dimensions. Values go through the feature's named dimension: a plain number on a dimension linked to a parameter is
// refused (the equation would put it back; change the parameter instead), a parameter name or expression re-links it. End conditions
// and direction go through IFeature.GetDefinition / ModifyDefinition. C# 5.
using System;
using System.Collections.Generic;
using System.Linq;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    public static partial class Ft
    {
        static string EndName(int t)
        {
            switch (t)
            {
                case 0: return "blind"; case 1: return "through all"; case 2: return "through next"; case 3: return "up to vertex"; case 4: return "up to surface"; case 5: return "offset from surface";
                case 6: return "mid plane"; case 7: return "up to body"; case 9: return "through all, both directions"; case 10: return "up to selection";
                case 11: return "up to next"; default: return "end condition " + t;
            }
        }

        // Changes an existing feature in place.
        //   extrude, cut: end (Ft.Blind(d), Ft.MidPlane(d), Ft.ThroughAll(), Ft.ThroughAllBoth() for cuts), reverse
        //   revolve, revolve cut: angle, reverse
        //   fillet: radius; chamfer: distance, angle
        // Different edges for a fillet or chamfer: Ft.Delete it and make it again (edges are picked on the model without it).
        public static IFeature Edit(string name, FtEnd end = null, bool? reverse = null, object angle = null, object radius = null, object distance = null, object edges = null)
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.Edit"); NoOpenSketch(doc);
            IFeature f = Existing(doc, name); string type = f.GetTypeName2();
            if (edges != null) Ctx.Fail("Ft.Edit does not change edges: Ft.Delete(\"" + name + "\") and make it again with the new edges, picked on the model without it (it keeps no links that Delete does not report)");
            double before = Volume(doc); List<string> did = new List<string>();
            bool isExtrude = type == "Extrusion" || type == "Cut" || type == "ICE" || type == "BaseBody" || type == "Boss";
            bool isRevolve = type == "Revolution" || type == "RevCut";

            if (isExtrude)
            {
                if (angle != null || radius != null || distance != null) Ctx.Fail("'" + name + "' [" + type + "] is an extrude or cut: pass end or reverse");
                if (end != null || reverse != null) EditExtrude(doc, f, end, reverse, did);
            }
            else if (isRevolve)
            {
                if (end != null || radius != null || distance != null) Ctx.Fail("'" + name + "' [" + type + "] is a revolve: pass angle or reverse");
                if (angle != null) did.Add(SetOwn(doc, f, "angle", angle, 1));
                if (reverse != null)
                {
                    IRevolveFeatureData2 data = f.GetDefinition() as IRevolveFeatureData2; if (data == null) Ctx.Fail("could not read the definition of '" + name + "'");
                    if (data.ReverseDirection != reverse.Value) { data.ReverseDirection = reverse.Value; Modify(doc, f, data); did.Add("direction " + (reverse.Value ? "reversed" : "normal")); }
                }
            }
            else if (type == "Fillet")
            {
                if (end != null || reverse != null || angle != null || distance != null) Ctx.Fail("'" + name + "' is a fillet: pass radius");
                if (radius != null) did.Add(SetOwn(doc, f, "radius", radius, 0));
            }
            else if (type == "Chamfer")
            {
                if (end != null || reverse != null || radius != null) Ctx.Fail("'" + name + "' is a chamfer: pass distance or angle");
                if (distance != null) did.Add(SetOwn(doc, f, "distance", distance, 0));
                if (angle != null) did.Add(SetOwn(doc, f, "angle", angle, 1));
            }
            else if (type == Sm.TypeEdgeFlange || Sm.SketchBendTypes.Contains(type))
                Ctx.Fail("'" + name + "' is " + (type == Sm.TypeEdgeFlange ? "an edge flange" : "a sketched bend") + ": Ft.EditFlange(\"" + name + "\", length, angle, position) changes it (Ft.Edit changes extrudes, cuts, revolves, fillets and chamfers)");
            else if (type == Sm.TypeBaseFlange)
                Ctx.Fail("'" + name + "' is a base flange: its thickness and bend radius are the parameters sm_t and sm_r; change them (Par.Set or sw_parameters) and run Sm.Sync()");
            else Ctx.Fail("Ft.Edit does not edit a " + type + " ('" + name + "') yet: extrudes, cuts, revolves, fillets and chamfers");

            if (did.Count == 0) Ctx.Fail("nothing to change in '" + name + "': pass " + (isExtrude ? "end or reverse" : isRevolve ? "angle or reverse" : type == "Fillet" ? "radius" : "distance or angle"));
            double after = Volume(doc);
            Ctx.Print("Edited '" + name + "' [" + type + "]: " + string.Join("; ", did.ToArray()) + "; " + Delta(before, after) + ".");
            return f;
        }

        static void EditExtrude(IModelDoc2 doc, IFeature f, FtEnd end, bool? reverse, List<string> did)
        {
            string name = f.Name, depthFull = "depth@" + name;
            IExtrudeFeatureData2 data = f.GetDefinition() as IExtrudeFeatureData2; if (data == null) Ctx.Fail("could not read the definition of '" + name + "'");
            bool cut = !data.IsBossFeature();
            int was = data.GetEndCondition(true); bool wasBoth = data.BothDirections && data.GetEndCondition(false) == 1 && was == 1;
            string wasText = wasBoth ? EndName(9) : EndName(was);
            bool hadDepth = was == 0 || was == 6, needsDepth = end != null ? end.Depth != null : hadDepth;
            if (end != null && end.Both && !cut) Ctx.Fail("ThroughAllBoth is for cuts; for an extrude use MidPlane");
            if (end != null && end.T != 0 && end.T != 1 && end.T != 6) Ctx.Fail("Ft.Edit sets blind, mid plane and through all; " + EndName(end.T) + " needs a reference");

            // Everything is checked before anything changes.
            string expr = null; double depth = 0; int link = Par.Find(depthFull);
            if (end != null && end.Depth != null)
            {
                depth = Length(end.Depth, out expr); if (!(depth > 0)) Ctx.Fail("depth must be positive (" + Ctx.N(depth) + ")");
                if (link >= 0 && expr == null) Ctx.Fail(LinkedText(depthFull, link));
            }
            // A link on the depth goes before the depth can change or disappear (P8: a link to a dimension that is gone disables the table).
            if (end != null && link >= 0 && (end.Depth != null || !needsDepth)) Par.Unbind(depthFull);

            Action<IExtrudeFeatureData2> apply = delegate(IExtrudeFeatureData2 x)
            {
                if (end != null)
                {
                    if (end.Both) { x.BothDirections = true; x.SetEndCondition(true, 1); x.SetEndCondition(false, 1); }
                    else { if (x.BothDirections) x.BothDirections = false; x.SetEndCondition(true, end.T); if (end.Depth != null) x.SetDepth(true, Ctx.M(depth)); }
                }
                if (reverse != null && x.ReverseDirection != reverse.Value) x.ReverseDirection = reverse.Value;
            };
            apply(data);
            if (!f.ModifyDefinition(data, doc, null))
            {
                // Some changes (one direction <-> both) are taken only inside selection access, as the API examples do it (P19).
                IExtrudeFeatureData2 again = f.GetDefinition() as IExtrudeFeatureData2;
                if (again == null || !again.AccessSelections(doc, null)) Ctx.Fail("SOLIDWORKS refused the change to '" + name + "' (ModifyDefinition returned false, and selection access was refused)");
                apply(again);
                if (!f.ModifyDefinition(again, doc, null))
                {
                    try { again.ReleaseSelectionAccess(); } catch { }
                    Ctx.Fail("SOLIDWORKS refused the change to '" + name + "' (" + wasText + " -> " + (end == null ? wasText : end.Both ? EndName(9) : EndName(end.T)) + (reverse != null ? ", reverse " + reverse.Value : "") +
                        "; ModifyDefinition returned false, also with selection access). It refuses a change whose result would fail, such as a " + (cut ? "cut that removes nothing: reverse: true cuts the other way" : "boss that adds nothing"));
                }
            }
            Rebuilt(doc, f);

            if (end != null)
            {
                string nowText = end.Both ? EndName(9) : EndName(end.T), dimText = "";
                if (end.Depth != null)
                {
                    IDimension d = doc.Parameter(depthFull) as IDimension;
                    if (d == null)
                    {
                        // a new depth dimension (the feature had none): the feature's own length dimension of that value
                        NameDim(f, Dims(f), 0, depth, "depth", null);
                        d = doc.Parameter(depthFull) as IDimension; if (d == null) Ctx.Fail("the depth dimension of '" + name + "' was not found after the change");
                    }
                    double have = ((double[])d.GetSystemValue3(1, null))[0] * 1000;
                    if (Math.Abs(have - depth) > 1e-6) Ctx.Fail("'" + name + "' depth is " + Ctx.N(have) + " mm after the change, not " + Ctx.N(depth));
                    if (expr != null) Par.Bind(depthFull, expr);
                    dimText = " " + Ctx.N(depth) + " mm, " + depthFull + (expr != null ? " = " + Par.Rhs(expr) : "");
                }
                did.Add(wasText + " -> " + nowText + dimText);
            }
            if (reverse != null) did.Add("direction " + (reverse.Value ? "reversed" : "as drawn"));
        }

        static string LinkedText(string full, int link)
        {
            return full + " is linked: " + Ctx.Model().GetEquationMgr().get_Equation(link).Trim() + ". Change the parameter (Par.Set, or sw_parameters set), or pass a parameter name or expression to link it to something else";
        }

        // Sets one of the feature's named dimensions (kind 0 length mm, 1 angle deg) and links it when v is a parameter name or expression.
        static string SetOwn(IModelDoc2 doc, IFeature f, string dimName, object v, int kind)
        {
            string full = dimName + "@" + f.Name;
            IDimension d = doc.Parameter(full) as IDimension;
            if (d == null) Ctx.Fail("'" + f.Name + "' has no dimension named " + dimName + "; its dimensions are: " + string.Join(", ", Dims(f).Select(x => x.D.Name + " = " + Ctx.N(x.V) + " (" + KindName(x.Kind) + ")").ToArray()));
            string expr; double val = Val(v, full, out expr);
            if (kind == 0 && !(val > 0)) Ctx.Fail(full + " must be positive (" + Ctx.N(val) + ")");
            if (kind == 1 && !(val > 0 && val <= 360)) Ctx.Fail(full + " must be above 0 and at most 360 degrees (" + Ctx.N(val) + ")");
            int link = Par.Find(full);
            if (link >= 0 && expr == null) Ctx.Fail(LinkedText(full, link));
            double sysOld = ((double[])d.GetSystemValue3(1, null))[0], old = kind == 1 ? sysOld * 180 / Math.PI : sysOld * 1000;
            if (link >= 0) Par.Unbind(full);
            int r = d.SetSystemValue3(kind == 1 ? val * Math.PI / 180 : Ctx.M(val), 1, null);
            if (r != 0) Ctx.Fail("SOLIDWORKS refused " + full + " = " + Ctx.N(val) + (kind == 1 ? " deg" : " mm") + " (SetSystemValue3 returned " + r + ")");
            Rebuilt(doc, f);
            if (expr != null) Par.Bind(full, expr);
            return full + " " + Ctx.N(old) + " -> " + Ctx.N(val) + (kind == 1 ? " deg" : " mm") + (expr != null ? " = " + Par.Rhs(expr) : "");
        }

        static void Modify(IModelDoc2 doc, IFeature f, object data)
        {
            if (!f.ModifyDefinition(data, doc, null)) Ctx.Fail("SOLIDWORKS refused the change to '" + f.Name + "' (ModifyDefinition returned false)");
            Rebuilt(doc, f);
        }

        // ---------------------------------------------------------------- C11 Phase 3: rollback, order, folders (PROBES P35)
        // IFeatureManager.EditRollback, IModelDocExtension.ReorderFeature, IFeatureManager.InsertFeatureTreeFolder2 and IFeature.IsRolledBack
        // are called through IDispatch: they are not in the API reference this server was built from (folder placement is read from the
        // tree, FolderOf: IFeature.GetOwnerFeature gives no folder for a filed feature, P35). Enum
        // values are read from the interop by name; the PROBES numbers are the fallbacks. sw_exec treats these calls as edits (4.9(b):
        // a saved document, restored from the file on failure) and moves the rollback bar back to the end after any script that leaves
        // it up.

        // Moves the rollback bar to just above the feature: it and everything after it are rolled back, and new features go in there.
        public static void RollTo(string before)
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.RollTo"); NoOpenSketch(doc);
            if (doc.GetType() != 1) Ctx.Fail("Ft.RollTo works in parts only");
            IFeature f = Existing(doc, before);
            int at = TreePos(doc, f.Name);
            if (at < 0) Ctx.Fail("'" + f.Name + "' is not a feature at the top of the tree (an absorbed sketch rolls back with its feature): roll to the feature that uses it");
            int where = FtEnum("swMoveRollbackBarTo_e", "swMoveRollbackBarToBeforeFeature", 3);
            string err; object r = FtCall(doc.FeatureManager, "EditRollback", out err, where, f.Name);
            if (err != null) Ctx.Fail("could not move the rollback bar above '" + f.Name + "': IFeatureManager.EditRollback " + err);
            if (!(r is bool) || !(bool)r) Ctx.Fail("SOLIDWORKS refused to move the rollback bar above '" + f.Name + "' (EditRollback returned " + (r == null ? "nothing" : r.ToString()) + ")");
            object rb = FtLate(f, "IsRolledBack", false);
            if (rb is bool && !(bool)rb) Ctx.Fail("the rollback bar did not move above '" + f.Name + "': it still reads as in play");
            List<string> back = RolledBack(doc);
            Ctx.Print("Rolled back to above '" + f.Name + "': " + back.Count + " feature" + (back.Count == 1 ? "" : "s") + " rolled back (" + string.Join(", ", back.Take(6).Select(x => "'" + x + "'").ToArray()) + (back.Count > 6 ? ", ..." : "") +
                "); new features go in above '" + f.Name + "'. Ft.RollToEnd() puts them all back in play (sw_exec also does it after the script).");
        }

        // Rolls back to above 'before', runs work there, and rolls to the end afterwards, also when work fails.
        public static void RollTo(string before, Action work)
        {
            if (work == null) Ctx.Fail("Ft.RollTo(before, work): work is null");
            RollTo(before); bool done = false;
            try { work(); done = true; }
            finally { if (done) RollToEnd(); else { try { RollToEnd(); } catch { } } }
        }

        // Moves the rollback bar to the end of the tree: every feature is in play again.
        public static void RollToEnd()
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.RollToEnd"); NoOpenSketch(doc);
            List<string> was = RolledBack(doc);
            int where = FtEnum("swMoveRollbackBarTo_e", "swMoveRollbackBarToEnd", 1);
            string err; FtCall(doc.FeatureManager, "EditRollback", out err, where, "");
            if (err != null) Ctx.Fail("could not move the rollback bar to the end: IFeatureManager.EditRollback " + err);
            List<string> still = RolledBack(doc);
            if (still.Count > 0) Ctx.Fail("the rollback bar did not reach the end: " + string.Join(", ", still.Take(6).Select(x => "'" + x + "'").ToArray()) + (still.Count > 6 ? ", ..." : "") + " still rolled back");
            if (was.Count == 0) { Ctx.Print("The rollback bar was at the end already."); return; }
            try { doc.EditRebuild3(); } catch { }
            Ctx.Print("Rolled to the end: " + was.Count + " feature" + (was.Count == 1 ? "" : "s") + " back in play (" + string.Join(", ", was.Take(6).Select(x => "'" + x + "'").ToArray()) + (was.Count > 6 ? ", ..." : "") + "); volume " + Ctx.N(Volume(doc)) + " mm3.");
        }

        // Moves a feature to just after another one (Ft.RollTo is the other way to put a new feature early). A feature never moves above
        // a feature it is built on, nor below one built on it: both are refused and named.
        public static void MoveAfter(string name, string after)
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.MoveAfter"); NoOpenSketch(doc);
            IFeature f = Existing(doc, name), a = Existing(doc, after);
            if (string.Equals(f.Name, a.Name, StringComparison.OrdinalIgnoreCase)) Ctx.Fail("Ft.MoveAfter: '" + name + "' cannot move after itself");
            int pf = TreePos(doc, f.Name), pa = TreePos(doc, a.Name);
            if (pf < 0) Ctx.Fail("'" + f.Name + "' is not a feature at the top of the tree (an absorbed sketch moves with its feature)");
            if (pa < 0) Ctx.Fail("'" + a.Name + "' is not a feature at the top of the tree");
            if (pa == pf - 1) { Ctx.Print("'" + f.Name + "' is already right after '" + a.Name + "'."); return; }
            if (pa < pf)
            {
                List<string> late = Related(f, false).Where(p => TreePos(doc, p.Name) > pa).Select(p => "'" + p.Name + "'").ToList();
                if (late.Count > 0) Ctx.Fail("'" + f.Name + "' is built on " + string.Join(", ", late.ToArray()) + ", which come" + (late.Count == 1 ? "s" : "") + " after '" + a.Name + "': it cannot move above what it is built on");
            }
            else
            {
                List<string> early = Related(f, true).Where(c => TreePos(doc, c.Name) >= 0 && TreePos(doc, c.Name) <= pa).Select(c => "'" + c.Name + "'").ToList();
                if (early.Count > 0) Ctx.Fail(string.Join(", ", early.ToArray()) + (early.Count == 1 ? " is" : " are") + " built on '" + f.Name + "' and come" + (early.Count == 1 ? "s" : "") + " before the place after '" + a.Name + "': it cannot move below what is built on it");
            }
            double vBefore = Volume(doc);
            int loc = FtEnum("swMoveLocation_e", "swMoveAfter", 3);
            string err; object r = FtCall(doc.Extension, "ReorderFeature", out err, f.Name, a.Name, loc);
            if (err != null) Ctx.Fail("could not move '" + f.Name + "': IModelDocExtension.ReorderFeature " + err);
            if (!(r is bool) || !(bool)r) Ctx.Fail("SOLIDWORKS refused to move '" + f.Name + "' after '" + a.Name + "' (ReorderFeature returned " + (r == null ? "nothing" : r.ToString()) + ")");
            Rebuilt(doc, f);
            int nf = TreePos(doc, f.Name), na = TreePos(doc, a.Name);
            if (!(nf > na)) Ctx.Fail("ReorderFeature reported success but '" + f.Name + "' is still above '" + a.Name + "'");
            double vAfter = Volume(doc);
            Ctx.Print("Moved '" + f.Name + "' to after '" + a.Name + "' (tree position " + (pf + 1) + " -> " + (nf + 1) + "); " + Delta(vBefore, vAfter) + ".");
        }

        // Files features in a FeatureManager folder, made on first use (named, at the place of the first feature in tree order). A new
        // folder is made around every named feature that follows the first one in the tree with nothing between them but a later one's
        // own absorbed sketches, in one InsertFeatureTreeFolder2 call on that selection. The rest are moved in with ReorderFeature, which
        // SOLIDWORKS refused for a feature built on one the folder already held (P22: 'Holes' into a folder holding 'Hole'). Placement is
        // read from the tree (FolderOf): IFeature.GetOwnerFeature gives no folder for a filed feature (P35).
        public static void Folder(string folder, params string[] features)
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.Folder"); NoOpenSketch(doc);
            if (string.IsNullOrEmpty(folder) || folder.Trim() != folder || folder.IndexOfAny(new char[] { '@', '/', '\\', ':', '"' }) >= 0) Ctx.Fail("Ft.Folder: '" + folder + "' is not a folder name (no leading or trailing spaces, no @ / \\ : \")");
            if (features == null || features.Length == 0) Ctx.Fail("Ft.Folder(\"" + folder + "\"): name the features to file");
            List<IFeature> fs = new List<IFeature>();
            foreach (string fn in features) { IFeature e = Existing(doc, fn); if (!fs.Any(o => string.Equals(o.Name, e.Name, StringComparison.OrdinalIgnoreCase))) fs.Add(e); }
            fs = fs.OrderBy(o => TreePos(doc, o.Name)).ToList();
            IFeature box = Sk.Feature(doc, folder);
            if (box != null && box.GetTypeName2() != "FtrFolder") Ctx.Fail("'" + folder + "' is a " + box.GetTypeName2() + ", not a folder: pick another folder name");
            bool made = false; List<string> moved = new List<string>(), already = new List<string>(); List<IFeature> run = new List<IFeature>();
            if (box == null)
            {
                run = FolderRun(doc, fs);
                doc.ClearSelection2(true);
                for (int i = 0; i < run.Count; i++) if (!run[i].Select2(i > 0, 0)) Ctx.Fail("could not select '" + run[i].Name + "' to make folder '" + folder + "'");
                int type = FtEnum("swFeatureTreeFolderType_e", "swFeatureTreeFolder_Containing", 2);
                string ferr; object r = FtCall(doc.FeatureManager, "InsertFeatureTreeFolder2", out ferr, type);
                doc.ClearSelection2(true);
                box = r as IFeature;
                if (box == null) Ctx.Fail("SOLIDWORKS made no folder for " + string.Join(", ", run.Select(x => "'" + x.Name + "'").ToArray()) + (ferr == null ? " (InsertFeatureTreeFolder2 returned nothing)" : ": IFeatureManager.InsertFeatureTreeFolder2 " + ferr));
                box.Name = folder; if (box.Name != folder) Ctx.Fail("SOLIDWORKS made the folder but did not name it '" + folder + "' (it is '" + box.Name + "')");
                made = true;
            }
            int toFolder = FtEnum("swMoveLocation_e", "swMoveToFolder", 5);
            foreach (IFeature x in fs)
            {
                if (string.Equals(FolderOf(doc, x.Name), box.Name, StringComparison.OrdinalIgnoreCase)) { if (made) moved.Add(x.Name); else already.Add(x.Name); continue; }
                string merr; object r = FtCall(doc.Extension, "ReorderFeature", out merr, x.Name, box.Name, toFolder);
                if (merr != null) Ctx.Fail("could not move '" + x.Name + "' into folder '" + box.Name + "': IModelDocExtension.ReorderFeature " + merr);
                if (!(r is bool) || !(bool)r)
                {
                    string got = r == null ? "nothing" : r.ToString();
                    if (run.Contains(x)) Ctx.Fail("SOLIDWORKS made folder '" + box.Name + "' without '" + x.Name + "', which was selected with the features before it, and refused to move it in afterwards (ReorderFeature returned " + got + ")");
                    Ctx.Fail("SOLIDWORKS refused to move '" + x.Name + "' into folder '" + box.Name + "' (ReorderFeature returned " + got + "). It refused a feature built on one the folder already holds (P22); features that follow each other in the tree go into a new folder together when one Ft.Folder call names them all.");
                }
                moved.Add(x.Name);
            }
            List<string> unread = moved.Where(m => !string.Equals(FolderOf(doc, m), box.Name, StringComparison.OrdinalIgnoreCase)).ToList();
            Ctx.Print((made ? "Made folder '" + box.Name + "' and filed " : "Filed ") + (moved.Count == 0 ? "nothing new" : string.Join(", ", moved.Select(m => "'" + m + "'").ToArray())) + (made ? "" : " in folder '" + box.Name + "'") +
                (already.Count > 0 ? "; already there: " + string.Join(", ", already.Select(m => "'" + m + "'").ToArray()) : "") +
                (unread.Count > 0 ? " (not found between the folder and its end marker afterwards: " + string.Join(", ", unread.Select(m => "'" + m + "'").ToArray()) + ")" : "") + ".");
        }

        // The named features (fs, in tree order) from the first one on that follow each other in the tree with nothing between them but
        // a later one's own absorbed sketches: the selection a new folder is made around. Folders and end markers between them end it.
        static List<IFeature> FolderRun(IModelDoc2 doc, List<IFeature> fs)
        {
            List<IFeature> run = new List<IFeature>(), between = new List<IFeature>(); int guard = 0;
            for (IFeature f = doc.FirstFeature() as IFeature; f != null && guard++ < 20000; f = f.GetNextFeature() as IFeature)
            {
                string t = ""; try { t = f.GetTypeName2(); } catch { }
                if (t != "FtrFolder" && (t.EndsWith("Folder") || t == "DetailCabinet" || t.EndsWith("Light") || t == "OriginProfileFeature")) continue;
                IFeature hit = fs.FirstOrDefault(o => string.Equals(o.Name, f.Name, StringComparison.OrdinalIgnoreCase));
                if (hit == null) { if (run.Count > 0) between.Add(f); continue; }
                if (run.Count > 0 && between.Any(b => !SubOf(b, f))) break;
                run.Add(hit); between.Clear();
                if (run.Count == fs.Count) break;
            }
            if (run.Count == 0 && fs.Count > 0) run.Add(fs[0]);
            return run;
        }

        // Whether s is one of f's own sub-features (the sketch a feature absorbed).
        static bool SubOf(IFeature s, IFeature f)
        {
            try
            {
                int guard = 0;
                for (IFeature x = f.GetFirstSubFeature() as IFeature; x != null && guard++ < 1000; x = x.GetNextSubFeature() as IFeature)
                    if (string.Equals(x.Name, s.Name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch { }
            return false;
        }

        // The user folder a feature is filed in, read from the tree, or null. GetNextFeature lists a folder's features between its
        // FtrFolder entry and its end marker, an FtrFolder named '<first default name>___EndTag___' (P35: 'Folder1___EndTag___', then
        // 'Folder1___EndTag___0'); IFeature.GetOwnerFeature gives no folder for them (P35).
        internal static string FolderOf(IModelDoc2 doc, string name)
        {
            List<string> open = new List<string>(); int guard = 0;
            for (IFeature f = doc.FirstFeature() as IFeature; f != null && guard++ < 20000; f = f.GetNextFeature() as IFeature)
            {
                string t = "", n = ""; try { t = f.GetTypeName2(); n = f.Name ?? ""; } catch { }
                if (t == "FtrFolder")
                {
                    if (n.IndexOf("___EndTag___", StringComparison.OrdinalIgnoreCase) >= 0) { if (open.Count > 0) open.RemoveAt(open.Count - 1); }
                    else open.Add(n);
                    continue;
                }
                if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return open.Count > 0 ? open[open.Count - 1] : null;
            }
            return null;
        }

        // Top-level features in tree order, folders and the tree's own entries left out; -1 when the name is not one of them.
        static int TreePos(IModelDoc2 doc, string name)
        {
            int i = 0; IFeature f = doc.FirstFeature() as IFeature; int guard = 0;
            while (f != null && guard++ < 20000)
            {
                string t = ""; try { t = f.GetTypeName2(); } catch { }
                if (!t.EndsWith("Folder") && t != "DetailCabinet" && !t.EndsWith("Light") && t != "OriginProfileFeature")
                {
                    if (string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) return i;
                    i++;
                }
                f = f.GetNextFeature() as IFeature;
            }
            return -1;
        }

        // Names of the top-level features that read as rolled back (IFeature.IsRolledBack), in tree order.
        internal static List<string> RolledBack(IModelDoc2 doc)
        {
            List<string> r = new List<string>(); IFeature f = doc.FirstFeature() as IFeature; int guard = 0;
            while (f != null && guard++ < 20000)
            {
                string t = ""; try { t = f.GetTypeName2(); } catch { }
                if (!t.EndsWith("Folder") && t != "DetailCabinet" && !t.EndsWith("Light")) { object rb = FtLate(f, "IsRolledBack", false); if (rb is bool && (bool)rb) r.Add(f.Name); }
                f = f.GetNextFeature() as IFeature;
            }
            return r;
        }

        // A member through IDispatch: its result, or null with err set to what went wrong.
        static object FtCall(object o, string member, out string err, params object[] args)
        {
            err = null;
            if (o == null) { err = "has no object to call"; return null; }
            try { return o.GetType().InvokeMember(member, System.Reflection.BindingFlags.InvokeMethod, null, o, args); }
            catch (System.Reflection.TargetInvocationException e) { err = "failed (" + (e.InnerException == null ? e.Message : e.InnerException.Message) + ")"; return null; }
            catch (Exception e) { err = "is not available here (" + e.GetType().Name + ": " + e.Message + ")"; return null; }
        }

        static object FtLate(object o, string member, bool property, params object[] args)
        {
            if (o == null) return null;
            try { return o.GetType().InvokeMember(member, property ? System.Reflection.BindingFlags.GetProperty : System.Reflection.BindingFlags.InvokeMethod, null, o, args == null || args.Length == 0 ? null : args); }
            catch { return null; }
        }

        // An interop enum value by name (swconst), else the fallback recorded in PROBES.
        internal static int FtEnum(string type, string name, int fallback)
        {
            try
            {
                Type t = typeof(SolidWorks.Interop.swconst.swDocumentTypes_e).Assembly.GetType("SolidWorks.Interop.swconst." + type);
                if (t != null && Enum.IsDefined(t, name)) return Convert.ToInt32(Enum.Parse(t, name));
            }
            catch { }
            return fallback;
        }
    
        // C10 (P16, 2026-12-12): an intent note on a feature, as a SOLIDWORKS comment (IFeature.AddComment). It shows in the
        // FeatureManager's Comments folder and on the feature, survives a save and reopen, and sw_inspect outline prints it on the
        // feature's line. A feature that already has a comment keeps it (it may be one the user wrote) unless replace is true; the same
        // text again changes nothing, so a build script can run again.
        public static IComment Note(string feature, string text, bool replace = false)
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.Note");
            if (string.IsNullOrWhiteSpace(text)) Ctx.Fail("Ft.Note needs the note's text (why the feature is the way it is)");
            IFeature f = Sk.Feature(doc, feature);
            if (f == null) Ctx.Fail("Ft.Note: no feature named '" + feature + "'");
            text = text.Trim();
            foreach (IComment had in Comments(doc))
            {
                IFeature owner = null; try { owner = had.FeatureOwner as IFeature; } catch { }
                if (owner == null || owner.Name != f.Name) continue;
                string old = had.Text;
                if (string.Equals((old ?? "").Trim(), text, StringComparison.Ordinal)) { Ctx.Print("Note on '" + f.Name + "' unchanged: \"" + text + "\"."); return had; }
                if (!replace) Ctx.Fail("'" + f.Name + "' already has a note: \"" + old + "\" (it may be the user's); pass replace: true to replace it");
                had.Text = text;
                Ctx.Print("Note on '" + f.Name + "' replaced: \"" + text + "\" (was \"" + old + "\").");
                return had;
            }
            IComment c = f.AddComment(text) as IComment;
            if (c == null) Ctx.Fail("IFeature.AddComment returned nothing for '" + f.Name + "'");
            Ctx.Print("Note on '" + f.Name + "': \"" + text + "\".");
            return c;
        }

        // Every feature's notes (comments), by feature name, several on one feature joined with " / ".
        public static Dictionary<string, string> Notes()
        {
            Dictionary<string, string> r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (IComment c in Comments(Ctx.Model()))
            {
                string owner = null, text = null;
                try { IFeature o = c.FeatureOwner as IFeature; owner = o == null ? null : o.Name; text = c.Text; } catch { }
                if (owner == null || string.IsNullOrEmpty(text)) continue;
                // One line in the outline: a comment typed in SOLIDWORKS may run to several lines.
                text = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim(); if (text.Length > 200) text = text.Substring(0, 197) + "...";
                string had; r[owner] = r.TryGetValue(owner, out had) ? had + " / " + text : text;
            }
            return r;
        }

        static List<IComment> Comments(IModelDoc2 doc)
        {
            List<IComment> r = new List<IComment>();
            IFeature q = doc.FirstFeature() as IFeature;
            while (q != null)
            {
                if (q.GetTypeName2() == "CommentsFolder")
                {
                    ICommentFolder cf = q.GetSpecificFeature2() as ICommentFolder; object[] cs = cf == null ? null : cf.GetComments() as object[];
                    if (cs != null) foreach (object o in cs) { IComment c = o as IComment; if (c != null) r.Add(c); }
                    break;
                }
                q = q.GetNextFeature() as IFeature;
            }
            return r;
        }
}
}
