// Selectors for model faces, edges and vertices (docs/DESIGN.md C6). Everything is found from geometry (normals, positions, which
// feature made a face), never from selection indices, so a script reads the same after the model changes. Positions are model mm.
// A call that is given a count fails with a description of everything it found when the count differs. C# 5.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    public static class Pick
    {
        const double Tol = 1e-6; // metres

        static IPartDoc Part()
        {
            IPartDoc p = Ctx.Model() as IPartDoc; if (p == null) Ctx.Fail("Pick works on parts");
            return p;
        }

        internal static List<IBody2> Solids()
        {
            List<IBody2> r = new List<IBody2>(); object[] bs = Part().GetBodies2(0, true) as object[];
            if (bs != null) foreach (object b in bs) r.Add((IBody2)b);
            return r;
        }

        internal static bool Same(object a, object b)
        {
            if (a == null || b == null) return false; if (ReferenceEquals(a, b)) return true;
            try { return Ctx.App != null && Ctx.App.IsSame(a, b) == 1; } catch { return false; }
        }

        static void AddUnique<T>(List<T> list, T item) { foreach (T x in list) if (Same(x, item)) return; list.Add(item); }

        static IFeature FeatureOf(object f)
        {
            IFeature ft = f as IFeature; if (ft != null) return ft;
            string n = f as string; if (n != null) { ft = Sk.Feature(Ctx.Model(), n); if (ft == null) Ctx.Fail("there is no feature named '" + n + "'"); return ft; }
            Ctx.Fail("expected a feature or a feature name, not " + (f == null ? "null" : f.GetType().Name)); return null;
        }

        static T Check<T>(List<T> found, int count, string what)
        {
            if (found.Count == count) return found[0];
            Ctx.Fail(what + ": " + found.Count + " found, 1 expected" + Listing(found.Cast<object>()) + (found.Count > 1 ? ". Narrow it with Pick.FaceAt / Pick.Vertex (a point on the one you mean) or take the list form." : ""));
            return default(T);
        }

        static List<T> CheckList<T>(List<T> found, int count, string what)
        {
            if (count >= 0 && found.Count != count) Ctx.Fail(what + ": " + found.Count + " found, " + count + " expected" + Listing(found.Cast<object>()));
            return found;
        }

        static string Listing(IEnumerable<object> items)
        {
            List<string> l = new List<string>(); int k = 0;
            foreach (object o in items) { if (k++ == 12) { l.Add("..."); break; } l.Add(Describe(o)); }
            return l.Count == 0 ? "" : ":\n  " + string.Join("\n  ", l.ToArray());
        }

        // "; the nearest is 2 mm away: the planar face ..." for a pick that found nothing at its point.
        static string Nearest(object near, double best)
        {
            if (near == null || best == double.MaxValue) return "";
            string d = "?"; try { d = Describe(near); } catch { }
            return "; the nearest is " + Ctx.N(best * 1000) + " mm away: the " + d;
        }

        // A pick by position finds what is at that point in the model as it is now (2026-12-12: a later cut took the picked point away).
        const string Gone = ". A pick by a point finds what is there in the model as it is now: if a later feature (a cut, fillet, chamfer or hole) " +
            "took the material at that point away, there is nothing left to find. Pick the entity before that feature and keep it with Pick.Name(entity, \"name\") " +
            "(Pick.Named(\"name\") finds it again after later features, unless one removes it entirely), or pick by what it is: Pick.Face(nx, ny, nz), Pick.FacesOf(feature), Pick.EdgesBetween(faceA, faceB)";

        static string P(double[] p, int at = 0) { return "(" + Ctx.N(p[at] * 1000) + ", " + Ctx.N(p[at + 1] * 1000) + ", " + Ctx.N(p[at + 2] * 1000) + ")"; }

        static string Owner(IFace2 f) { try { IFeature ft = f.GetFeature() as IFeature; return ft == null ? "" : " (" + ft.Name + ")"; } catch { return ""; } }

        // A one-line description of a face, edge or vertex, in model mm.
        public static string Describe(object o)
        {
            IFace2 f = o as IFace2;
            if (f != null)
            {
                ISurface s = f.GetSurface() as ISurface; double area = 0; try { area = f.GetArea() * 1e6; } catch { }
                if (s != null && s.IsPlane())
                {
                    double[] n = f.Normal as double[]; double[] pp = s.PlaneParams as double[];
                    return "planar face, normal model " + SkXf.AxisName(n) + ", through " + P(pp, 3) + ", area " + Ctx.N(area) + " mm2" + Owner(f);
                }
                if (s != null && s.IsCylinder())
                {
                    double[] c = s.CylinderParams as double[];
                    return "cylindrical face \u00D8" + Ctx.N(c[6] * 2000) + ", axis " + SkXf.AxisName(new double[] { c[3], c[4], c[5] }) + " through " + P(c) + ", area " + Ctx.N(area) + " mm2" + Owner(f);
                }
                return "face, area " + Ctx.N(area) + " mm2" + Owner(f);
            }
            IEdge e = o as IEdge;
            if (e != null)
            {
                ICurve c = e.GetCurve() as ICurve; IVertex a = e.GetStartVertex() as IVertex, b = e.GetEndVertex() as IVertex;
                if (c != null && c.IsCircle())
                {
                    double[] cp = c.CircleParams as double[];
                    return (a != null && b != null && !Same(a, b) ? "arc" : "circle") + " edge \u00D8" + Ctx.N(cp[6] * 2000) + ", centre " + P(cp) + ", axis " + SkXf.AxisName(new double[] { cp[3], cp[4], cp[5] });
                }
                if (a != null && b != null)
                {
                    double[] pa = a.GetPoint() as double[], pb = b.GetPoint() as double[];
                    double len = Math.Sqrt(Sq(pa[0] - pb[0]) + Sq(pa[1] - pb[1]) + Sq(pa[2] - pb[2])) * 1000;
                    return (c != null && c.IsLine() ? "line" : "curved") + " edge " + P(pa) + " to " + P(pb) + (c != null && c.IsLine() ? ", length " + Ctx.N(len) + " mm" : "");
                }
                return "closed edge";
            }
            IVertex v = o as IVertex; if (v != null) return "vertex " + P(v.GetPoint() as double[]);
            return o == null ? "null" : o.GetType().Name;
        }

        static double Sq(double x) { return x * x; }

        static double[] Unit(double nx, double ny, double nz)
        {
            double l = Math.Sqrt(nx * nx + ny * ny + nz * nz); if (!(l > 0)) Ctx.Fail("a direction needs a non-zero vector");
            return new double[] { nx / l, ny / l, nz / l };
        }

        public static List<IFace2> AllFaces()
        {
            List<IFace2> r = new List<IFace2>();
            foreach (IBody2 b in Solids()) { object[] fs = b.GetFaces() as object[]; if (fs != null) foreach (object o in fs) r.Add((IFace2)o); }
            return r;
        }

        // Planar faces whose outward normal is (nx, ny, nz), farthest along it first.
        public static List<IFace2> Faces(double nx, double ny, double nz, int count = -1)
        {
            double[] u = Unit(nx, ny, nz); List<KeyValuePair<double, IFace2>> hits = new List<KeyValuePair<double, IFace2>>();
            foreach (IFace2 f in AllFaces())
            {
                ISurface s = f.GetSurface() as ISurface; if (s == null || !s.IsPlane()) continue;
                double[] n = f.Normal as double[]; if (n == null || n[0] * u[0] + n[1] * u[1] + n[2] * u[2] < 1 - 1e-9) continue;
                double[] pp = s.PlaneParams as double[]; hits.Add(new KeyValuePair<double, IFace2>(pp[3] * u[0] + pp[4] * u[1] + pp[5] * u[2], f));
            }
            return CheckList(hits.OrderByDescending(h => h.Key).Select(h => h.Value).ToList(), count, "planar faces facing model " + SkXf.AxisName(u));
        }

        // The one planar face facing (nx, ny, nz); fails and lists them when there is not exactly one.
        public static IFace2 Face(double nx, double ny, double nz) { return Check(Faces(nx, ny, nz), 1, "planar face facing model " + SkXf.AxisName(Unit(nx, ny, nz))); }

        // The face that passes through the model point (x, y, z) in mm.
        public static IFace2 FaceAt(double x, double y, double z)
        {
            List<IFace2> hits = new List<IFace2>(); double best = double.MaxValue; IFace2 near = null;
            foreach (IFace2 f in AllFaces())
            {
                double[] c = f.GetClosestPointOn(Ctx.M(x), Ctx.M(y), Ctx.M(z)) as double[]; if (c == null) continue;
                double d = Math.Sqrt(Sq(c[0] - Ctx.M(x)) + Sq(c[1] - Ctx.M(y)) + Sq(c[2] - Ctx.M(z)));
                if (d < Tol) hits.Add(f); if (d < best) { best = d; near = f; }
            }
            if (hits.Count == 0) Ctx.Fail("no face passes through (" + Ctx.N(x) + ", " + Ctx.N(y) + ", " + Ctx.N(z) + ")" + Nearest(near, best) + Gone);
            return Check(hits, 1, "faces through (" + Ctx.N(x) + ", " + Ctx.N(y) + ", " + Ctx.N(z) + ") (a point on an edge touches both faces)");
        }

        public static List<IFace2> FacesOf(object feature, int count = -1)
        {
            IFeature f = FeatureOf(feature); List<IFace2> r = new List<IFace2>();
            object[] fs = f.GetFaces() as object[]; if (fs != null) foreach (object o in fs) r.Add((IFace2)o);
            return CheckList(r, count, "faces of '" + f.Name + "'");
        }

        public static List<IFace2> CylFaces(object feature, int count = -1)
        {
            List<IFace2> r = new List<IFace2>();
            foreach (IFace2 f in FacesOf(feature)) { ISurface s = f.GetSurface() as ISurface; if (s != null && s.IsCylinder()) r.Add(f); }
            return CheckList(r, count, "cylindrical faces of '" + FeatureOf(feature).Name + "'");
        }

        public static List<IEdge> Edges(IFace2 face, int count = -1)
        {
            List<IEdge> r = new List<IEdge>(); object[] es = face.GetEdges() as object[]; if (es != null) foreach (object o in es) r.Add((IEdge)o);
            return CheckList(r, count, "edges of the " + Describe(face));
        }

        // The edges of the face's outer boundary (not its holes).
        public static List<IEdge> OuterEdges(IFace2 face, int count = -1)
        {
            List<IEdge> r = new List<IEdge>(); object[] ls = face.GetLoops() as object[];
            if (ls != null) foreach (object lo in ls) { ILoop2 l = (ILoop2)lo; if (!l.IsOuter()) continue; object[] es = l.GetEdges() as object[]; if (es != null) foreach (object o in es) r.Add((IEdge)o); }
            return CheckList(r, count, "outer edges of the " + Describe(face));
        }

        // The edges the two faces share.
        public static List<IEdge> EdgesBetween(IFace2 a, IFace2 b, int count = -1)
        {
            List<IEdge> r = new List<IEdge>();
            foreach (IEdge e in Edges(a)) { object[] adj = e.GetTwoAdjacentFaces2() as object[]; if (adj != null && adj.Any(x => Same(x, b))) r.Add(e); }
            if (count >= 0 && r.Count != count && r.Count > 1 && Pieces(r))
                Ctx.Fail("edges between the " + Describe(a) + " and the " + Describe(b) + ": " + r.Count + " found, " + count + " expected" + Listing(r.Cast<object>()) +
                    "\nThey are pieces of one " + (r.All(IsLine) ? "straight line" : "circle") + ": a later feature (a cut, slot or hole across it) split the edge where it crosses it. " +
                    "Pass count: " + r.Count + " to take every piece (a fillet or chamfer wants all of them), or take one piece with Pick.EdgeAt(x, y, z) at a point on it");
            return CheckList(r, count, "edges between the " + Describe(a) + " and the " + Describe(b));
        }

        static bool IsLine(IEdge e) { ICurve c = null; try { c = e.GetCurve() as ICurve; } catch { } return c != null && c.IsLine(); }

        // True when the edges all lie on one straight line, or all on one circle (one edge split by a later feature).
        static bool Pieces(List<IEdge> es)
        {
            try
            {
                List<ICurve> cs = es.Select(e => e.GetCurve() as ICurve).ToList(); if (cs.Any(c => c == null)) return false;
                if (cs.All(c => c.IsLine()))
                {
                    double[] l0 = cs[0].LineParams as double[]; double[] u = Unit(l0[3], l0[4], l0[5]);
                    foreach (ICurve c in cs)
                    {
                        double[] l = c.LineParams as double[]; double[] v = Unit(l[3], l[4], l[5]);
                        if (Math.Abs(u[0] * v[0] + u[1] * v[1] + u[2] * v[2]) < 1 - 1e-9) return false;
                        double wx = l[0] - l0[0], wy = l[1] - l0[1], wz = l[2] - l0[2];
                        double cx = wy * u[2] - wz * u[1], cy = wz * u[0] - wx * u[2], cz = wx * u[1] - wy * u[0];
                        if (Math.Sqrt(cx * cx + cy * cy + cz * cz) > Tol) return false;
                    }
                    return true;
                }
                if (cs.All(c => c.IsCircle()))
                {
                    double[] c0 = cs[0].CircleParams as double[];
                    foreach (ICurve c in cs)
                    {
                        double[] k = c.CircleParams as double[];
                        if (Math.Sqrt(Sq(k[0] - c0[0]) + Sq(k[1] - c0[1]) + Sq(k[2] - c0[2])) > Tol || Math.Abs(k[6] - c0[6]) > Tol) return false;
                        if (Math.Abs(Math.Abs(k[3] * c0[3] + k[4] * c0[4] + k[5] * c0[5]) - 1) > 1e-9) return false;
                    }
                    return true;
                }
            }
            catch { }
            return false;
        }

        // The circular edge where a hole or boss meets a face.
        public static List<IEdge> Rim(IFace2 cylinder, IFace2 face, int count = -1) { return EdgesBetween(cylinder, face, count); }

        // The edges of a feature's faces; parallelTo keeps the straight edges along that model direction ("X", "-Y", or a vector).
        public static List<IEdge> EdgesOf(object feature, object parallelTo = null, int count = -1)
        {
            double[] dir = parallelTo == null ? null : Direction(parallelTo); List<IEdge> r = new List<IEdge>();
            foreach (IFace2 f in FacesOf(feature)) foreach (IEdge e in Edges(f))
            {
                if (dir != null)
                {
                    ICurve c = e.GetCurve() as ICurve; if (c == null || !c.IsLine()) continue;
                    double[] lp = c.LineParams as double[]; double[] u = Unit(lp[3], lp[4], lp[5]);
                    if (Math.Abs(u[0] * dir[0] + u[1] * dir[1] + u[2] * dir[2]) < 1 - 1e-9) continue;
                }
                AddUnique(r, e);
            }
            return CheckList(r, count, "edges of '" + FeatureOf(feature).Name + "'" + (dir != null ? " along model " + SkXf.AxisName(dir) : ""));
        }

        internal static double[] Direction(object d)
        {
            string s = d as string;
            if (s != null)
            {
                string t = s.Trim().ToUpperInvariant(); double sg = t.StartsWith("-", StringComparison.Ordinal) ? -1 : 1; t = t.TrimStart('+', '-');
                if (t == "X") return new double[] { sg, 0, 0 }; if (t == "Y") return new double[] { 0, sg, 0 }; if (t == "Z") return new double[] { 0, 0, sg };
                Ctx.Fail("direction '" + s + "' is not X, Y or Z (with an optional sign)");
            }
            double[] v = d as double[]; if (v != null && v.Length == 3) return Unit(v[0], v[1], v[2]);
            Ctx.Fail("a direction is \"X\", \"-Y\", \"Z\" or new double[] { x, y, z }"); return null;
        }

        // The model edge through (x, y, z) mm: the one edge of a solid body whose closest point to it is within 0.001 mm. D8 (lib/SkRough.cs)
        // prints Pick.EdgeAt with a point on the edge it names (a straight edge's midpoint, a point on a circular edge).
        public static IEdge EdgeAt(double x, double y, double z)
        {
            List<IEdge> hits = new List<IEdge>(); double best = double.MaxValue; object near = null;
            double mx = Ctx.M(x), my = Ctx.M(y), mz = Ctx.M(z);
            foreach (IBody2 b in Solids())
            {
                object[] es = b.GetEdges() as object[]; if (es == null) continue;
                foreach (object o in es)
                {
                    double[] p = null;
                    try { p = o.GetType().InvokeMember("GetClosestPointOn", System.Reflection.BindingFlags.InvokeMethod, null, o, new object[] { mx, my, mz }) as double[]; }
                    catch { p = null; }
                    if (p == null || p.Length < 3) continue;
                    double d = Math.Sqrt(Sq(p[0] - mx) + Sq(p[1] - my) + Sq(p[2] - mz)); if (d < best) { best = d; near = o; }
                    if (d < Tol) AddUnique(hits, (IEdge)o);
                }
            }
            if (hits.Count == 0) Ctx.Fail("no edge through (" + Ctx.N(x) + ", " + Ctx.N(y) + ", " + Ctx.N(z) + ")" + Nearest(near, best) + Gone);
            return Check(hits, 1, "edges through (" + Ctx.N(x) + ", " + Ctx.N(y) + ", " + Ctx.N(z) + ")");
        }

        // The model vertex at (x, y, z) mm.
        public static IVertex Vertex(double x, double y, double z)
        {
            List<IVertex> hits = new List<IVertex>(); double best = double.MaxValue; object near = null;
            foreach (IBody2 b in Solids())
            {
                object[] vs = b.GetVertices() as object[]; if (vs == null) continue;
                foreach (object o in vs) { double[] p = ((IVertex)o).GetPoint() as double[]; double d = Math.Sqrt(Sq(p[0] - Ctx.M(x)) + Sq(p[1] - Ctx.M(y)) + Sq(p[2] - Ctx.M(z))); if (d < best) { best = d; near = o; } if (d < Tol) hits.Add((IVertex)o); }
            }
            if (hits.Count == 0) Ctx.Fail("no vertex at (" + Ctx.N(x) + ", " + Ctx.N(y) + ", " + Ctx.N(z) + ")" + Nearest(near, best) + Gone);
            return Check(hits, 1, "vertices at (" + Ctx.N(x) + ", " + Ctx.N(y) + ", " + Ctx.N(z) + ")");
        }

        // A name kept on a face, edge or vertex through rebuilds (SetEntityName), found again with Named.
        public static void Name(object entity, string name)
        {
            if (string.IsNullOrEmpty(name)) Ctx.Fail("an entity name is needed");
            IPartDoc pd = Ctx.WriteModel("Pick.Name") as IPartDoc; if (pd == null) Ctx.Fail("Pick works on parts");
            if (!pd.SetEntityName(entity, name)) Ctx.Fail("SOLIDWORKS did not name the " + Describe(entity) + " '" + name + "' (the name may be in use)");
        }

        public static object Named(string name)
        {
            // swSelectType_e: faces 2, edges 1, vertices 3
            foreach (int t in new int[] { 2, 1, 3 }) { object o = null; try { o = Part().GetEntityByName(name, t); } catch { } if (o != null) return o; }
            Ctx.Fail("no face, edge or vertex is named '" + name + "'"); return null;
        }

        // Every edge, face or vertex in a mix of single entities and lists (List<IEdge>, arrays, SkRef).
        internal static List<object> Flatten(object o)
        {
            List<object> r = new List<object>();
            if (o == null) return r;
            SkRef rf = o as SkRef; if (rf != null) { r.Add(rf.E); return r; }
            if (o is string || o is IFace2 || o is IEdge || o is IVertex || o is IFeature) { r.Add(o); return r; }
            IEnumerable en = o as IEnumerable; if (en != null) { foreach (object x in en) r.AddRange(Flatten(x)); return r; }
            r.Add(o); return r;
        }
    }
}
