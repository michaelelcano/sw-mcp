// Expectations in scripts (docs/DESIGN.md E2). Each one measures the active part and either prints "EXPECT ok: ..." or fails the script
// through Ctx.Fail, with a message that starts "EXPECT FAILED:", so sw_exec rolls back what the script added and puts the equation table
// back (4.9). Volume, box, body count and holes count the visible solid bodies only: hidden bodies, reference bodies among them (R25),
// are left out. Volume is the sum of IBody2.GetMassProperties, the number Ft prints after each feature. C# 5.
using System;
using System.Collections.Generic;
using System.Linq;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    public static class Expect
    {
        static IModelDoc2 Doc()
        {
            IModelDoc2 d = Ctx.Model();
            if (d == null) Fail("no document is active");
            if (d.GetType() != 1) Fail("expectations work on parts; '" + d.GetTitle() + "' is not a part");
            return d;
        }
        static void Fail(string what) { Ctx.Fail("EXPECT FAILED: " + what); }
        static void Ok(string what) { Ctx.Print("EXPECT ok: " + what); }

        // The visible solid bodies of the active part.
        static List<IBody2> Solids()
        {
            List<IBody2> r = new List<IBody2>(); object[] bs = null;
            try { bs = ((IPartDoc)Doc()).GetBodies2(0, true) as object[]; } catch { }
            if (bs != null) foreach (object b in bs) r.Add((IBody2)b);
            return r;
        }

        static double BodyVolume(IBody2 b)
        {
            double[] p = b.GetMassProperties(1.0) as double[];
            return p == null || p.Length < 4 ? 0 : p[3] * 1e9;
        }

        // ------------------------------------------------------------------------------------------------ volume, box, bodies
        // The visible solid volume is mm3 within tol; the tolerance is never below max(0.02, 2.5e-6 x mm3) (E6: a large merged body measured
        // about 1 ppm off). Returns the measured volume.
        public static double Volume(double mm3, double tol = 0)
        {
            List<IBody2> bs = Solids(); double v = 0;
            foreach (IBody2 b in bs) v += BodyVolume(b);
            double t = Math.Max(Math.Max(Math.Abs(tol), 0.02), 2.5e-6 * Math.Abs(mm3));
            if (Math.Abs(v - mm3) > t)
                Fail("volume is " + Ctx.N(v) + " mm3, expected " + Ctx.N(mm3) + " +- " + Ctx.N(t) + " mm3 (off by " + Ctx.N(v - mm3) + " mm3; " + bs.Count + " visible solid " + (bs.Count == 1 ? "body" : "bodies") + ")");
            Ok("volume " + Ctx.N(v) + " mm3 (expected " + Ctx.N(mm3) + " +- " + Ctx.N(t) + ")");
            return v;
        }

        // [x0, y0, z0, x1, y1, z1] in mm: the union of the visible solid bodies' extreme points (exact, PROBES P38), or of GetBodyBox for a
        // body whose extreme points cannot be read.
        public static double[] BoxOf()
        {
            List<IBody2> bs = Solids(); if (bs.Count == 0) Fail("the part has no visible solid body");
            double[] u = { double.MaxValue, double.MaxValue, double.MaxValue, double.MinValue, double.MinValue, double.MinValue };
            foreach (IBody2 b in bs)
            {
                double[] e = new double[6]; bool exact = true;
                for (int i = 0; i < 3 && exact; i++)
                    for (int s = 0; s < 2 && exact; s++)
                    {
                        double[] dir = new double[3]; dir[i] = s == 0 ? -1 : 1; double x, y, z; bool got;
                        try { got = b.GetExtremePoint(dir[0], dir[1], dir[2], out x, out y, out z); } catch { got = false; x = y = z = 0; }
                        if (!got) { exact = false; break; }
                        double[] p = { x * 1000, y * 1000, z * 1000 }; e[s == 0 ? i : i + 3] = p[i];
                    }
                if (!exact)
                {
                    double[] bb = null; try { bb = b.GetBodyBox() as double[]; } catch { }
                    if (bb == null || bb.Length < 6) Fail("SOLIDWORKS gave no box for a body");
                    for (int i = 0; i < 6; i++) e[i] = bb[i] * 1000;
                }
                for (int i = 0; i < 3; i++) { u[i] = Math.Min(u[i], e[i]); u[i + 3] = Math.Max(u[i + 3], e[i + 3]); }
            }
            return u;
        }

        // The box of the visible solid bodies is x by y by z mm along model X, Y and Z, each within tol. Returns [x, y, z].
        public static double[] Box(double x, double y, double z, double tol = 0.01)
        {
            double[] u = BoxOf(); double[] got = { u[3] - u[0], u[4] - u[1], u[5] - u[2] }, want = { x, y, z };
            double t = Math.Max(Math.Abs(tol), 1e-6); List<string> off = new List<string>(); string[] ax = { "X", "Y", "Z" };
            for (int i = 0; i < 3; i++) if (Math.Abs(got[i] - want[i]) > t) off.Add(ax[i] + " " + Ctx.N(got[i]) + " (expected " + Ctx.N(want[i]) + ")");
            string text = Ctx.N(got[0]) + " x " + Ctx.N(got[1]) + " x " + Ctx.N(got[2]) + " mm, from (" + Ctx.N(u[0]) + ", " + Ctx.N(u[1]) + ", " + Ctx.N(u[2]) + ") to (" + Ctx.N(u[3]) + ", " + Ctx.N(u[4]) + ", " + Ctx.N(u[5]) + ")";
            if (off.Count > 0) Fail("box is " + text + ": " + string.Join(", ", off.ToArray()) + ", tolerance " + Ctx.N(t) + " mm");
            Ok("box " + text);
            return got;
        }

        // The part has n visible solid bodies.
        public static int Bodies(int n)
        {
            List<IBody2> bs = Solids(); int hidden = 0;
            try { object[] all = ((IPartDoc)Doc()).GetBodies2(0, false) as object[]; hidden = (all == null ? 0 : all.Length) - bs.Count; } catch { }
            List<string> names = new List<string>(); foreach (IBody2 b in bs) { try { names.Add("'" + b.Name + "'"); } catch { } }
            string text = bs.Count + " visible solid " + (bs.Count == 1 ? "body" : "bodies") + (names.Count > 0 ? " (" + string.Join(", ", names.Take(8).ToArray()) + ")" : "") + (hidden > 0 ? ", " + hidden + " hidden left out" : "");
            if (bs.Count != n) Fail(text + ", expected " + n);
            Ok(text);
            return bs.Count;
        }

        // ------------------------------------------------------------------------------------------------ holes
        class Cyl { public IFace2 F; public double[] P, A; public double R; public int Up; public bool Open; }

        static double Dot(double[] a, double[] b) { return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]; }
        static bool Coaxial(Cyl a, Cyl b)
        {
            if (Math.Abs(Math.Abs(Dot(a.A, b.A)) - 1) > 1e-9 || Math.Abs(a.R - b.R) > 1e-9) return false;
            double[] d = { b.P[0] - a.P[0], b.P[1] - a.P[1], b.P[2] - a.P[2] }; double along = Dot(d, a.A);
            double off = Math.Sqrt(Math.Max(0, Dot(d, d) - along * along));
            return off < 1e-7;
        }
        static int Root(Cyl[] cs, int i) { while (cs[i].Up != i) i = cs[i].Up = cs[cs[i].Up].Up; return i; }
        static int IndexOf(Cyl[] cs, object face) { for (int j = 0; j < cs.Length; j++) if (Pick.Same(cs[j].F, face)) return j; return -1; }
        static List<IEdge> EdgesOf(IFace2 f) { List<IEdge> r = new List<IEdge>(); object[] es = f.GetEdges() as object[]; if (es != null) foreach (object o in es) r.Add((IEdge)o); return r; }
        static object Other(IEdge e, IFace2 f)
        {
            object[] adj = null; try { adj = e.GetTwoAdjacentFaces2() as object[]; } catch { }
            if (adj == null) return null;
            foreach (object o in adj) if (o != null && !Pick.Same(o, f)) return o;
            return null;
        }
        // Whether the edge lies in an outer loop of the face (a hole's rim sits in an inner loop of the face it opens onto), null if not found.
        static bool? InOuterLoop(IFace2 face, IEdge e)
        {
            object[] ls = null; try { ls = face.GetLoops() as object[]; } catch { }
            if (ls != null) foreach (object lo in ls)
            {
                ILoop2 l = (ILoop2)lo; object[] es = l.GetEdges() as object[];
                if (es != null) foreach (object o in es) if (Pick.Same(o, e)) return l.IsOuter();
            }
            return null;
        }

        // n holes of this diameter (mm, within tol). A hole is a set of coaxial cylindrical faces of that diameter that close round the axis
        // (fillets and slot ends are partial cylinders and do not count). It is a hole, not a boss, when the planar faces at its rims say so:
        // a rim in an inner loop of a face whose normal points away from the cylinder's middle (the face it is drilled into), or a rim in
        // the outer loop of a face whose normal points towards it (a blind hole's floor). Cylinders with no such rim count as holes and are
        // named in the message. Returns the number of holes.
        public static int Holes(double diameter, int count, double tol = 0.01)
        {
            List<Cyl> found = new List<Cyl>();
            foreach (IBody2 b in Solids())
            {
                object[] fs = b.GetFaces() as object[]; if (fs == null) continue;
                foreach (object fo in fs)
                {
                    IFace2 f = (IFace2)fo; ISurface s = f.GetSurface() as ISurface; if (s == null || !s.IsCylinder()) continue;
                    double[] p = s.CylinderParams as double[]; if (p == null || p.Length < 7) continue;
                    if (Math.Abs(2 * p[6] * 1000 - diameter) > Math.Max(Math.Abs(tol), 1e-6)) continue;
                    Cyl c = new Cyl(); c.F = f; c.P = new double[] { p[0], p[1], p[2] }; c.R = p[6];
                    double an = Math.Sqrt(p[3] * p[3] + p[4] * p[4] + p[5] * p[5]); c.A = new double[] { p[3] / an, p[4] / an, p[5] / an };
                    found.Add(c);
                }
            }
            Cyl[] cs = found.ToArray(); for (int i = 0; i < cs.Length; i++) cs[i].Up = i;
            // join faces that share a straight edge on the same axis; a straight edge to any other face leaves the cylinder open
            for (int i = 0; i < cs.Length; i++)
                foreach (IEdge e in EdgesOf(cs[i].F))
                {
                    ICurve cu = null; try { cu = e.GetCurve() as ICurve; } catch { }
                    if (cu == null || !cu.IsLine()) continue;
                    object o = Other(e, cs[i].F); if (o == null) continue; // a seam that bounds the same face on both sides
                    int j = IndexOf(cs, o);
                    if (j < 0 || !Coaxial(cs[i], cs[j])) { cs[i].Open = true; continue; }
                    int ri = Root(cs, i), rj = Root(cs, j); if (ri != rj) cs[ri].Up = rj;
                }
            Dictionary<int, List<Cyl>> groups = new Dictionary<int, List<Cyl>>();
            for (int i = 0; i < cs.Length; i++) { int r = Root(cs, i); List<Cyl> g; if (!groups.TryGetValue(r, out g)) groups[r] = g = new List<Cyl>(); g.Add(cs[i]); }

            int holes = 0, bosses = 0, partial = 0; List<string> unsure = new List<string>(), where = new List<string>();
            foreach (List<Cyl> g in groups.Values)
            {
                if (g.Any(x => x.Open)) { partial++; continue; }
                Cyl a = g[0];
                // the rims: circles of this radius on the group's faces, at t along the axis
                List<double> ts = new List<double>(); List<double[]> votes = new List<double[]>(); // [t, normal . axis, outer 1 / inner 0]
                foreach (Cyl c in g)
                    foreach (IEdge e in EdgesOf(c.F))
                    {
                        ICurve cu = null; try { cu = e.GetCurve() as ICurve; } catch { }
                        if (cu == null || !cu.IsCircle()) continue;
                        double[] cp = cu.CircleParams as double[]; if (cp == null || cp.Length < 7) continue;
                        double[] d = { cp[0] - a.P[0], cp[1] - a.P[1], cp[2] - a.P[2] }; double t = Dot(d, a.A); ts.Add(t);
                        IFace2 o = Other(e, c.F) as IFace2; if (o == null) continue;
                        ISurface os = o.GetSurface() as ISurface; if (os == null || !os.IsPlane()) continue;
                        double[] n = o.Normal as double[]; if (n == null || n.Length < 3) continue;
                        double na = Dot(n, a.A); if (Math.Abs(Math.Abs(na) - 1) > 1e-6) continue;
                        bool? outer = InOuterLoop(o, e); if (outer == null) continue;
                        votes.Add(new double[] { t, na, outer.Value ? 1 : 0 });
                    }
                double mid = ts.Count == 0 ? 0 : (ts.Min() + ts.Max()) / 2;
                int hv = 0, bv = 0;
                foreach (double[] v in votes)
                {
                    double d = (mid - v[0]) * v[1]; if (Math.Abs(d) < 1e-9) continue;
                    bool hole = (v[2] == 0 && d < 0) || (v[2] == 1 && d > 0);
                    if (hole) hv++; else bv++;
                }
                double[] m = { a.P[0] + a.A[0] * mid, a.P[1] + a.A[1] * mid, a.P[2] + a.A[2] * mid };
                string at = "(" + Ctx.N(m[0] * 1000) + ", " + Ctx.N(m[1] * 1000) + ", " + Ctx.N(m[2] * 1000) + ") along model " + SkXf.AxisName(a.A);
                if (bv > hv) { bosses++; continue; }
                holes++; where.Add(at);
                if (hv == bv) unsure.Add(at);
            }
            string text = holes + (holes == 1 ? " hole" : " holes") + " of " + Ctx.N(diameter) + " mm" + (where.Count > 0 ? " at " + string.Join("; ", where.Take(8).ToArray()) + (where.Count > 8 ? "; ..." : "") : "") +
                (unsure.Count > 0 ? "; " + unsure.Count + " of them could not be told from a boss (no planar face at a rim)" : "") +
                (bosses > 0 ? "; " + bosses + (bosses == 1 ? " boss" : " bosses") + " of that diameter left out" : "") +
                (partial > 0 ? "; " + partial + " partial " + (partial == 1 ? "cylinder" : "cylinders") + " (fillets, slot ends) left out" : "");
            if (holes != count) Fail(text + ", expected " + count);
            Ok(text);
            return holes;
        }

        // ------------------------------------------------------------------------------------------------ sketches and health
        // Every sketch that is not suppressed and not a rough sketch (R24) is fully defined. A waived sketch still fails, with its waiver.
        public static int FullyDefined()
        {
            IModelDoc2 doc = Doc(); HashSet<string> rough = Rules.RoughSketches(doc); int n = 0; List<string> bad = new List<string>();
            foreach (Rules.Entry e in Rules.Walk(doc))
            {
                if (!Rules.IsSketch(e.Type) || e.Suppressed || e.ParentSuppressed || rough.Contains(e.Name)) continue;
                int st = 1; try { st = ((ISketch)e.F.GetSpecificFeature2()).GetConstrainedStatus(); } catch { }
                n++; if (st == 3) continue;
                string w = SkRead.Waiver(doc, e.Name);
                bad.Add("'" + e.Name + "' is " + SkRead.StatusName(st) + (w != null ? " (waiver: " + w + ")" : ""));
            }
            if (bad.Count > 0) Fail(bad.Count + " of " + n + " sketches are not fully defined: " + string.Join("; ", bad.ToArray()));
            Ok(n + (n == 1 ? " sketch" : " sketches") + " fully defined");
            return n;
        }

        // sw_check health finds no ERROR (and, with noNotes, no NOTE either). Returns the report.
        public static HealthReport Healthy(bool noNotes = false)
        {
            HealthReport h = Rules.Check(Doc());
            List<string> bad = h.Findings.Where(f => f.Level == "ERROR" || (noNotes && f.Level == "NOTE")).Select(f => f.Line()).ToList();
            if (bad.Count > 0) Fail(h.Verdict + (noNotes && h.Errors == 0 ? " with " + h.Notes + " notes" : "") + ": " + string.Join(" | ", bad.ToArray()));
            Ok(h.Verdict);
            return h;
        }
    }
}
