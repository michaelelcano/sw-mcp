// Features beyond extrude and cut (docs/DESIGN.md C2 revolve, C3 fillet and chamfer, C4 reference geometry, C5 patterns and mirror,
// C11 delete and suppress). Same contract as Ft.Extrude: the purpose name first, numbers or parameter names / expressions (then
// linked), the feature's own dimensions named (found by kind and value, so a mismatch fails with a listing instead of naming the
// wrong one), a material check, one printed line. Selection marks are from the API examples and checked by tests/t11. C# 5.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    public static partial class Ft
    {
        const int MarkRevolveAxis = 16, MarkFilletEdges = 1, MarkChamferEdges = 1, MarkPatternDir1 = 1, MarkPatternDir2 = 2,
            MarkPatternFeatures = 4, MarkMirrorFeatures = 1, MarkMirrorPlane = 2;

        class OwnDim { public IDimension D; public int Kind; public double V; public bool Taken; }

        static void NoOpenSketch(IModelDoc2 doc) { if (doc.SketchManager.ActiveSketch != null) Ctx.Fail("a sketch is still open: Close() it first"); }

        // A number, or a parameter name / expression (returned in expr for linking), in document units (mm, deg, count).
        static double Val(object v, string what, out string expr)
        {
            expr = null; if (v == null) Ctx.Fail("a value is needed for " + what);
            string s = v as string;
            if (s != null) { expr = s; return Par.Eval(Par.Rhs(s)); }
            try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { Ctx.Fail(what + " " + v + " is not a number, a parameter name or an expression"); return 0; }
        }

        static int Count(object v, string what, out string expr)
        {
            double d = Val(v, what, out expr); int n = (int)Math.Round(d);
            if (Math.Abs(d - n) > 1e-9 || n < 2) Ctx.Fail(what + " must be a whole number of at least 2 (" + Ctx.N(d) + ")");
            return n;
        }

        static SelectData Mark(IModelDoc2 doc, int mark) { SelectData sd = ((ISelectionMgr)doc.SelectionManager).CreateSelectData(); sd.Mark = mark; return sd; }

        // Selects a sketch segment, a model face / edge / vertex, a feature or a feature / plane name with the given mark (appending).
        static string Sel(IModelDoc2 doc, object o, int mark, string what)
        {
            SkSeg sg = o as SkSeg; if (sg != null) { if (!sg.Seg.Select4(true, Mark(doc, mark))) Ctx.Fail("could not select " + what + " (sketch " + sg.Id + ")"); return "sketch line " + sg.Id + " of '" + sg.Owner.Name + "'"; }
            SkRef rf = o as SkRef; if (rf != null) o = rf.E;
            string n = o as string;
            if (n != null) { IFeature nf = Sk.Feature(doc, n); if (nf == null) Ctx.Fail("there is no feature or plane named '" + n + "' for " + what); o = nf; }
            IFeature f = o as IFeature; if (f != null) { if (!f.Select2(true, mark)) Ctx.Fail("could not select '" + f.Name + "' as " + what); return "'" + f.Name + "'"; }
            IEntity en = o as IEntity; if (en != null) { if (!en.Select4(true, Mark(doc, mark))) Ctx.Fail("could not select the " + Pick.Describe(o) + " as " + what); return "the " + Pick.Describe(o); }
            Ctx.Fail(what + " must be a sketch line, a model face / edge, a feature or a plane name, not " + (o == null ? "null" : o.GetType().Name)); return null;
        }

        static IFeature Named(IFeature f, string name, string what, string hint)
        {
            if (f == null) Ctx.Fail(what + " '" + name + "' was not created" + (hint == null ? "" : ": " + hint));
            f.Name = name; if (f.Name != name) Ctx.Fail(Sk.NameRefused(Ctx.Model(), f, name, what));
            return f;
        }

        static void Rebuilt(IModelDoc2 doc, IFeature f)
        {
            doc.EditRebuild3(); bool warn = false; int code = f.GetErrorCode2(out warn);
            if (code != 0 && !warn) Ctx.Fail("'" + f.Name + "' has a rebuild error (" + Track.ErrorName(code) + ", code " + code + ")");
        }

        static List<OwnDim> Dims(IFeature f)
        {
            List<OwnDim> r = new List<OwnDim>(); object dd = f.GetFirstDisplayDimension();
            while (dd != null)
            {
                IDimension d = ((IDisplayDimension)dd).GetDimension2(0);
                string[] parts = d == null ? new string[0] : d.FullName.Split('@');
                if (parts.Length > 1 && string.Equals(parts[1], f.Name, StringComparison.OrdinalIgnoreCase))
                {
                    OwnDim o = new OwnDim(); o.D = d; o.Kind = d.GetType(); double v = ((double[])d.GetSystemValue3(1, null))[0];
                    o.V = o.Kind == 0 ? v * 1000 : o.Kind == 1 ? v * 180 / Math.PI : v; r.Add(o);
                }
                dd = f.GetNextDisplayDimension(dd);
            }
            return r;
        }

        static string KindName(int k) { return k == 0 ? "length" : k == 1 ? "angle" : k == 2 ? "count" : "kind " + k; }

        // Names the feature's dimension of this kind (0 length, 1 angle, 2 count) and value, and links it when expr is given.
        static string NameDim(IFeature f, List<OwnDim> dims, int kind, double value, string name, string expr)
        {
            OwnDim hit = dims.FirstOrDefault(x => !x.Taken && x.Kind == kind && Math.Abs(x.V - value) < 1e-6 * Math.Max(1, Math.Abs(value)));
            if (hit == null) Ctx.Fail("the " + KindName(kind) + " dimension " + Ctx.N(value) + " of '" + f.Name + "' was not found; its dimensions are: " +
                (dims.Count == 0 ? "none" : string.Join(", ", dims.Select(x => x.D.Name + " = " + Ctx.N(x.V) + " (" + KindName(x.Kind) + ")").ToArray())));
            hit.Taken = true; hit.D.Name = name; string full = name + "@" + f.Name;
            if (expr != null) Par.Bind(full, expr);
            return full + (expr != null ? " = " + Par.Rhs(expr) : "");
        }

        static string Delta(double before, double after) { return "volume " + Ctx.N(before) + " -> " + Ctx.N(after) + " mm3"; }

        static void Changed(double before, double after, string what)
        {
            if (Math.Abs(after - before) < 1e-9) Ctx.Fail(what + " changed no material (volume " + Ctx.N(before) + " mm3 before and after)");
        }

        // ---------------------------------------------------------------- C2 revolve

        // Revolves a closed profile about a sketch centerline (or a model edge / axis); angle defaults to 360 degrees.
        public static IFeature Revolve(string name, object sketch, object axis, object angle = null, bool cut = false, bool reverse = false, bool merge = true)
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.Revolve"); NoOpenSketch(doc);
            string what = cut ? "revolve cut" : "revolve"; Sk.CheckFeatureName(doc, name, what);
            IFeature sk = SketchOf(doc, sketch);
            string expr = null; double deg = angle == null ? 360 : Val(angle, "the revolve angle", out expr);
            if (!(deg > 0 && deg <= 360)) Ctx.Fail("the revolve angle must be above 0 and at most 360 degrees (" + Ctx.N(deg) + ")");
            double before = Volume(doc);
            doc.ClearSelection2(true); if (!sk.Select2(false, 0)) Ctx.Fail("could not select sketch '" + sk.Name + "'");
            string about = Sel(doc, axis, MarkRevolveAxis, "the revolve axis");
            IFeature f = doc.FeatureManager.FeatureRevolve2(true, true, false, cut, reverse, false, 0, 0, deg * Math.PI / 180, 0, false, false, 0, 0, 0, 0, 0, merge, true, true) as IFeature;
            doc.ClearSelection2(true);
            Named(f, name, what, "the profile must be closed and lie on one side of the axis");
            string dim = NameDim(f, Dims(f), 1, deg, "angle", expr);
            Rebuilt(doc, f); double after = Volume(doc);
            if (cut && !(after < before - 1e-9)) Ctx.Fail(what + " '" + name + "' removed no material");
            if (!cut && merge && !(after > before + 1e-9)) Ctx.Fail(what + " '" + name + "' added no material");
            Ctx.Print("Feature '" + name + "' [" + f.GetTypeName2() + "] from '" + sk.Name + "' about " + about + ": " + Ctx.N(deg) + " deg" + (reverse ? " (reversed)" : "") + ", " + dim + "; " + Delta(before, after) + ".");
            return f;
        }

        // ---------------------------------------------------------------- C3 fillet and chamfer

        static List<object> EdgeList(object edges, string what)
        {
            List<object> list = Pick.Flatten(edges);
            if (list.Count == 0) Ctx.Fail(what + " needs at least one edge (Pick.EdgesOf, Pick.Rim, Pick.EdgesBetween, Pick.OuterEdges)");
            foreach (object o in list) if (!(o is IEdge) && !(o is IFace2)) Ctx.Fail(what + " takes model edges or faces, not " + (o == null ? "null" : o.GetType().Name));
            return list;
        }

        public static IFeature Fillet(string name, object edges, object radius, bool propagate = true)
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.Fillet"); NoOpenSketch(doc); Sk.CheckFeatureName(doc, name, "fillet");
            List<object> list = EdgeList(edges, "a fillet");
            string expr; double r = Val(radius, "the fillet radius", out expr); if (!(r > 0)) Ctx.Fail("the fillet radius must be positive (" + Ctx.N(r) + ")");
            double before = Volume(doc);
            doc.ClearSelection2(true); foreach (object o in list) Sel(doc, o, MarkFilletEdges, "a fillet edge");
            IFeature f = doc.FeatureManager.FeatureFillet3((propagate ? 1 : 0) | 2, Ctx.M(r), 0, 0, 0, 0, 0, null, null, null, null, null, null, null) as IFeature;
            doc.ClearSelection2(true);
            Named(f, name, "fillet", "the radius may be too large for the edges' faces");
            string dim = NameDim(f, Dims(f), 0, r, "radius", expr);
            Rebuilt(doc, f); double after = Volume(doc); Changed(before, after, "fillet '" + name + "'");
            Ctx.Print("Feature '" + name + "' [" + f.GetTypeName2() + "]: radius " + Ctx.N(r) + " mm on " + list.Count + " " + (list.Count == 1 ? "edge" : "edges") + (propagate ? " (tangent propagation)" : "") + ", " + dim + "; " + Delta(before, after) + ".");
            return f;
        }

        // An angle-distance chamfer: distance along the first face, angle 45 by default.
        public static IFeature Chamfer(string name, object edges, object distance, object angle = null, bool propagate = true)
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.Chamfer"); NoOpenSketch(doc); Sk.CheckFeatureName(doc, name, "chamfer");
            List<object> list = EdgeList(edges, "a chamfer");
            string dexpr, aexpr = null; double d = Val(distance, "the chamfer distance", out dexpr); if (!(d > 0)) Ctx.Fail("the chamfer distance must be positive (" + Ctx.N(d) + ")");
            double a = angle == null ? 45 : Val(angle, "the chamfer angle", out aexpr); if (!(a > 0 && a < 90)) Ctx.Fail("the chamfer angle must be between 0 and 90 degrees (" + Ctx.N(a) + ")");
            double before = Volume(doc);
            doc.ClearSelection2(true); foreach (object o in list) Sel(doc, o, MarkChamferEdges, "a chamfer edge");
            IFeature f = doc.FeatureManager.InsertFeatureChamfer(propagate ? 4 : 0, 1, Ctx.M(d), a * Math.PI / 180, 0, 0, 0, 0) as IFeature;
            doc.ClearSelection2(true);
            Named(f, name, "chamfer", "the distance may be too large for the edges' faces");
            List<OwnDim> dims = Dims(f);
            string dd = NameDim(f, dims, 0, d, "distance", dexpr), ad = NameDim(f, dims, 1, a, "angle", aexpr);
            Rebuilt(doc, f); double after = Volume(doc); Changed(before, after, "chamfer '" + name + "'");
            Ctx.Print("Feature '" + name + "' [" + f.GetTypeName2() + "]: " + Ctx.N(d) + " mm x " + Ctx.N(a) + " deg on " + list.Count + " " + (list.Count == 1 ? "edge" : "edges") + ", " + dd + ", " + ad + "; " + Delta(before, after) + ".");
            return f;
        }

        // ---------------------------------------------------------------- C4 reference geometry

        static string PlaneText(IFeature f)
        {
            try
            {
                IRefPlane p = f.GetSpecificFeature2() as IRefPlane; double[] t = ((MathTransform)p.Transform).ArrayData as double[];
                return "plane through (" + Ctx.N(t[9] * 1000) + ", " + Ctx.N(t[10] * 1000) + ", " + Ctx.N(t[11] * 1000) + "), normal model " + SkXf.AxisName(new double[] { t[6], t[7], t[8] });
            }
            catch { return "plane"; }
        }

        static IFeature RefPlane(IModelDoc2 doc, string name, int c1, double v1, int c2, double v2)
        {
            IFeature f = doc.FeatureManager.InsertRefPlane(c1, v1, c2, v2, 0, 0) as IFeature; doc.ClearSelection2(true);
            return Named(f, name, "plane", "check the references");
        }

        // A plane parallel to a plane or planar face at a distance; flip puts it on the other side.
        public static IFeature OffsetPlane(string name, object basePlane, object offset, bool flip = false)
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.OffsetPlane"); NoOpenSketch(doc); Sk.CheckFeatureName(doc, name, "plane");
            string expr; double d = Val(offset, "the plane offset", out expr); if (!(d > 0)) Ctx.Fail("the plane offset must be positive; use flip: true for the other side (" + Ctx.N(d) + ")");
            doc.ClearSelection2(true); string from = Sel(doc, basePlane, 0, "the base plane");
            IFeature f = RefPlane(doc, name, 8 | (flip ? 256 : 0), Ctx.M(d), 0, 0);
            string dim = NameDim(f, Dims(f), 0, d, "offset", expr); Rebuilt(doc, f);
            Ctx.Print("Plane '" + name + "': " + Ctx.N(d) + " mm from " + from + (flip ? " (flipped)" : "") + ", " + dim + "; " + PlaneText(f) + ".");
            return f;
        }

        // A plane through an axis or edge at an angle to a plane.
        public static IFeature AnglePlane(string name, object basePlane, object axis, object angle, bool flip = false)
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.AnglePlane"); NoOpenSketch(doc); Sk.CheckFeatureName(doc, name, "plane");
            string expr; double a = Val(angle, "the plane angle", out expr); if (!(a > 0 && a < 180)) Ctx.Fail("the plane angle must be between 0 and 180 degrees (" + Ctx.N(a) + ")");
            doc.ClearSelection2(true); string from = Sel(doc, basePlane, 0, "the base plane"), through = Sel(doc, axis, 1, "the plane's axis");
            IFeature f = RefPlane(doc, name, 16 | (flip ? 256 : 0), a * Math.PI / 180, 4, 0);
            string dim = NameDim(f, Dims(f), 1, a, "angle", expr); Rebuilt(doc, f);
            Ctx.Print("Plane '" + name + "': " + Ctx.N(a) + " deg to " + from + " through " + through + ", " + dim + "; " + PlaneText(f) + ".");
            return f;
        }

        // The plane midway between two parallel planes or faces.
        public static IFeature MidPlane(string name, object a, object b)
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.MidPlane"); NoOpenSketch(doc); Sk.CheckFeatureName(doc, name, "plane");
            doc.ClearSelection2(true); string ta = Sel(doc, a, 0, "the first side"), tb = Sel(doc, b, 1, "the second side");
            IFeature f = RefPlane(doc, name, 128, 0, 128, 0); Rebuilt(doc, f);
            Ctx.Print("Plane '" + name + "': midway between " + ta + " and " + tb + "; " + PlaneText(f) + ".");
            return f;
        }

        // An axis where two planes meet (or through a cylindrical face, given alone).
        public static IFeature Axis(string name, object a, object b = null)
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.Axis"); NoOpenSketch(doc); Sk.CheckFeatureName(doc, name, "axis");
            doc.ClearSelection2(true); string ta = Sel(doc, a, 0, "the axis reference"), tb = b == null ? null : Sel(doc, b, 0, "the second axis reference");
            IFeature last = doc.FeatureByPositionReverse(0) as IFeature;
            if (!doc.InsertAxis2(true)) { doc.ClearSelection2(true); Ctx.Fail("axis '" + name + "' was not created from " + ta + (tb != null ? " and " + tb : "")); }
            doc.ClearSelection2(true);
            IFeature f = doc.FeatureByPositionReverse(0) as IFeature;
            if (f == null || Pick.Same(f, last) || f.GetTypeName2() != "RefAxis") Ctx.Fail("axis '" + name + "' was not created from " + ta + (tb != null ? " and " + tb : ""));
            Named(f, name, "axis", null); Rebuilt(doc, f);
            string where = ""; try { where = AxisWhere(((IRefAxis)f.GetSpecificFeature2()).GetRefAxisParams() as double[]); } catch { }
            Ctx.Print("Axis '" + name + "': " + (tb != null ? "where " + ta + " meets " + tb : "of " + ta) + where + ".");
            return f;
        }

        // "; from (x, y, z) along model +Y" for an axis given as its two end points (m). An axis has no direction of its own, so it is read
        // from the end that makes its largest component positive (t12, 2026-12-11: GetRefAxisParams ran the Front/Right axis down -Y).
        static string AxisWhere(double[] p)
        {
            double[] a = { p[0], p[1], p[2] }, v = { p[3] - p[0], p[4] - p[1], p[5] - p[2] };
            double len = Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]); if (len < 1e-12) return "";
            int big = 0; for (int i = 1; i < 3; i++) if (Math.Abs(v[i]) > Math.Abs(v[big])) big = i;
            if (v[big] < 0) { a = new double[] { p[3], p[4], p[5] }; for (int i = 0; i < 3; i++) v[i] = -v[i]; }
            for (int i = 0; i < 3; i++) { v[i] /= len; if (Math.Abs(v[i]) < 1e-9) v[i] = 0; if (Math.Abs(Math.Abs(v[i]) - 1) < 1e-9) v[i] = Math.Sign(v[i]); }
            return "; from (" + Ctx.N(a[0] * 1000) + ", " + Ctx.N(a[1] * 1000) + ", " + Ctx.N(a[2] * 1000) + ") along model " + SkXf.AxisName(v);
        }

        // ---------------------------------------------------------------- C5 patterns and mirror

        static List<IFeature> FeatureList(IModelDoc2 doc, object features, string what)
        {
            List<IFeature> r = new List<IFeature>();
            foreach (object o in Pick.Flatten(features))
            {
                IFeature f = o as IFeature; string n = o as string;
                if (f == null && n != null) { f = Sk.Feature(doc, n); if (f == null) Ctx.Fail("there is no feature named '" + n + "' to " + what); }
                if (f == null) Ctx.Fail(what + " takes features or feature names, not " + (o == null ? "null" : o.GetType().Name));
                r.Add(f);
            }
            if (r.Count == 0) Ctx.Fail(what + " needs at least one feature");
            return r;
        }

        static string Names(List<IFeature> fs) { return string.Join(", ", fs.Select(x => "'" + x.Name + "'").ToArray()); }

        static readonly System.Text.RegularExpressions.Regex AxisRx = new System.Text.RegularExpressions.Regex(@"^\s*[+-]?[XYZxyz]\s*$");

        static double[] PlaneNormal(IFeature plane)
        {
            double[] t = ((MathTransform)((IRefPlane)plane.GetSpecificFeature2()).Transform).ArrayData as double[];
            return new double[] { t[6], t[7], t[8] };
        }

        // A model axis given as "X", "-Z" (want is its unit vector): the base plane facing that axis, whose normal is the pattern
        // direction. Anything else is returned as it is (want null).
        static object AxisRef(IModelDoc2 doc, object dir, out double[] want)
        {
            want = null; string s = dir as string; if (s == null || !AxisRx.IsMatch(s)) return dir;
            want = Pick.Direction(s); int seen = 0; IFeature f = doc.FirstFeature() as IFeature;
            while (f != null && seen < 3)
            {
                if (f.GetTypeName2() == "RefPlane") { seen++; double[] n = PlaneNormal(f); if (Math.Abs(n[0] * want[0] + n[1] * want[1] + n[2] * want[2]) > 0.99) return f; }
                f = f.GetNextFeature() as IFeature;
            }
            Ctx.Fail("no base plane faces model " + s.Trim() + "; give the direction as an edge, axis or plane"); return null;
        }

        static double[] Centre(IEnumerable<IFace2> faces)
        {
            double[] c = new double[3]; int k = 0;
            foreach (IFace2 f in faces) { double[] b = f.GetBox() as double[]; if (b == null) continue; for (int i = 0; i < 3; i++) c[i] += (b[i] + b[i + 3]) / 2; k++; }
            if (k == 0) return null; for (int i = 0; i < 3; i++) c[i] /= k; return c;
        }

        // How far the pattern's copies lie from the seed along dir (mm); NaN when the faces do not tell.
        static double Sense(List<IFeature> seeds, IFeature pattern, double[] dir)
        {
            double[] a = Centre(seeds.SelectMany(x => Pick.FacesOf(x))), b = Centre(Pick.FacesOf(pattern));
            if (a == null || b == null) return double.NaN;
            return ((b[0] - a[0]) * dir[0] + (b[1] - a[1]) * dir[1] + (b[2] - a[2]) * dir[2]) * 1000;
        }

        // Copies of features along one direction (or two): count includes the original; spacing is between neighbours. A direction is
        // a model axis ("X", "-Z": checked after the pattern is made, and flipped if the copies went the other way), or a straight edge,
        // sketch line, axis or plane (flip reverses it; the printed line says where the copies went).
        public static IFeature LinearPattern(string name, object features, object direction, object count, object spacing,
            object count2 = null, object spacing2 = null, object direction2 = null, bool flip = false, bool flip2 = false)
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.LinearPattern"); NoOpenSketch(doc); Sk.CheckFeatureName(doc, name, "pattern");
            List<IFeature> seeds = FeatureList(doc, features, "pattern");
            string ce, se, ce2 = null, se2 = null;
            int n = Count(count, "the pattern count", out ce); double s = Val(spacing, "the pattern spacing", out se); if (!(s > 0)) Ctx.Fail("the pattern spacing must be positive; give the direction the other way");
            int n2 = 1; double s2 = 0;
            if (count2 != null || spacing2 != null || direction2 != null)
            {
                if (count2 == null || spacing2 == null || direction2 == null) Ctx.Fail("a second pattern direction needs count2, spacing2 and direction2");
                n2 = Count(count2, "count2", out ce2); s2 = Val(spacing2, "spacing2", out se2); if (!(s2 > 0)) Ctx.Fail("spacing2 must be positive; give the direction the other way");
            }
            double[] want1, want2 = null;
            object r1 = AxisRef(doc, direction, out want1), r2 = n2 > 1 ? AxisRef(doc, direction2, out want2) : null;
            if ((want1 != null && flip) || (want2 != null && flip2)) Ctx.Fail("flip is for an edge or plane direction; with a model axis give the sign instead (\"-X\")");
            bool fl1 = flip, fl2 = flip2;
            if (want1 != null) { double[] pn = PlaneNormal((IFeature)r1); fl1 = pn[0] * want1[0] + pn[1] * want1[1] + pn[2] * want1[2] < 0; }
            if (want2 != null) { double[] pn = PlaneNormal((IFeature)r2); fl2 = pn[0] * want2[0] + pn[1] * want2[1] + pn[2] * want2[2] < 0; }
            double before = Volume(doc);
            string d1 = null, d2 = null;
            Func<bool, bool, IFeature> make = (a1, a2) =>
            {
                doc.ClearSelection2(true);
                d1 = Sel(doc, r1, MarkPatternDir1, "the pattern direction"); d2 = n2 > 1 ? Sel(doc, r2, MarkPatternDir2, "the second pattern direction") : null;
                foreach (IFeature sf in seeds) if (!sf.Select2(true, MarkPatternFeatures)) Ctx.Fail("could not select '" + sf.Name + "' to pattern");
                IFeature made = doc.FeatureManager.FeatureLinearPattern5(n, Ctx.M(s), n2, Ctx.M(s2), a1, a2, "NULL", "NULL", false, false, false, false, false, false, false, false, false, false, 0, 0, false, false) as IFeature;
                doc.ClearSelection2(true); return made;
            };
            IFeature f = make(fl1, fl2);
            if (f != null && (want1 != null || want2 != null))
            {
                double g1 = want1 != null ? Sense(seeds, f, want1) : 1, g2 = want2 != null ? Sense(seeds, f, want2) : 1;
                if (g1 < 0 || g2 < 0)
                {
                    doc.ClearSelection2(true); f.Select2(false, 0); doc.Extension.DeleteSelection2(0); doc.ClearSelection2(true);
                    if (g1 < 0) fl1 = !fl1; if (g2 < 0) fl2 = !fl2; f = make(fl1, fl2);
                    if (f != null) { g1 = want1 != null ? Sense(seeds, f, want1) : 1; g2 = want2 != null ? Sense(seeds, f, want2) : 1; if (g1 < 0 || g2 < 0) Ctx.Fail("pattern '" + name + "' goes the wrong way in both senses; give the direction as an edge instead"); }
                }
            }
            Named(f, name, "pattern", "check the direction reference (a model axis, a straight edge, sketch line, axis or plane)");
            if (want1 != null) d1 = "model " + SkXf.AxisName(want1); if (want2 != null) d2 = "model " + SkXf.AxisName(want2);
            List<OwnDim> dims = Dims(f);
            string txt = NameDim(f, dims, 2, n, "count", ce) + ", " + NameDim(f, dims, 0, s, "spacing", se);
            if (n2 > 1) txt += ", " + NameDim(f, dims, 2, n2, "count2", ce2) + ", " + NameDim(f, dims, 0, s2, "spacing2", se2);
            Rebuilt(doc, f); double after = Volume(doc); Changed(before, after, "pattern '" + name + "'");
            string went = ""; double[] c0 = Centre(seeds.SelectMany(x => Pick.FacesOf(x))), c1 = Centre(Pick.FacesOf(f));
            if (c0 != null && c1 != null) went = "; copies centred " + Ctx.N((c1[0] - c0[0]) * 1000) + ", " + Ctx.N((c1[1] - c0[1]) * 1000) + ", " + Ctx.N((c1[2] - c0[2]) * 1000) + " mm from the seed";
            Ctx.Print("Feature '" + name + "' [" + f.GetTypeName2() + "] of " + Names(seeds) + ": " + n + " x " + Ctx.N(s) + " mm along " + d1 + (want1 == null && flip ? " (flipped)" : "") +
                (n2 > 1 ? ", " + n2 + " x " + Ctx.N(s2) + " mm along " + d2 + (want2 == null && flip2 ? " (flipped)" : "") : "") + "; " + txt + went + "; " + Delta(before, after) + ".");
            return f;
        }

        // Copies of features equally spaced about an axis over angle degrees (360 by default); count includes the original.
        public static IFeature CircularPattern(string name, object features, object axis, object count, object angle = null, bool flip = false)
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.CircularPattern"); NoOpenSketch(doc); Sk.CheckFeatureName(doc, name, "pattern");
            List<IFeature> seeds = FeatureList(doc, features, "pattern");
            string ce, ae = null; int n = Count(count, "the pattern count", out ce);
            double a = angle == null ? 360 : Val(angle, "the pattern angle", out ae); if (!(a > 0 && a <= 360)) Ctx.Fail("the pattern angle must be above 0 and at most 360 degrees (" + Ctx.N(a) + ")");
            double before = Volume(doc);
            doc.ClearSelection2(true); string about = Sel(doc, axis, MarkPatternDir1, "the pattern axis");
            foreach (IFeature sf in seeds) if (!sf.Select2(true, MarkPatternFeatures)) Ctx.Fail("could not select '" + sf.Name + "' to pattern");
            IFeature f = doc.FeatureManager.FeatureCircularPattern5(n, a * Math.PI / 180, flip, "NULL", false, true, false, false, false, false, 1, 0, "NULL", false) as IFeature;
            doc.ClearSelection2(true);
            Named(f, name, "pattern", "check the axis (an axis, a circular edge, a cylindrical face or a sketch line)");
            List<OwnDim> dims = Dims(f);
            string txt = NameDim(f, dims, 2, n, "count", ce) + ", " + NameDim(f, dims, 1, a, "angle", ae);
            Rebuilt(doc, f); double after = Volume(doc); Changed(before, after, "pattern '" + name + "'");
            Ctx.Print("Feature '" + name + "' [" + f.GetTypeName2() + "] of " + Names(seeds) + ": " + n + " equally spaced over " + Ctx.N(a) + " deg about " + about + "; " + txt + "; " + Delta(before, after) + ".");
            return f;
        }

        public static IFeature Mirror(string name, object features, object plane)
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.Mirror"); NoOpenSketch(doc); Sk.CheckFeatureName(doc, name, "mirror");
            List<IFeature> seeds = FeatureList(doc, features, "mirror");
            double before = Volume(doc);
            doc.ClearSelection2(true); string about = Sel(doc, plane, MarkMirrorPlane, "the mirror plane");
            foreach (IFeature sf in seeds) if (!sf.Select2(true, MarkMirrorFeatures)) Ctx.Fail("could not select '" + sf.Name + "' to mirror");
            IFeature f = doc.FeatureManager.InsertMirrorFeature2(false, false, false, false, 0) as IFeature;
            doc.ClearSelection2(true);
            Named(f, name, "mirror", "check the mirror plane (a plane or a planar face)");
            Rebuilt(doc, f); double after = Volume(doc); Changed(before, after, "mirror '" + name + "'");
            Ctx.Print("Feature '" + name + "' [" + f.GetTypeName2() + "] of " + Names(seeds) + " about " + about + "; " + Delta(before, after) + ".");
            return f;
        }

        // ---------------------------------------------------------------- C11 delete and suppress

        static IFeature Existing(IModelDoc2 doc, string name)
        {
            IFeature f = Sk.Feature(doc, name); if (f == null) Ctx.Fail("there is no feature named '" + name + "'");
            return f;
        }

        static List<IFeature> Related(IFeature f, bool children)
        {
            List<IFeature> r = new List<IFeature>(); object[] os = (children ? f.GetChildren() : f.GetParents()) as object[];
            if (os != null) foreach (object o in os) { IFeature x = o as IFeature; if (x != null) r.Add(x); }
            return r;
        }

        // Deletes a feature, with its own sketch by default. A feature other features depend on is refused (listing them) unless
        // withChildren is true. Parameter links on every deleted dimension are removed first (PROBES P8).
        public static void Delete(string name, bool withSketch = true, bool withChildren = false)
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.Delete"); NoOpenSketch(doc);
            IFeature f = Existing(doc, name);
            List<IFeature> kids = Related(f, true);
            if (kids.Count > 0 && !withChildren) Ctx.Fail("'" + name + "' has features that depend on it: " + Names(kids) + ". Delete them first, or pass withChildren: true to delete them too.");
            // what goes: the feature, its children (and theirs), and the sketches each of them absorbs
            List<IFeature> gone = new List<IFeature>(); Queue<IFeature> q = new Queue<IFeature>(); q.Enqueue(f);
            while (q.Count > 0)
            {
                IFeature x = q.Dequeue(); if (gone.Any(g => Pick.Same(g, x))) continue; gone.Add(x);
                if (withSketch) foreach (IFeature p in Related(x, false)) if (p.GetTypeName2() == "ProfileFeature" && Related(p, true).All(c => Pick.Same(c, x))) gone.Add(p);
                if (withChildren) foreach (IFeature c in Related(x, true)) q.Enqueue(c);
            }
            int unbound = 0; foreach (IFeature g in gone) unbound += Par.UnbindAll(g.Name);
            List<string> names = gone.Select(g => g.Name).ToList();
            double before = Volume(doc);
            doc.ClearSelection2(true); if (!f.Select2(false, 0)) Ctx.Fail("could not select '" + name + "'");
            bool ok = doc.Extension.DeleteSelection2((withChildren ? 1 : 0) | (withSketch ? 2 : 0)); doc.ClearSelection2(true);
            if (!ok || Sk.Feature(doc, name) != null) Ctx.Fail("SOLIDWORKS did not delete '" + name + "'");
            doc.EditRebuild3(); double after = Volume(doc);
            List<string> left = names.Where(x => Sk.Feature(doc, x) != null).ToList();
            Ctx.Print("Deleted " + string.Join(", ", names.Where(x => !left.Contains(x)).Select(x => "'" + x + "'").ToArray()) + (left.Count > 0 ? " (kept: " + string.Join(", ", left.ToArray()) + ")" : "") +
                (unbound > 0 ? "; " + unbound + " parameter link(s) removed first" : "") + "; " + Delta(before, after) + ".");
        }

        // A feature switched off by its parameters, the way a SOLIDWORKS user does it: the equation
        // "Slots" = IIF("slot_n" < 2, "suppressed", "unsuppressed"). A linear pattern of one instance is a rebuild error (T3 2026-12-12:
        // flex slot_n 2 -> 1 gave "Slots: Unknown"), so a pattern whose count parameter can reach 1 needs this. condition is an equation
        // condition written as in Par.Expr, parameters in double quotes ("\"slot_n\" < 2"). A second call for the same feature
        // replaces its condition.
        public static void SuppressWhen(string name, string condition)
        {
            IModelDoc2 doc = Ctx.WriteModel("Ft.SuppressWhen"); NoOpenSketch(doc);
            IFeature f = Existing(doc, name); name = f.Name;
            if (string.IsNullOrWhiteSpace(condition)) Ctx.Fail("Ft.SuppressWhen needs a condition such as \"slot_n\" < 2");
            IEquationMgr em = doc.GetEquationMgr() as IEquationMgr; if (em == null) Ctx.Fail("this document has no equation manager");
            // The feature's own state equation; a global variable of the same name (SOLIDWORKS names are not case-sensitive) is refused.
            int existing = -1, n = em.GetCount();
            for (int i = 0; i < n; i++)
            {
                string l, r; if (!Par.SplitEquation(em.get_Equation(i), out l, out r) || !string.Equals(l, name, StringComparison.OrdinalIgnoreCase)) continue;
                if (em.get_GlobalVariable(i)) Ctx.Fail("a parameter is also named '" + l + "' (" + em.get_Equation(i).Trim() + "): SOLIDWORKS cannot tell it from the feature; rename one first");
                existing = i; break;
            }
            string text = "\"" + name + "\" = IIF(" + condition.Trim() + ", \"suppressed\", \"unsuppressed\")";
            string was = existing >= 0 ? em.get_Equation(existing) : null;
            double before = Volume(doc);
            if (existing >= 0)
            {
                em.set_Equation(existing, text);
                if (em.get_Equation(existing) != text && em.Status < 0) { em.set_Equation(existing, was); Ctx.Fail("SOLIDWORKS refused " + text + "; the old condition stays: " + was.Trim()); }
            }
            else
            {
                int k = em.Add2(-1, text, false);   // no solve: EditRebuild3 follows (PROBES P96)
                if (k < 0) Ctx.Fail("SOLIDWORKS refused " + text + " (IEquationMgr.Add2 returned " + k + "; the condition may name a parameter that does not exist)");
            }
            em.EvaluateAll(); doc.EditRebuild3();
            int at = -1; n = em.GetCount();
            for (int i = 0; i < n; i++) { string l, r; if (!em.get_GlobalVariable(i) && Par.SplitEquation(em.get_Equation(i), out l, out r) && string.Equals(l, name, StringComparison.OrdinalIgnoreCase)) { at = i; break; } }
            if (at < 0) Ctx.Fail("the equation " + text + " is not in the table after adding it");
            double after = Volume(doc);
            Ctx.Print("'" + name + "' is suppressed while " + condition.Trim() + ": " + em.get_Equation(at).Trim() + (was != null ? " (was " + was.Trim() + ")" : "") +
                "; now " + (f.IsSuppressed() ? "suppressed" : "unsuppressed") + "; " + Delta(before, after) + ".");
        }

        public static void Suppress(string name) { Suppression(name, true); }
        public static void Unsuppress(string name) { Suppression(name, false); }

        static void Suppression(string name, bool suppress)
        {
            IModelDoc2 doc = Ctx.WriteModel(suppress ? "Ft.Suppress" : "Ft.Unsuppress"); NoOpenSketch(doc);
            IFeature f = Existing(doc, name);
            if (f.IsSuppressed() == suppress) { Ctx.Print("'" + name + "' is already " + (suppress ? "suppressed" : "unsuppressed") + "."); return; }
            double before = Volume(doc);
            if (!f.SetSuppression2(suppress ? 0 : 1, 1, null)) Ctx.Fail("SOLIDWORKS did not " + (suppress ? "suppress" : "unsuppress") + " '" + name + "'");
            doc.EditRebuild3(); double after = Volume(doc);
            if (f.IsSuppressed() != suppress) Ctx.Fail("'" + name + "' is still " + (suppress ? "unsuppressed" : "suppressed"));
            Ctx.Print((suppress ? "Suppressed" : "Unsuppressed") + " '" + name + "' [" + f.GetTypeName2() + "]; " + Delta(before, after) + ".");
        }
    }
}
