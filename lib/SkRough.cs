// D8 (docs/DESIGN.md): reading a sketch drawn by hand, for adoption (A9). Read-only and safe out of process: nothing is selected, no
// sketch is opened, nothing is written. sw_inspect sections ["sketch"] with detail "adopt" prints RoughReport.Lines(); Rough.Read
// (lib/Rough.cs) hands the same reading to a script as data. It adds to D1's block (SkRead.Describe):
//   (a) the plane, or the face in model terms with the Pick call that selects it;   (b) every point also in model mm;
//   (c) contours from an end-point graph next to CheckFeatureUse: open chains with both ends, closed loops, gaps, ends that look joined
//       but are not merged, branch points, crossings, T-junctions, zero-length and duplicate segments;
//   (d) the user's relations, external entities as model geometry with a Pick call, H/V and coincident marked "inferred while drawing?", and
//       the user's dimensions;
//   (e) observations, each a question and never applied: near H/V, near-equal lengths and radii, ends near a model edge or vertex seen
//       along the sketch normal, joins near tangent, near-symmetry, near-concentric arcs, values near a parameter;
//   (f) splines and ellipses with their points, text and blocks (listed, never adopted);   (g) size, centroid and overlapped features.
// Members the interop may not carry on every version (spline and ellipse points, edge evaluation) are called through IDispatch; one
// that is missing is reported as not read, never guessed. Model geometry is read for at most 2 s (PROBES P34's fallback). C# 5.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    // A point of the sketch: the user's id, sketch mm, model mm. Points computed by the reader (an arc's midpoint) have the id "".
    public sealed class RoughPoint
    {
        public string Id = ""; public double X, Y; public double[] Model = new double[3];
        internal List<string> Ids = new List<string>();   // the user's point ids this point stands for (several once healing merged ends)
        internal ISketchPoint P;
        public string ModelText { get { return "model (" + Ctx.N(Model[0]) + ", " + Ctx.N(Model[1]) + ", " + Ctx.N(Model[2]) + ")"; } }
        public override string ToString() { return (Id == "" ? "" : Id + " ") + "(" + Ctx.N(X) + ", " + Ctx.N(Y) + ")"; }
        internal RoughPoint Copy()
        {
            RoughPoint c = new RoughPoint(); c.Id = Id; c.X = X; c.Y = Y; c.Model = (double[])Model.Clone(); c.Ids = new List<string>(Ids); c.P = P;
            return c;
        }
    }

    // One segment of the user's sketch. Kind: line, arc, circle, ellipse, spline, parabola, text or other. Start and End are null for a closed
    // curve (circle, whole ellipse) and the same point for a closed spline. Mid: a point halfway along an arc, spline or ellipse arc.
    // Fit: a spline's fit points, or an ellipse's centre, major and minor points.
    public sealed class RoughSeg
    {
        public string Id = "?", Kind = "other"; public bool Construction;
        public RoughPoint Start, End, Center, Mid;
        public double Radius, Length; public bool Ccw;
        public List<RoughPoint> Fit = new List<RoughPoint>();
        internal List<double[]> Poly = new List<double[]>();   // sketch mm, from Start to End
        internal ISketchSegment Seg; internal int Order;
        public bool Open { get { return Start != null && End != null && Start.Id != End.Id; } }
        public override string ToString() { return Id; }

        // A copy whose points come from map (by id) or are copied into it; the user's sketch is never touched.
        internal RoughSeg Copy(Dictionary<string, RoughPoint> map)
        {
            RoughSeg c = new RoughSeg(); c.Id = Id; c.Kind = Kind; c.Construction = Construction; c.Radius = Radius; c.Length = Length; c.Ccw = Ccw; c.Seg = Seg; c.Order = Order;
            c.Start = Map(Start, map); c.End = Map(End, map); c.Center = Map(Center, map); c.Mid = Mid == null ? null : Mid.Copy();
            foreach (RoughPoint p in Fit) c.Fit.Add(Map(p, map));
            foreach (double[] q in Poly) c.Poly.Add((double[])q.Clone());
            return c;
        }
        static RoughPoint Map(RoughPoint p, Dictionary<string, RoughPoint> map)
        {
            if (p == null) return null; if (p.Id == "") return p.Copy();
            RoughPoint c; if (!map.TryGetValue(p.Id, out c)) { c = p.Copy(); map[p.Id] = c; }
            return c;
        }
    }

    // A contour of the end-point graph, in order. Reversed[i]: segment i runs from its End to its Start along the contour. First and
    // Last are an open chain's two ends (null for a closed loop).
    public sealed class RoughContour
    {
        public bool Closed;
        public List<RoughSeg> Segs = new List<RoughSeg>();
        public List<bool> Reversed = new List<bool>();
        public RoughPoint First, Last;
        internal SkXf Xf;   // the user's sketch's transform: Trace maps the user's points through model space
        internal int Order;
        public RoughPoint From(int i) { return Reversed[i] ? Segs[i].End : Segs[i].Start; }
        public RoughPoint To(int i) { return Reversed[i] ? Segs[i].Start : Segs[i].End; }
        public List<string> Ids { get { return Segs.Select(x => x.Id).ToList(); } }
        public string Text()
        {
            string list = string.Join(", ", Segs.Select(x => x.Id + (x.Kind == "line" || x.Kind == "arc" ? "" : " (" + x.Kind + ")")).ToArray());
            string n = Segs.Count + " segment" + (Segs.Count == 1 ? "" : "s");
            if (Closed || First == null || Last == null) return "closed loop of " + n + ": " + list;
            return "open chain of " + n + " from " + First + " " + First.ModelText + " to " + Last + " " + Last.ModelText + ": " + list;
        }
        public override string ToString() { return Text(); }
    }

    public sealed class RoughGap { public RoughPoint A, B; public double Distance; }

    // An end of the user's sketch near model geometry seen along the sketch normal: the edge or vertex, how far, and the Pick call that selects it.
    public sealed class RoughNear
    {
        public RoughPoint Point; public double Distance; public bool Vertex; public string What, Pick;
        internal double[] Target;   // sketch mm: the nearest point of the edge or vertex as seen in the sketch
    }

    // Model geometry seen along the sketch normal: a vertex (0), a straight edge (1), a circular edge whose axis is the normal (2).
    internal sealed class RoughPrim
    {
        public int Kind; public double[] P, Q, C; public double R, A0, Sweep; public bool Full, EdgeOn; public double Depth;   // EdgeOn: a circle edge seen edge-on, read as the straight segment P..Q (Kind 1)
        public object Ent; public double[] At;   // the vertex or edge, and a model point (mm) on it for the Pick call
        string what; public string Owner;
        public string What { get { if (what == null) what = SkRough.PrimText(this); return what; } }
        public string Pick { get { return At == null ? null : (Kind == 0 ? "Pick.Vertex(" : "Pick.EdgeAt(") + Ctx.N(At[0]) + ", " + Ctx.N(At[1]) + ", " + Ctx.N(At[2]) + ")"; } }
        public double Dist(double x, double y, out double[] foot)
        {
            foot = null;
            if (Kind == 0) { foot = new double[] { P[0], P[1] }; return SkRough.Hyp(x - P[0], y - P[1]); }
            if (Kind == 1) return SkRough.ToSegment(x, y, P, Q, out foot);
            double a = Math.Atan2(y - C[1], x - C[0]), d = SkRough.Hyp(x - C[0], y - C[1]);
            if (Full || SkRough.InSpan(A0, Sweep, a)) { foot = new double[] { C[0] + R * Math.Cos(a), C[1] + R * Math.Sin(a) }; return Math.Abs(d - R); }
            double[] e1 = { C[0] + R * Math.Cos(A0), C[1] + R * Math.Sin(A0) }, e2 = { C[0] + R * Math.Cos(A0 + Sweep), C[1] + R * Math.Sin(A0 + Sweep) };
            double d1 = SkRough.Hyp(x - e1[0], y - e1[1]), d2 = SkRough.Hyp(x - e2[0], y - e2[1]);
            foot = d1 <= d2 ? e1 : e2; return Math.Min(d1, d2);
        }
    }

    public sealed class RoughReport
    {
        public string Sketch, Status = "?", Where = "", Fingerprint = "";
        public bool Is3D; public List<string> UsedBy = new List<string>();
        public string PlaneName;   // the reference plane it was drawn on, or null
        public IFace2 Face;        // the face it was drawn on, while SOLIDWORKS still returns it
        public SkXf Xf;
        public Dictionary<string, RoughPoint> Points = new Dictionary<string, RoughPoint>();
        public List<RoughSeg> Segments = new List<RoughSeg>();
        public List<RoughContour> Contours = new List<RoughContour>();
        public int OpenChains, ClosedLoops, UseResult = -99, UseOpen, UseClosed;
        public List<RoughGap> Gaps = new List<RoughGap>();
        public List<RoughNear> Near = new List<RoughNear>();
        public List<string> D1 = new List<string>();
        public List<string> Defects = new List<string>();       // (c)
        public List<string> Relations = new List<string>();     // (d)
        public List<string> Dimensions = new List<string>();    // (d)
        public List<string> Observations = new List<string>();  // (e)
        public List<string> Curves = new List<string>();        // (f)
        public List<string> Overlaps = new List<string>();      // (g)
        public List<string> Unread = new List<string>();
        public double Size, Width, Height, GapTol = 2, NearTol = 1;
        public double[] Box, Centroid, CentroidModel;
        public string SizeText = "";
        internal List<RoughPrim> Prims = new List<RoughPrim>();
        internal bool ModelRead;
        internal HashSet<string> Rel = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // "H:L1.1", "V:L1.1", "T:A|B", "E:A|B", "C:A|B"

        // The nearest model edge or vertex to a sketch point, seen along the normal (null when the model was not read).
        internal RoughPrim Nearest(double x, double y, out double dist, out double[] foot)
        {
            RoughPrim best = null; dist = double.MaxValue; foot = null;
            foreach (RoughPrim p in Prims)
            {
                double[] f; double d = p.Dist(x, y, out f);
                // ties: a vertex first, then a real edge over a circle seen edge-on, then the one nearer the sketch plane
                bool better = best == null || d < dist - 1e-6 || (Math.Abs(d - dist) <= 1e-6 && (p.Kind == 0 && best.Kind != 0 ||
                    p.Kind != 0 && best.Kind != 0 && best.EdgeOn && !p.EdgeOn || p.Kind == best.Kind && p.EdgeOn == best.EdgeOn && p.Depth < best.Depth - 1e-6));
                if (better) { best = p; dist = d; foot = f; }
            }
            return best;
        }

        public string UseText
        {
            get
            {
                if (UseResult == -99) return "CheckFeatureUse not read";
                if (UseResult == 0) return "CheckFeatureUse as a boss: suits a boss, " + UseOpen + " open, " + UseClosed + " closed contours";
                // SOLIDWORKS fills the counts only when the result is 0 (PROBES P34: they read 0, 0 next to 2 open chains)
                return "CheckFeatureUse as a boss: " + SkRead.CheckUseName(UseResult) + " (" + UseResult + ")";
            }
        }

        public List<string> Lines()
        {
            List<string> o = new List<string>(D1);
            if (Is3D) { o.Add("  adopt: a 3D sketch is not read for adoption (D8 reads 2D sketches)."); return o; }
            o.Add("  adopt (D8, read only: nothing below is applied to the sketch); fingerprint " + Fingerprint + ".");
            o.Add("  (a) " + Where);
            o.Add("  (b) points, sketch mm then model mm:");
            List<RoughPoint> pts = Points.Values.ToList(); pts.Sort(delegate(RoughPoint a, RoughPoint b) { return SkRough.IdCompare(a.Id, b.Id); });
            int k = 0;
            foreach (RoughPoint p in pts) { if (k++ == 120) { o.Add("    ... and " + (pts.Count - 120) + " more points"); break; } o.Add("    " + p.Id + " (" + Ctx.N(p.X) + ", " + Ctx.N(p.Y) + ") " + p.ModelText); }
            o.Add("  (c) contours from the end-point graph: " + SkRough.Count(OpenChains, "open chain") + ", " + SkRough.Count(ClosedLoops, "closed loop") + "; " + UseText + ".");
            foreach (RoughContour c in Contours) o.Add("    " + c.Text());
            foreach (string s in Defects) o.Add("    " + s);
            if (Defects.Count == 0) o.Add("    no gaps, unmerged ends, branch points, crossings, T-junctions, zero-length or duplicate segments");
            o.Add("  (d) relations as drawn: " + (Relations.Count == 0 ? "none" : Relations.Count.ToString(CultureInfo.InvariantCulture)));
            foreach (string s in Relations) o.Add("    " + s);
            o.Add("    dimensions (the user's values are intent): " + (Dimensions.Count == 0 ? "none" : string.Join("; ", Dimensions.ToArray())));
            o.Add("  (e) observations, each a question, never applied:");
            foreach (string s in Observations) o.Add("    " + s);
            if (Observations.Count == 0) o.Add("    (none)");
            o.Add("  (f) splines, ellipses, text and blocks: " + (Curves.Count == 0 ? "none" : ""));
            foreach (string s in Curves) o.Add("    " + s);
            o.Add("  (g) " + SizeText);
            foreach (string s in Unread) o.Add("  not read: " + s);
            return o;
        }

        // (c) and (e) together: what Rough.Read hands a script as its notes.
        public List<string> Notes() { List<string> r = new List<string>(Defects); r.AddRange(Observations); return r; }
    }

    public static class SkRough
    {
        const long Budget = 2000;   // ms for each read of model geometry
        const double On = 1e-4;     // mm: closer than this is "on"

        // ------------------------------------------------------------------------------------------------ entry points
        // D8 on one sketch feature.
        public static RoughReport Read(IModelDoc2 doc, IFeature sketchFeature)
        {
            if (sketchFeature == null) Ctx.Fail("SkRough.Read: no sketch feature");
            string type = sketchFeature.GetTypeName2();
            if (type != "ProfileFeature" && type != "3DProfileFeature") Ctx.Fail("'" + sketchFeature.Name + "' is a " + type + ", not a sketch");
            ISketch sk = sketchFeature.GetSpecificFeature2() as ISketch; if (sk == null) Ctx.Fail("sketch '" + sketchFeature.Name + "' could not be read");
            RoughReport r = new RoughReport(); r.Sketch = sketchFeature.Name;
            try { r.D1 = SkRead.Describe(doc, sketchFeature, false); } catch (Exception ex) { r.D1 = new List<string>(); r.D1.Add("Sketch '" + sketchFeature.Name + "': the D1 read-back failed (" + ex.GetType().Name + ")."); }
            try { r.Is3D = sk.Is3D(); } catch { }
            try { r.Status = SkRead.StatusName(sk.GetConstrainedStatus()); } catch { }
            try { object[] ch = sketchFeature.GetChildren() as object[]; if (ch != null) foreach (object x in ch) { IFeature cf = x as IFeature; if (cf != null) r.UsedBy.Add(cf.Name); } } catch { }
            if (r.Is3D) return r;

            Rd d = new Rd(); d.Doc = doc; d.S = sk; d.F = sketchFeature;
            try { d.Xf = new SkXf(sk); } catch { }
            r.Xf = d.Xf;
            ReadSegments(d);
            r.Points = d.Pts; r.Segments = d.Segs; r.Unread.AddRange(d.Unread);
            SizeOf(r);
            r.GapTol = Math.Max(2.0, 0.02 * r.Size); r.NearTol = Math.Max(1.0, 0.02 * r.Size);
            Place(d, r);
            List<string> branches; r.Contours = Graph(d.Segs, out branches);
            foreach (RoughContour c in r.Contours) c.Xf = d.Xf;
            r.OpenChains = r.Contours.Count(c => !c.Closed); r.ClosedLoops = r.Contours.Count - r.OpenChains;
            try { int op = 0, cl = 0; r.UseResult = sk.CheckFeatureUse(3, ref op, ref cl); r.UseOpen = op; r.UseClosed = cl; } catch { }
            Defects(d, r, branches);
            ReadRelations(d, r);
            ReadModel(d, r);
            Observe(d, r);
            CurvesOf(d, r);
            Overlaps(d, r);
            r.Fingerprint = Fingerprint(doc, sketchFeature);
            return r;
        }

        // {open, closed}: the contours of the sketch's end-point graph (construction geometry and text left out), read on its own (P34).
        // D5a and D9 count with Track.ContourCounts, which walks the same graph (Graph) on ends joined by position.
        public static int[] Contours(ISketch sk)
        {
            Rd d = new Rd(); d.S = sk; ReadSegments(d);
            List<string> br; List<RoughContour> cs = Graph(d.Segs, out br);
            int open = cs.Count(c => !c.Closed); return new int[] { open, cs.Count - open };
        }

        // The sketch's fingerprint without its name or visibility: P32's key (Track.Sketch(doc, f).Key(), the one sw_changes compares),
        // else, when that read fails, a hash of the same content read here (segments and points to 1e-4 mm, relation keys, dimension
        // values). Rough.Keep records it in swmcp_rough:<name>; R24 and t18 compare it.
        public static string Fingerprint(IModelDoc2 doc, IFeature sketchFeature)
        {
            ISketch sk = sketchFeature == null ? null : sketchFeature.GetSpecificFeature2() as ISketch;
            if (sk == null) Ctx.Fail("Fingerprint: not a sketch");
            try { string k = Track.Sketch(doc, sketchFeature).Key(); if (!string.IsNullOrEmpty(k)) return k; } catch { }
            Rd d = new Rd(); d.Doc = doc; d.S = sk; d.F = sketchFeature; ReadSegments(d);
            return Print(d);
        }

        // ------------------------------------------------------------------------------------------------ reading the user's sketch
        sealed class Rd
        {
            public IModelDoc2 Doc; public ISketch S; public IFeature F; public SkXf Xf;
            public Dictionary<string, RoughPoint> Pts = new Dictionary<string, RoughPoint>();
            public List<RoughSeg> Segs = new List<RoughSeg>();
            public List<string> Unread = new List<string>();
            public RoughPoint Pt(object o)
            {
                ISketchPoint p = o as ISketchPoint; if (p == null) return null;
                string id = SkRead.PtId(p); RoughPoint r;
                if (Pts.TryGetValue(id, out r)) return r;
                r = new RoughPoint(); r.Id = id; r.Ids.Add(id); r.P = p; r.X = p.X * 1000; r.Y = p.Y * 1000;
                if (Xf != null) r.Model = Xf.ToModel(r.X, r.Y);
                Pts[id] = r; return r;
            }
            // a point the reader computed (not in the sketch)
            public RoughPoint Free(double x, double y)
            {
                RoughPoint r = new RoughPoint(); r.X = x; r.Y = y; if (Xf != null) r.Model = Xf.ToModel(x, y); return r;
            }
            // a sketch point at (x, y) when there is one, else a computed point
            public RoughPoint At(double x, double y)
            {
                foreach (RoughPoint p in Pts.Values) if (Math.Abs(p.X - x) < 1e-6 && Math.Abs(p.Y - y) < 1e-6) return p;
                return Free(x, y);
            }
        }

        static void ReadSegments(Rd d)
        {
            object[] pts = null; try { pts = d.S.GetSketchPoints2() as object[]; } catch { }
            if (pts != null) foreach (object po in pts) { try { d.Pt(po); } catch { } }
            object[] segs = null; try { segs = d.S.GetSketchSegments() as object[]; } catch { }
            if (segs == null) return;
            int order = 0;
            foreach (object so in segs)
            {
                ISketchSegment s = so as ISketchSegment; if (s == null) continue;
                RoughSeg g = new RoughSeg(); g.Seg = s; g.Order = order++;
                try { g.Id = SkRead.SegId(s); } catch { }
                try { g.Construction = s.ConstructionGeometry; } catch { }
                int t = -1; try { t = s.GetType(); } catch { }
                try { g.Length = s.GetLength() * 1000; } catch { }
                try { ReadOne(d, s, t, g); }
                catch (Exception ex) { d.Unread.Add(g.Id + " (" + ex.GetType().Name + ")"); }
                d.Segs.Add(g);
            }
        }

        static void ReadOne(Rd d, ISketchSegment s, int t, RoughSeg g)
        {
            if (t == 0)
            {
                ISketchLine l = (ISketchLine)s; g.Kind = "line"; g.Start = d.Pt(l.GetStartPoint2()); g.End = d.Pt(l.GetEndPoint2());
                g.Poly.Add(new double[] { g.Start.X, g.Start.Y }); g.Poly.Add(new double[] { g.End.X, g.End.Y }); g.Length = Hyp(g.End.X - g.Start.X, g.End.Y - g.Start.Y);
            }
            else if (t == 1)
            {
                ISketchArc a = (ISketchArc)s; g.Center = d.Pt(a.GetCenterPoint2()); g.Radius = a.GetRadius() * 1000;
                if (a.IsCircle() == 1) { g.Kind = "circle"; g.Poly = Ring(g.Center.X, g.Center.Y, g.Radius, 0, 2 * Math.PI, true); g.Length = 2 * Math.PI * g.Radius; return; }
                g.Kind = "arc"; g.Start = d.Pt(a.GetStartPoint2()); g.End = d.Pt(a.GetEndPoint2()); g.Ccw = a.GetRotationDir() == 1;
                double a1 = Math.Atan2(g.Start.Y - g.Center.Y, g.Start.X - g.Center.X), a2 = Math.Atan2(g.End.Y - g.Center.Y, g.End.X - g.Center.X);
                double sweep = Sweep(a1, a2, g.Ccw);
                g.Poly = Ring(g.Center.X, g.Center.Y, g.Radius, a1, sweep, g.Ccw);
                g.Poly[0] = new double[] { g.Start.X, g.Start.Y }; g.Poly[g.Poly.Count - 1] = new double[] { g.End.X, g.End.Y };
                double am = a1 + (g.Ccw ? 1 : -1) * sweep / 2; g.Mid = d.Free(g.Center.X + g.Radius * Math.Cos(am), g.Center.Y + g.Radius * Math.Sin(am));
                g.Length = sweep * g.Radius;
            }
            else if (t == 2)
            {
                g.Kind = "ellipse";
                RoughPoint c = d.Pt(Late(s, "GetCenterPoint2", false)), mj = d.Pt(Late(s, "GetMajorPoint2", false)), mn = d.Pt(Late(s, "GetMinorPoint2", false));
                RoughPoint p1 = d.Pt(Late(s, "GetStartPoint2", false)), p2 = d.Pt(Late(s, "GetEndPoint2", false));
                if (c == null || mj == null || mn == null) { d.Unread.Add(g.Id + " (ellipse: centre, major or minor point not returned)"); return; }
                g.Center = c; g.Fit.Add(c); g.Fit.Add(mj); g.Fit.Add(mn);
                bool partial = p1 != null && p2 != null && p1.Id != p2.Id;
                double ax = mj.X - c.X, ay = mj.Y - c.Y, A = Hyp(ax, ay), B = Hyp(mn.X - c.X, mn.Y - c.Y); if (A < 1e-9) return;
                double ux = ax / A, uy = ay / A, vx = -uy, vy = ux;
                double t1 = 0, sw = 2 * Math.PI;
                if (partial)
                {
                    g.Start = p1; g.End = p2;
                    t1 = EllipseParam(c, ux, uy, vx, vy, A, B, p1); double t2 = EllipseParam(c, ux, uy, vx, vy, A, B, p2);
                    sw = t2 - t1; while (sw <= 1e-12) sw += 2 * Math.PI; while (sw > 2 * Math.PI) sw -= 2 * Math.PI;
                }
                int n = 32;
                for (int i = 0; i <= n; i++) { double q = t1 + sw * i / n; g.Poly.Add(new double[] { c.X + A * Math.Cos(q) * ux + B * Math.Sin(q) * vx, c.Y + A * Math.Cos(q) * uy + B * Math.Sin(q) * vy }); }
                if (partial) { double q = t1 + sw / 2; g.Mid = d.Free(c.X + A * Math.Cos(q) * ux + B * Math.Sin(q) * vx, c.Y + A * Math.Cos(q) * uy + B * Math.Sin(q) * vy); }
                g.Length = PolyLength(g.Poly);
            }
            else if (t == 3)
            {
                g.Kind = "spline";
                object raw = Late(s, "GetPoints2", false); object[] fo = raw as object[]; double[] fd = raw as double[];
                if (fo != null) foreach (object o in fo) { RoughPoint q = d.Pt(o); if (q != null) g.Fit.Add(q); }
                else if (fd != null) for (int i = 0; i + 2 < fd.Length; i += 3) g.Fit.Add(d.At(fd[i] * 1000, fd[i + 1] * 1000));
                if (g.Fit.Count < 2) { d.Unread.Add(g.Id + " (spline: fit points not returned)"); return; }
                g.Start = g.Fit[0]; g.End = g.Fit[g.Fit.Count - 1]; g.Mid = g.Fit[g.Fit.Count / 2];
                foreach (RoughPoint q in g.Fit) g.Poly.Add(new double[] { q.X, q.Y });
                if (g.Length <= 0) g.Length = PolyLength(g.Poly);
            }
            else if (t == 4) g.Kind = "text";
            else if (t == 5)
            {
                g.Kind = "parabola"; g.Start = d.Pt(Late(s, "GetStartPoint2", false)); g.End = d.Pt(Late(s, "GetEndPoint2", false));
                if (g.Start == null || g.End == null) { d.Unread.Add(g.Id + " (parabola: end points not returned)"); g.Start = null; g.End = null; return; }
                g.Poly.Add(new double[] { g.Start.X, g.Start.Y }); g.Poly.Add(new double[] { g.End.X, g.End.Y });
            }
        }

        static double EllipseParam(RoughPoint c, double ux, double uy, double vx, double vy, double A, double B, RoughPoint p)
        {
            double dx = p.X - c.X, dy = p.Y - c.Y; return Math.Atan2((dx * vx + dy * vy) / Math.Max(B, 1e-12), (dx * ux + dy * uy) / A);
        }

        // ------------------------------------------------------------------------------------------------ (a) where it is
        static void Place(Rd d, RoughReport r)
        {
            // P33: GetReferenceEntity gives type 4 and the IRefPlane on a plane, 2 and the IFace2 on a face, and null (type left as
            // passed) once a later feature removed the face; the sketch still rebuilds and GetParents still names the feature the face
            // came from. GetParents listed the plane first and Origin after it; the origin is skipped and the order is not relied on.
            int refType = -1; object refEnt = null;
            try { refEnt = d.S.GetReferenceEntity(ref refType); } catch { }
            string planeName = null, parentName = null, firstName = null, firstType = null;
            try
            {
                object[] ps = d.F.GetParents() as object[];
                if (ps != null) foreach (object x in ps)
                {
                    IFeature pf = x as IFeature; if (pf == null) continue;
                    string pt = pf.GetTypeName2(); if (pt == "OriginProfileFeature") continue;
                    if (firstName == null) { firstName = pf.Name; firstType = pt; }
                    if (pt == "RefPlane") { if (planeName == null) planeName = pf.Name; }
                    else if (parentName == null) parentName = pf.Name;
                }
            }
            catch { }
            bool onPlane = planeName != null && !(refEnt is IFace2) && (refEnt is IRefPlane || firstType == "RefPlane");
            double[] o = d.Xf == null ? new double[3] : d.Xf.ToModel(0, 0);
            string axes = d.Xf == null ? "" : d.Xf.AxesText();
            if (onPlane) { r.PlaneName = planeName; r.Where = "on " + planeName + ": " + axes + "; the sketch origin is model " + P3(o) + "."; return; }
            IFace2 face = refEnt as IFace2;
            double[] n = d.Xf == null ? new double[] { 0, 0, 1 } : d.Xf.Axis(2);
            string owner = parentName ?? firstName ?? "the part";
            if (face == null)
            {
                face = FaceThrough(d.Doc, n, o);
                if (face == null)
                {
                    r.Where = "on a face of " + owner + " that SOLIDWORKS no longer returns (a later feature changed it): plane normal model " + SkXf.AxisName(n) + ", through " + P3(o) +
                        "; " + axes + ". Begin the new sketch on a plane through that point (Ft.OffsetPlane) or on a face still there.";
                    return;
                }
            }
            r.Face = face; try { IFeature ff = face.GetFeature() as IFeature; if (ff != null) owner = ff.Name; } catch { }
            r.Where = "face of " + owner + ", normal model " + SkXf.AxisName(n) + ", through " + P3(o) + ", " + FacePick(d.Doc, face, r) + "; " + axes + ".";
        }

        // A planar face of the part in the sketch's plane (a face sketch whose face SOLIDWORKS no longer hands back).
        static IFace2 FaceThrough(IModelDoc2 doc, double[] n, double[] o)
        {
            foreach (IFace2 f in PlanarFaces(doc))
            {
                double[] fn = f.Normal as double[]; if (fn == null || Math.Abs(fn[0] * n[0] + fn[1] * n[1] + fn[2] * n[2]) < 1 - 1e-9) continue;
                ISurface s = f.GetSurface() as ISurface; double[] pp = s == null ? null : s.PlaneParams as double[]; if (pp == null) continue;
                double dist = ((o[0] / 1000 - pp[3]) * fn[0] + (o[1] / 1000 - pp[4]) * fn[1] + (o[2] / 1000 - pp[5]) * fn[2]) * 1000;
                if (Math.Abs(dist) < 1e-4) return f;
            }
            return null;
        }

        static List<IFace2> PlanarFaces(IModelDoc2 doc)
        {
            List<IFace2> r = new List<IFace2>(); IPartDoc part = doc as IPartDoc; if (part == null) return r;
            object[] bodies = null; try { bodies = part.GetBodies2(0, true) as object[]; } catch { }
            if (bodies != null) foreach (object bo in bodies)
            {
                IBody2 b = bo as IBody2; if (b == null) continue; object[] fs = null; try { fs = b.GetFaces() as object[]; } catch { }
                if (fs != null) foreach (object fo in fs) { IFace2 f = fo as IFace2; if (f == null) continue; try { ISurface s = f.GetSurface() as ISurface; if (s != null && s.IsPlane()) r.Add(f); } catch { } }
            }
            return r;
        }

        // The Pick call that selects the face: Pick.Face when it is the only planar face with that normal, else Pick.Faces(...)[k]
        // (farthest along the normal first, as Pick.Faces orders them).
        static string FacePick(IModelDoc2 doc, IFace2 face, RoughReport r)
        {
            double[] fn = null; try { fn = face.Normal as double[]; } catch { }
            if (fn == null) return "(no Pick call: the face normal was not read)";
            List<KeyValuePair<double, IFace2>> same = new List<KeyValuePair<double, IFace2>>();
            foreach (IFace2 f in PlanarFaces(doc))
            {
                double[] n = f.Normal as double[]; if (n == null || n[0] * fn[0] + n[1] * fn[1] + n[2] * fn[2] < 1 - 1e-9) continue;
                ISurface s = f.GetSurface() as ISurface; double[] pp = s.PlaneParams as double[];
                same.Add(new KeyValuePair<double, IFace2>(pp[3] * fn[0] + pp[4] * fn[1] + pp[5] * fn[2], f));
            }
            same = same.OrderByDescending(x => x.Key).ToList();
            string nt = Ctx.N(fn[0]) + ", " + Ctx.N(fn[1]) + ", " + Ctx.N(fn[2]);
            if (same.Count == 1) return "Pick.Face(" + nt + ")";
            for (int i = 0; i < same.Count; i++) if (SameEntity(same[i].Value, face)) return "Pick.Faces(" + nt + ")[" + i + "]";
            return "(no Pick call: the face was not found among the part's planar faces)";
        }

        static bool SameEntity(object a, object b)
        {
            if (ReferenceEquals(a, b)) return true;
            try { if (Ctx.App != null) return Ctx.App.IsSame(a, b) == 1; } catch { }
            try
            {
                IFace2 fa = a as IFace2, fb = b as IFace2; if (fa == null || fb == null) return false;
                double[] ba = fa.GetBox() as double[], bb = fb.GetBox() as double[];
                for (int i = 0; i < 6; i++) if (Math.Abs(ba[i] - bb[i]) > 1e-9) return false;
                return Math.Abs(fa.GetArea() - fb.GetArea()) < 1e-12;
            }
            catch { return false; }
        }

        // ------------------------------------------------------------------------------------------------ (c) the end-point graph
        internal static List<RoughContour> Graph(List<RoughSeg> segs, out List<string> branches)
        {
            List<RoughContour> r = new List<RoughContour>(); branches = new List<string>();
            List<RoughSeg> edges = new List<RoughSeg>();
            foreach (RoughSeg g in segs)
            {
                if (g.Construction || g.Kind == "text" || g.Kind == "other") continue;
                if (g.Open) edges.Add(g);
                else if (g.Kind == "circle" || g.Kind == "ellipse" || g.Start != null)
                {
                    if (g.Kind == "ellipse" && g.Poly.Count == 0) continue;
                    RoughContour c = new RoughContour(); c.Closed = true; c.Segs.Add(g); c.Reversed.Add(false); c.Order = g.Order; r.Add(c);
                }
            }
            Dictionary<string, List<RoughSeg>> at = new Dictionary<string, List<RoughSeg>>(); Dictionary<string, RoughPoint> pt = new Dictionary<string, RoughPoint>();
            foreach (RoughSeg g in edges)
            {
                foreach (RoughPoint p in new RoughPoint[] { g.Start, g.End })
                {
                    List<RoughSeg> l; if (!at.TryGetValue(p.Id, out l)) at[p.Id] = l = new List<RoughSeg>(); l.Add(g); pt[p.Id] = p;
                }
            }
            foreach (KeyValuePair<string, List<RoughSeg>> kv in at)
                if (kv.Value.Count > 2) branches.Add("branch point " + kv.Key + ": " + string.Join(", ", kv.Value.Select(x => x.Id).ToArray()) + " meet there");
            HashSet<RoughSeg> used = new HashSet<RoughSeg>();
            // chains start at an end or a branch point, from the first segment in GetSketchSegments order (arcs before lines, P33) that touches one
            foreach (RoughSeg g in edges)
            {
                if (used.Contains(g)) continue;
                string node = at[g.Start.Id].Count != 2 ? g.Start.Id : at[g.End.Id].Count != 2 ? g.End.Id : null;
                if (node != null) r.Add(Walk(node, g, at, pt, used));
            }
            // what is left is loops, each started at its first segment, in that segment's own direction
            foreach (RoughSeg g in edges) if (!used.Contains(g)) r.Add(Walk(g.Start.Id, g, at, pt, used));
            r.Sort(delegate(RoughContour a, RoughContour b) { return a.Order.CompareTo(b.Order); });
            return r;
        }

        static RoughContour Walk(string node, RoughSeg first, Dictionary<string, List<RoughSeg>> at, Dictionary<string, RoughPoint> pt, HashSet<RoughSeg> used)
        {
            RoughContour c = new RoughContour(); c.First = pt[node]; c.Order = first.Order;
            string cur = node; RoughSeg g = first; int guard = 0;
            while (g != null && guard++ < 100000)
            {
                used.Add(g); bool rev = g.Start.Id != cur; c.Segs.Add(g); c.Reversed.Add(rev); c.Order = Math.Min(c.Order, g.Order);
                string next = rev ? g.Start.Id : g.End.Id;
                if (next == node) { c.Closed = true; break; }
                cur = next; RoughSeg n = null;
                if (at[cur].Count == 2) foreach (RoughSeg h in at[cur]) if (!used.Contains(h)) { n = h; break; }
                g = n;
            }
            if (c.Closed) { c.First = null; c.Last = null; } else c.Last = pt[cur];
            return c;
        }

        static void Defects(Rd d, RoughReport r, List<string> branches)
        {
            // ends: the end points of open chains
            List<RoughPoint> ends = new List<RoughPoint>(); Dictionary<string, RoughContour> chainOf = new Dictionary<string, RoughContour>();
            foreach (RoughContour c in r.Contours) if (!c.Closed && c.First != null) { ends.Add(c.First); ends.Add(c.Last); chainOf[c.First.Id] = c; chainOf[c.Last.Id] = c; }
            List<string> joined = new List<string>();
            for (int i = 0; i < ends.Count; i++) for (int j = i + 1; j < ends.Count; j++)
            {
                RoughPoint a = ends[i], b = ends[j]; if (a.Id == b.Id) continue;
                double dd = Hyp(a.X - b.X, a.Y - b.Y);
                if (dd < On) { joined.Add("ends that look joined but are not merged: " + a.Id + " and " + b.Id + " (" + Ctx.N(dd) + " mm apart)"); continue; }
                if (dd >= r.GapTol) continue;
                RoughGap gp = new RoughGap(); gp.Distance = dd;
                RoughContour ca, cb; chainOf.TryGetValue(a.Id, out ca); chainOf.TryGetValue(b.Id, out cb);
                // an open chain's own two ends: the last end first, as the chain runs (gap 0.6 mm: P6.2 .. P1.1)
                if (ca != null && ca == cb && ca.First.Id == a.Id) { gp.A = b; gp.B = a; } else { gp.A = a; gp.B = b; }
                r.Gaps.Add(gp);
            }
            r.Gaps.Sort(delegate(RoughGap a, RoughGap b) { return a.Distance.CompareTo(b.Distance); });
            foreach (RoughGap gp in r.Gaps) r.Defects.Add("gap " + Ctx.N(gp.Distance) + " mm: " + gp.A.Id + " .. " + gp.B.Id);
            r.Defects.AddRange(joined);
            r.Defects.AddRange(branches);

            List<RoughSeg> live = d.Segs.Where(x => !x.Construction && x.Poly.Count >= 2 && x.Kind != "text").ToList();
            // zero length and duplicates
            foreach (RoughSeg g in live) if (g.Open && g.Length < On) r.Defects.Add("zero-length: " + g.Id);
            for (int i = 0; i < live.Count; i++) for (int j = i + 1; j < live.Count; j++) if (Duplicate(live[i], live[j])) r.Defects.Add("duplicate: " + live[j].Id + " lies on " + live[i].Id);
            if (live.Count > 300) { r.Defects.Add("crossings and T-junctions not checked: " + live.Count + " segments (over 300)"); return; }
            // T-junctions: an end of one segment on the inside of another
            HashSet<string> tj = new HashSet<string>();
            foreach (RoughSeg a in live)
            {
                foreach (RoughPoint p in new RoughPoint[] { a.Start, a.End })
                {
                    if (p == null) continue;
                    foreach (RoughSeg b in live)
                    {
                        if (b == a || (b.Start != null && b.Start.Id == p.Id) || (b.End != null && b.End.Id == p.Id)) continue;
                        double[] foot; double dd = Closest(b, p.X, p.Y, out foot);
                        if (dd >= On || foot == null) continue;
                        if (b.Start != null && Hyp(foot[0] - b.Start.X, foot[1] - b.Start.Y) < On) continue;
                        if (b.End != null && Hyp(foot[0] - b.End.X, foot[1] - b.End.Y) < On) continue;
                        if (tj.Add(p.Id + "|" + b.Id)) r.Defects.Add("T-junction: " + p.Id + " (end of " + a.Id + ") lies on " + b.Id);
                    }
                }
            }
            // crossings: the insides of two segments meet
            for (int i = 0; i < live.Count; i++) for (int j = i + 1; j < live.Count; j++)
            {
                double[] x = Crossing(live[i], live[j]);
                if (x != null) r.Defects.Add("crossing: " + live[i].Id + " and " + live[j].Id + " at (" + Ctx.N(x[0]) + ", " + Ctx.N(x[1]) + ")");
            }
        }

        internal static bool Duplicate(RoughSeg a, RoughSeg b)
        {
            if (a.Kind != b.Kind || a.Kind == "spline" || a.Kind == "ellipse") return false;
            if (a.Kind == "circle") return Hyp(a.Center.X - b.Center.X, a.Center.Y - b.Center.Y) < On && Math.Abs(a.Radius - b.Radius) < On;
            if (a.Start == null || b.Start == null) return false;
            bool same = Hyp(a.Start.X - b.Start.X, a.Start.Y - b.Start.Y) < On && Hyp(a.End.X - b.End.X, a.End.Y - b.End.Y) < On;
            bool flip = Hyp(a.Start.X - b.End.X, a.Start.Y - b.End.Y) < On && Hyp(a.End.X - b.Start.X, a.End.Y - b.Start.Y) < On;
            if (!same && !flip) return false;
            if (a.Kind == "arc") return Hyp(a.Center.X - b.Center.X, a.Center.Y - b.Center.Y) < On && Math.Abs(a.Radius - b.Radius) < On && Hyp(a.Mid.X - b.Mid.X, a.Mid.Y - b.Mid.Y) < 1e-3;
            return true;
        }

        // The first point where the insides of two segments cross (not at an end of either), or null. Arcs and curves as polylines.
        static double[] Crossing(RoughSeg a, RoughSeg b)
        {
            for (int i = 0; i + 1 < a.Poly.Count; i++) for (int j = 0; j + 1 < b.Poly.Count; j++)
            {
                double[] x = SegSeg(a.Poly[i], a.Poly[i + 1], b.Poly[j], b.Poly[j + 1]); if (x == null) continue;
                bool atEnd = false;
                foreach (RoughPoint p in new RoughPoint[] { a.Start, a.End, b.Start, b.End }) if (p != null && Hyp(p.X - x[0], p.Y - x[1]) < 0.01) atEnd = true;
                if (!atEnd) return x;
            }
            return null;
        }

        static double[] SegSeg(double[] p, double[] p2, double[] q, double[] q2)
        {
            double rx = p2[0] - p[0], ry = p2[1] - p[1], sx = q2[0] - q[0], sy = q2[1] - q[1];
            double den = rx * sy - ry * sx; if (Math.Abs(den) < 1e-12) return null;
            double t = ((q[0] - p[0]) * sy - (q[1] - p[1]) * sx) / den, u = ((q[0] - p[0]) * ry - (q[1] - p[1]) * rx) / den;
            if (t < 0 || t > 1 || u < 0 || u > 1) return null;
            return new double[] { p[0] + t * rx, p[1] + t * ry };
        }

        // Distance from (x, y) to a segment of the user's sketch and the nearest point on it: exact for lines, arcs and circles.
        internal static double Closest(RoughSeg g, double x, double y, out double[] foot)
        {
            foot = null;
            if (g.Kind == "line") return ToSegment(x, y, new double[] { g.Start.X, g.Start.Y }, new double[] { g.End.X, g.End.Y }, out foot);
            if ((g.Kind == "arc" || g.Kind == "circle") && g.Center != null)
            {
                double a = Math.Atan2(y - g.Center.Y, x - g.Center.X), dc = Hyp(x - g.Center.X, y - g.Center.Y);
                bool inside = g.Kind == "circle";
                if (!inside)
                {
                    double a1 = Math.Atan2(g.Start.Y - g.Center.Y, g.Start.X - g.Center.X), sw = Sweep(a1, Math.Atan2(g.End.Y - g.Center.Y, g.End.X - g.Center.X), g.Ccw);
                    inside = g.Ccw ? InSpan(a1, sw, a) : InSpan(a1 - sw, sw, a);
                }
                if (inside) { foot = new double[] { g.Center.X + g.Radius * Math.Cos(a), g.Center.Y + g.Radius * Math.Sin(a) }; return Math.Abs(dc - g.Radius); }
                double d1 = Hyp(x - g.Start.X, y - g.Start.Y), d2 = Hyp(x - g.End.X, y - g.End.Y);
                foot = d1 <= d2 ? new double[] { g.Start.X, g.Start.Y } : new double[] { g.End.X, g.End.Y }; return Math.Min(d1, d2);
            }
            double best = double.MaxValue;
            for (int i = 0; i + 1 < g.Poly.Count; i++) { double[] f; double dd = ToSegment(x, y, g.Poly[i], g.Poly[i + 1], out f); if (dd < best) { best = dd; foot = f; } }
            return best;
        }

        // ------------------------------------------------------------------------------------------------ (d) the user's relations
        static void ReadRelations(Rd d, RoughReport r)
        {
            HashSet<string> own = new HashSet<string>(d.Pts.Keys); foreach (RoughSeg g in d.Segs) own.Add(g.Id);
            object[] rels = null; try { rels = d.S.RelationManager.GetRelations(0) as object[]; } catch { }
            if (rels != null) foreach (object ro in rels)
            {
                ISketchRelation x = ro as ISketchRelation; if (x == null) continue;
                object dd = null; try { dd = x.GetDisplayDimension(); } catch { }
                if (dd != null) continue;
                int t = -1; try { t = x.GetRelationType(); } catch { }
                object[] es = null; try { es = x.GetEntities() as object[]; } catch { }
                List<string> ids = new List<string>(), shown = new List<string>();
                if (es != null) foreach (object e in es)
                {
                    string id = SkRead.EntityId(e, own, d.F.Name); ids.Add(id);
                    shown.Add(id.StartsWith("model", StringComparison.Ordinal) ? External(d, r, e, id) : id);
                }
                if (ids.Count == 1 && (t == 4 || t == 5)) r.Rel.Add((t == 4 ? "H:" : "V:") + ids[0]);
                if (ids.Count == 2 && (t == 6 || t == 14 || t == 10)) { string k = (t == 6 ? "T:" : t == 14 ? "E:" : "C:"); r.Rel.Add(k + ids[0] + "|" + ids[1]); r.Rel.Add(k + ids[1] + "|" + ids[0]); }
                if (t == 11) r.Rel.Add("S:any");
                string line = SkRead.RelName(t) + " " + (shown.Count == 0 ? "" : shown[0]) + (shown.Count > 1 ? " to " + string.Join(", ", shown.Skip(1).ToArray()) : "");
                if (t == 4 || t == 5 || t == 9 || t == 25 || t == 26) line += " (inferred while drawing?)";
                r.Relations.Add(line);
            }
            IDisplayDimension ddim = null; try { ddim = d.F.GetFirstDisplayDimension() as IDisplayDimension; } catch { }
            int guard = 0;
            while (ddim != null && guard++ < 2000)
            {
                try
                {
                    IDimension dm = ddim.GetDimension2(0);
                    if (dm != null) { bool ang; double v = SkRead.DimValue(dm, ddim, out ang); r.Dimensions.Add(SkRead.ShortName(dm.FullName) + " = " + Ctx.N(v) + (ang ? " deg" : " mm")); }
                }
                catch { }
                try { ddim = d.F.GetNextDisplayDimension(ddim) as IDisplayDimension; } catch { ddim = null; }
            }
        }

        // An external entity of a relation (PROBES P14: a model edge or vertex comes back as a sketch segment or point of no sketch),
        // matched to the model edge or vertex that projects onto it.
        static string External(Rd d, RoughReport r, object e, string id)
        {
            ReadModel(d, r);
            ISketchSegment s = e as ISketchSegment; ISketchPoint p = e as ISketchPoint;
            try
            {
                if (e is IEdge || e is IVertex) { foreach (RoughPrim q in r.Prims) if (SameEntity(q.Ent, e)) return q.What + ", " + q.Pick; return id; }
                if (p != null)
                {
                    double x = p.X * 1000, y = p.Y * 1000;
                    foreach (RoughPrim q in r.Prims) if (q.Kind == 0 && Hyp(q.P[0] - x, q.P[1] - y) < 1e-3) return q.What + ", " + q.Pick;
                    return id + " at sketch (" + Ctx.N(x) + ", " + Ctx.N(y) + ")";
                }
                if (s != null && s.GetType() == 0)
                {
                    ISketchLine l = (ISketchLine)s; ISketchPoint a = (ISketchPoint)l.GetStartPoint2(), b = (ISketchPoint)l.GetEndPoint2();
                    double ax = a.X * 1000, ay = a.Y * 1000, bx = b.X * 1000, by = b.Y * 1000;
                    RoughPrim best = null;
                    foreach (RoughPrim q in r.Prims)
                    {
                        if (q.Kind != 1) continue;
                        bool m = (Hyp(q.P[0] - ax, q.P[1] - ay) < 1e-3 && Hyp(q.Q[0] - bx, q.Q[1] - by) < 1e-3) || (Hyp(q.P[0] - bx, q.P[1] - by) < 1e-3 && Hyp(q.Q[0] - ax, q.Q[1] - ay) < 1e-3);
                        if (m && (best == null || q.Depth < best.Depth)) best = q;
                    }
                    if (best != null) return best.What + ", " + best.Pick;
                    return id + " at sketch (" + Ctx.N(ax) + ", " + Ctx.N(ay) + ") to (" + Ctx.N(bx) + ", " + Ctx.N(by) + ")";
                }
                if (s != null && s.GetType() == 1)
                {
                    ISketchArc a = (ISketchArc)s; ISketchPoint c = (ISketchPoint)a.GetCenterPoint2(); double cx = c.X * 1000, cy = c.Y * 1000, rad = a.GetRadius() * 1000;
                    foreach (RoughPrim q in r.Prims) if (q.Kind == 2 && Hyp(q.C[0] - cx, q.C[1] - cy) < 1e-3 && Math.Abs(q.R - rad) < 1e-3) return q.What + ", " + q.Pick;
                    return id + " about sketch (" + Ctx.N(cx) + ", " + Ctx.N(cy) + ") radius " + Ctx.N(rad);
                }
            }
            catch { }
            return id;
        }

        // ------------------------------------------------------------------------------------------------ the model seen along the normal
        static void ReadModel(Rd d, RoughReport r)
        {
            if (r.ModelRead || d.Xf == null || d.Doc == null) return;
            r.ModelRead = true;
            ReadModelOnce(d, r);
        }

        static void ReadModelOnce(Rd d, RoughReport r)
        {
            IPartDoc part = d.Doc as IPartDoc; if (part == null) return;
            Stopwatch w = Stopwatch.StartNew(); int total = 0, read = 0, skipped = 0;
            object[] bodies = null; try { bodies = part.GetBodies2(0, true) as object[]; } catch { }
            if (bodies == null) return;
            double[] nrm = d.Xf.Axis(2);
            foreach (object bo in bodies)
            {
                IBody2 b = bo as IBody2; if (b == null) continue;
                object[] vs = null; try { vs = b.GetVertices() as object[]; } catch { }
                if (vs != null) foreach (object vo in vs)
                {
                    if (w.ElapsedMilliseconds > Budget) break;
                    try
                    {
                        double[] p = ((IVertex)vo).GetPoint() as double[]; if (p == null) continue;
                        double[] m = { p[0] * 1000, p[1] * 1000, p[2] * 1000 }, s = d.Xf.FromModel(m[0], m[1], m[2]);
                        RoughPrim q = new RoughPrim(); q.Kind = 0; q.P = new double[] { s[0], s[1] }; q.Depth = Math.Abs(s[2]); q.Ent = vo; q.At = m; r.Prims.Add(q);
                    }
                    catch { }
                }
                object[] es = null; try { es = b.GetEdges() as object[]; } catch { }
                if (es == null) continue;
                total += es.Length;
                foreach (object eo in es)
                {
                    if (w.ElapsedMilliseconds > Budget) break;
                    read++;
                    try
                    {
                        IEdge e = eo as IEdge; if (e == null) continue;
                        ICurve c = e.GetCurve() as ICurve; IVertex va = e.GetStartVertex() as IVertex, vb = e.GetEndVertex() as IVertex;
                        double[] A = va == null ? null : Mm(va.GetPoint() as double[]), B = vb == null ? null : Mm(vb.GetPoint() as double[]);
                        if (c != null && c.IsLine() && A != null && B != null)
                        {
                            double[] sa = d.Xf.FromModel(A[0], A[1], A[2]), sb = d.Xf.FromModel(B[0], B[1], B[2]);
                            if (Hyp(sa[0] - sb[0], sa[1] - sb[1]) < 1e-6) continue;   // seen end-on: its vertices stand for it
                            RoughPrim q = new RoughPrim(); q.Kind = 1; q.P = new double[] { sa[0], sa[1] }; q.Q = new double[] { sb[0], sb[1] };
                            q.Depth = Math.Min(Math.Abs(sa[2]), Math.Abs(sb[2])); q.Ent = e; q.At = new double[] { (A[0] + B[0]) / 2, (A[1] + B[1]) / 2, (A[2] + B[2]) / 2 }; r.Prims.Add(q);
                        }
                        else if (c != null && c.IsCircle())
                        {
                            double[] cp = c.CircleParams as double[]; double[] ax = { cp[3], cp[4], cp[5] };
                            double along = Math.Abs(ax[0] * nrm[0] + ax[1] * nrm[1] + ax[2] * nrm[2]);
                            // axis in the sketch plane (a hole or fillet across the normal): seen edge-on, a straight segment (P34)
                            if (along < 1e-6) { if (!EdgeOn(d, r, e, c, A, B, cp, ax, nrm)) skipped++; continue; }
                            if (along < 1 - 1e-6) { skipped++; continue; }
                            double[] cm = { cp[0] * 1000, cp[1] * 1000, cp[2] * 1000 }, cs = d.Xf.FromModel(cm[0], cm[1], cm[2]);
                            RoughPrim q = new RoughPrim(); q.Kind = 2; q.C = new double[] { cs[0], cs[1] }; q.R = cp[6] * 1000; q.Depth = Math.Abs(cs[2]); q.Ent = e;
                            double[] on = PointOnEdge(e, c, A, B, cm, ax, q.R);
                            q.Full = A == null || B == null || Hyp3(A, B) < 1e-6;
                            if (!q.Full)
                            {
                                double[] s1 = d.Xf.FromModel(A[0], A[1], A[2]), s2 = d.Xf.FromModel(B[0], B[1], B[2]);
                                double a1 = Math.Atan2(s1[1] - cs[1], s1[0] - cs[0]), a2 = Math.Atan2(s2[1] - cs[1], s2[0] - cs[0]), sw = Norm(a2 - a1);
                                if (on != null) { double[] sm = d.Xf.FromModel(on[0], on[1], on[2]); double am = Math.Atan2(sm[1] - cs[1], sm[0] - cs[0]); if (Norm(am - a1) < sw) { q.A0 = a1; q.Sweep = sw; } else { q.A0 = a2; q.Sweep = 2 * Math.PI - sw; } }
                                else { q.A0 = a1; q.Sweep = sw <= Math.PI ? sw : 2 * Math.PI - sw; if (sw > Math.PI) q.A0 = a2; }
                            }
                            q.At = on ?? A; r.Prims.Add(q);
                        }
                        else skipped++;
                    }
                    catch { skipped++; }
                }
            }
            if (w.ElapsedMilliseconds > Budget) r.Unread.Add("model edges: " + read + " of " + total + " read in " + (Budget / 1000) + " s; the rest were not checked for (d) and (e)");
            if (skipped > 0) r.Unread.Add("model edges: " + skipped + " curved edge(s) not seen as a line or a circle along the normal were not checked");
        }

        // A model point (mm) on the edge, away from its ends where possible: the curve at its middle parameter, else the point of the
        // edge nearest the middle of its ends, else a point of a whole circle.
        static double[] PointOnEdge(IEdge e, ICurve c, double[] A, double[] B, double[] centre, double[] axis, double rad)
        {
            try
            {
                object cpd = Late(e, "GetCurveParams3", false);
                object u0 = Late(cpd, "UMinValue", true), u1 = Late(cpd, "UMaxValue", true);
                if (u0 is double && u1 is double)
                {
                    double[] p = Late(c, "Evaluate2", false, ((double)u0 + (double)u1) / 2, 0) as double[];
                    if (p != null && p.Length >= 3) return new double[] { p[0] * 1000, p[1] * 1000, p[2] * 1000 };
                }
            }
            catch { }
            if (A != null && B != null && Hyp3(A, B) > 1e-6)
            {
                double[] p = Late(e, "GetClosestPointOn", false, (A[0] + B[0]) / 2000, (A[1] + B[1]) / 2000, (A[2] + B[2]) / 2000) as double[];
                if (p != null && p.Length >= 3) return new double[] { p[0] * 1000, p[1] * 1000, p[2] * 1000 };
                return null;
            }
            double[] t = Math.Abs(axis[0]) < 0.9 ? new double[] { 1, 0, 0 } : new double[] { 0, 1, 0 };
            double[] u = { axis[1] * t[2] - axis[2] * t[1], axis[2] * t[0] - axis[0] * t[2], axis[0] * t[1] - axis[1] * t[0] };
            double l = Math.Sqrt(u[0] * u[0] + u[1] * u[1] + u[2] * u[2]);
            return new double[] { centre[0] + rad * u[0] / l, centre[1] + rad * u[1] / l, centre[2] + rad * u[2] / l };
        }

        // A circular edge whose axis lies in the sketch plane is seen edge-on along the normal: the straight segment centre + R sin(t) w,
        // w = axis x normal, over the sine's range on the edge's span (PROBES P34: 96 hole rims; P33: 2 fillet edges). False when it
        // cannot be placed (a partial arc with no point found on it); the caller then counts it as not checked.
        static bool EdgeOn(Rd d, RoughReport r, IEdge e, ICurve c, double[] A, double[] B, double[] cp, double[] ax, double[] n)
        {
            double R = cp[6] * 1000; double[] cm = { cp[0] * 1000, cp[1] * 1000, cp[2] * 1000 };
            double[] w = { ax[1] * n[2] - ax[2] * n[1], ax[2] * n[0] - ax[0] * n[2], ax[0] * n[1] - ax[1] * n[0] };
            double wl = Math.Sqrt(w[0] * w[0] + w[1] * w[1] + w[2] * w[2]); if (wl < 1e-9 || R < 1e-9) return false;
            w = new double[] { w[0] / wl, w[1] / wl, w[2] / wl };
            bool full = A == null || B == null || Hyp3(A, B) < 1e-6;
            double[] on = PointOnEdge(e, c, A, B, cm, ax, R);
            double lo = -1, hi = 1;
            if (!full)
            {
                if (on == null) return false;
                double ta = Ang(A, cm, n, w), tb = Ang(B, cm, n, w), tm = Ang(on, cm, n, w), t0 = ta, sw = Norm(tb - ta);
                if (Norm(tm - ta) > sw) { t0 = tb; sw = 2 * Math.PI - sw; }
                lo = Math.Min(Math.Sin(t0), Math.Sin(t0 + sw)); hi = Math.Max(Math.Sin(t0), Math.Sin(t0 + sw));
                if (InSpan(t0, sw, Math.PI / 2)) hi = 1;
                if (InSpan(t0, sw, 3 * Math.PI / 2)) lo = -1;
            }
            double[] sp = d.Xf.FromModel(cm[0] + R * lo * w[0], cm[1] + R * lo * w[1], cm[2] + R * lo * w[2]);
            double[] sq = d.Xf.FromModel(cm[0] + R * hi * w[0], cm[1] + R * hi * w[1], cm[2] + R * hi * w[2]), sc = d.Xf.FromModel(cm[0], cm[1], cm[2]);
            if (Hyp(sp[0] - sq[0], sp[1] - sq[1]) < 1e-6) return false;
            RoughPrim q = new RoughPrim(); q.Kind = 1; q.EdgeOn = true; q.Full = full; q.R = R; q.Depth = Math.Abs(sc[2]); q.Ent = e;
            q.P = new double[] { sp[0], sp[1] }; q.Q = new double[] { sq[0], sq[1] }; q.At = on ?? A; r.Prims.Add(q);
            return true;
        }
        // the angle of model point m (mm) about the centre cm, from the normal n towards w
        static double Ang(double[] m, double[] cm, double[] n, double[] w)
        {
            double x = m[0] - cm[0], y = m[1] - cm[1], z = m[2] - cm[2];
            return Math.Atan2(x * w[0] + y * w[1] + z * w[2], x * n[0] + y * n[1] + z * n[2]);
        }

        internal static string PrimText(RoughPrim q)
        {
            string owner = "";
            try
            {
                IEdge e = q.Ent as IEdge;
                if (e != null) { object[] fs = e.GetTwoAdjacentFaces2() as object[]; if (fs != null) foreach (object fo in fs) { IFace2 f = fo as IFace2; IFeature ft = f == null ? null : f.GetFeature() as IFeature; if (ft != null) { owner = " of " + ft.Name; break; } } }
            }
            catch { }
            if (q.Kind == 0) return "vertex " + P3(q.At);
            if (q.EdgeOn) return (q.Full ? "circle edge D" + Ctx.N(2 * q.R) : "arc edge R" + Ctx.N(q.R)) + owner + ", seen edge-on";
            if (q.Kind == 1)
            {
                IEdge e = q.Ent as IEdge; double[] A = null, B = null;
                try { A = Mm(((IVertex)e.GetStartVertex()).GetPoint() as double[]); B = Mm(((IVertex)e.GetEndVertex()).GetPoint() as double[]); } catch { }
                return "line edge " + (A == null ? "?" : P3(A)) + " to " + (B == null ? "?" : P3(B)) + owner;
            }
            return (q.Full ? "circle edge D" + Ctx.N(2 * q.R) : "arc edge R" + Ctx.N(q.R)) + owner;
        }

        // ------------------------------------------------------------------------------------------------ (e) observations
        static void Observe(Rd d, RoughReport r)
        {
            List<RoughSeg> live = d.Segs.Where(x => !x.Construction && x.Kind != "text").ToList();
            string sx = d.Xf == null ? "sketch x" : "sketch x, model " + SkXf.AxisName(d.Xf.Axis(0)), sy = d.Xf == null ? "sketch y" : "sketch y, model " + SkXf.AxisName(d.Xf.Axis(1));
            // lines near horizontal or vertical
            foreach (RoughSeg g in live)
            {
                if (g.Kind != "line" || g.Length < 1e-3) continue;
                double ang = Math.Abs(Math.Atan2(g.End.Y - g.Start.Y, g.End.X - g.Start.X) * 180 / Math.PI);
                double offH = Math.Min(ang, 180 - ang), offV = Math.Abs(90 - ang);
                if (offH <= 3)
                {
                    if (offH > 1e-4) r.Observations.Add(g.Id + " is " + Ctx.N(offH) + " deg off horizontal (" + sx + "): horizontal?");
                    else if (!r.Rel.Contains("H:" + g.Id)) r.Observations.Add(g.Id + " lies horizontal (" + sx + ") with no horizontal relation");
                }
                else if (offV <= 3)
                {
                    if (offV > 1e-4) r.Observations.Add(g.Id + " is " + Ctx.N(offV) + " deg off vertical (" + sy + "): vertical?");
                    else if (!r.Rel.Contains("V:" + g.Id)) r.Observations.Add(g.Id + " lies vertical (" + sy + ") with no vertical relation");
                }
            }
            // lengths and radii within 3 %
            int same = 0;
            List<RoughSeg> lines = live.Where(x => x.Kind == "line" && x.Length >= 1e-3).ToList(), round = live.Where(x => (x.Kind == "arc" || x.Kind == "circle") && x.Radius > 0).ToList();
            for (int pass = 0; pass < 2; pass++)
            {
                List<RoughSeg> l = pass == 0 ? lines : round; string what = pass == 0 ? "long" : "radius";
                for (int i = 0; i < l.Count; i++) for (int j = i + 1; j < l.Count; j++)
                {
                    double a = pass == 0 ? l[i].Length : l[i].Radius, b = pass == 0 ? l[j].Length : l[j].Radius, rel = Math.Abs(a - b) / Math.Max(a, b);
                    if (rel > 0.03 || same >= 8) continue;
                    if (rel > 1e-6) { r.Observations.Add(l[i].Id + " (" + Ctx.N(a) + " mm) and " + l[j].Id + " (" + Ctx.N(b) + " mm" + (pass == 0 ? "" : " radius") + ") differ by " + Ctx.N(rel * 100) + " %: equal?"); same++; }
                    else if (!r.Rel.Contains("E:" + l[i].Id + "|" + l[j].Id)) { r.Observations.Add(l[i].Id + " and " + l[j].Id + " are both " + Ctx.N(a) + " mm " + what + " with no equal relation"); same++; }
                }
            }
            // ends near model edges and vertices, seen along the normal
            HashSet<string> seen = new HashSet<string>();
            foreach (RoughSeg g in live)
            {
                foreach (RoughPoint p in new RoughPoint[] { g.Start, g.End })
                {
                    if (p == null || !seen.Add(p.Id) || r.Prims.Count == 0) continue;
                    double dist; double[] foot; RoughPrim q = r.Nearest(p.X, p.Y, out dist, out foot);
                    if (q == null || dist >= r.NearTol) continue;
                    RoughNear nr = new RoughNear(); nr.Point = p; nr.Distance = dist; nr.Vertex = q.Kind == 0; nr.What = q.What; nr.Pick = q.Pick; nr.Target = foot; r.Near.Add(nr);
                    if (dist >= On) r.Observations.Add(p.Id + " " + p.ModelText + " is " + Ctx.N(dist) + " mm from " + q.What + " seen along the sketch normal: on it? " + q.Pick);
                    else r.Observations.Add(p.Id + " " + p.ModelText + " lies on " + q.What + " seen along the sketch normal: " + q.Pick);
                }
            }
            // joins near tangent, or two lines nearly in line
            Dictionary<string, List<RoughSeg>> at = new Dictionary<string, List<RoughSeg>>();
            foreach (RoughSeg g in live) if (g.Open) foreach (RoughPoint p in new RoughPoint[] { g.Start, g.End }) { List<RoughSeg> l; if (!at.TryGetValue(p.Id, out l)) at[p.Id] = l = new List<RoughSeg>(); l.Add(g); }
            foreach (KeyValuePair<string, List<RoughSeg>> kv in at)
            {
                if (kv.Value.Count != 2) continue;
                RoughSeg a = kv.Value[0], b = kv.Value[1]; double[] u = Away(a, kv.Key), v = Away(b, kv.Key); if (u == null || v == null) continue;
                double dev = Math.Acos(Math.Max(-1, Math.Min(1, -(u[0] * v[0] + u[1] * v[1])))) * 180 / Math.PI;
                if (dev > 5) continue;
                bool lines2 = a.Kind == "line" && b.Kind == "line";
                if (lines2) r.Observations.Add(a.Id + " and " + b.Id + " meet at " + kv.Key + (dev > 1e-4 ? " " + Ctx.N(dev) + " deg from straight" : " in line") + ": one line?");
                else if (dev > 1e-4) r.Observations.Add(a.Id + " and " + b.Id + " meet at " + kv.Key + " " + Ctx.N(dev) + " deg off tangent: tangent?");
                else if (!r.Rel.Contains("T:" + a.Id + "|" + b.Id)) r.Observations.Add(a.Id + " and " + b.Id + " meet tangent at " + kv.Key + " with no tangent relation");
            }
            Symmetry(d, r, live);
            // near-concentric arcs, and centres near the origin
            double tolS = Math.Max(0.5, 0.01 * r.Size);
            double[] o0 = d.Xf == null ? new double[] { 0, 0, 0 } : d.Xf.FromModel(0, 0, 0);
            for (int i = 0; i < round.Count; i++)
            {
                double dc = Hyp(round[i].Center.X - o0[0], round[i].Center.Y - o0[1]);
                if (dc >= On && dc <= tolS) r.Observations.Add(round[i].Id + " centre " + round[i].Center.Id + " is " + Ctx.N(dc) + " mm from the origin: on it?");
                for (int j = i + 1; j < round.Count; j++)
                {
                    if (round[i].Center.Id == round[j].Center.Id) continue;
                    double dd = Hyp(round[i].Center.X - round[j].Center.X, round[i].Center.Y - round[j].Center.Y);
                    if (dd >= On && dd <= tolS) r.Observations.Add(round[i].Id + " and " + round[j].Id + " centres are " + Ctx.N(dd) + " mm apart: concentric?");
                    else if (dd < On && !r.Rel.Contains("C:" + round[i].Id + "|" + round[j].Id)) r.Observations.Add(round[i].Id + " and " + round[j].Id + " share a centre position but not a centre point: concentric?");
                }
            }
            // values near a parameter
            List<KeyValuePair<string, double>> globals = Globals(d.Doc); int near = 0;
            if (globals.Count > 0)
            {
                foreach (RoughSeg g in live)
                {
                    List<KeyValuePair<string, double>> vals = new List<KeyValuePair<string, double>>();
                    if (g.Kind == "line" && g.Length >= 1e-3) vals.Add(new KeyValuePair<string, double>("", g.Length));
                    if (g.Kind == "arc" || g.Kind == "circle") { vals.Add(new KeyValuePair<string, double>(" radius", g.Radius)); if (g.Kind == "circle") vals.Add(new KeyValuePair<string, double>(" diameter", 2 * g.Radius)); }
                    foreach (KeyValuePair<string, double> v in vals)
                        foreach (KeyValuePair<string, double> p in globals)
                        {
                            double dv = Math.Abs(v.Value - p.Value); if (dv > 0.2 || p.Value <= 0 || near >= 10) continue;
                            r.Observations.Add(g.Id + v.Key + " " + Ctx.N(v.Value) + " mm " + (dv > 1e-6 ? "is " + Ctx.N(dv) + " mm from" : "is the value of") + " parameter " + p.Key + " = " + Ctx.N(p.Value) + (dv > 1e-6 ? ": that value?" : ""));
                            near++;
                        }
                }
            }
        }

        // The direction leaving a segment at its end point node (sketch mm, unit), or null.
        static double[] Away(RoughSeg g, string node)
        {
            bool atStart = g.Start != null && g.Start.Id == node; double[] v = null;
            if (g.Kind == "line") v = atStart ? new double[] { g.End.X - g.Start.X, g.End.Y - g.Start.Y } : new double[] { g.Start.X - g.End.X, g.Start.Y - g.End.Y };
            else if (g.Kind == "arc")
            {
                RoughPoint p = atStart ? g.Start : g.End; double rx = p.X - g.Center.X, ry = p.Y - g.Center.Y;
                double[] travel = g.Ccw ? new double[] { -ry, rx } : new double[] { ry, -rx };
                v = atStart ? travel : new double[] { -travel[0], -travel[1] };
            }
            else if (g.Poly.Count >= 2)
            {
                int n = g.Poly.Count;
                v = atStart ? new double[] { g.Poly[1][0] - g.Poly[0][0], g.Poly[1][1] - g.Poly[0][1] } : new double[] { g.Poly[n - 2][0] - g.Poly[n - 1][0], g.Poly[n - 2][1] - g.Poly[n - 1][1] };
            }
            if (v == null) return null; double l = Hyp(v[0], v[1]); if (l < 1e-12) return null;
            return new double[] { v[0] / l, v[1] / l };
        }

        // Near-symmetry of the end points and centres about the origin's axes and the part's mid planes (those that cut the sketch plane square).
        static void Symmetry(Rd d, RoughReport r, List<RoughSeg> live)
        {
            if (d.Xf == null) return;
            List<double[]> pts = new List<double[]>(); HashSet<string> ids = new HashSet<string>();
            foreach (RoughSeg g in live) foreach (RoughPoint p in new RoughPoint[] { g.Start, g.End, g.Center }) if (p != null && p.Id != "" && ids.Add(p.Id)) pts.Add(new double[] { p.X, p.Y });
            if (pts.Count < 2) return;
            double tol = Math.Max(0.5, 0.01 * r.Size);
            double[] o = d.Xf.FromModel(0, 0, 0);
            List<object[]> axes = new List<object[]>();   // {vertical?, position, name}
            axes.Add(new object[] { true, o[0], "the vertical through the origin (model " + SkXf.AxisName(d.Xf.Axis(1)) + ")" });
            axes.Add(new object[] { false, o[1], "the horizontal through the origin (model " + SkXf.AxisName(d.Xf.Axis(0)) + ")" });
            double[] box = PartBox(d.Doc);
            if (box != null)
            {
                double[] cm = { (box[0] + box[3]) / 2, (box[1] + box[4]) / 2, (box[2] + box[5]) / 2 }, cs = d.Xf.FromModel(cm[0], cm[1], cm[2]);
                string[] nm = { "X", "Y", "Z" };
                for (int k = 0; k < 3; k++)
                {
                    double ax = d.Xf.Axis(0)[k], ay = d.Xf.Axis(1)[k];
                    if (Math.Abs(ax) > 1 - 1e-6 && Math.Abs(cs[0] - o[0]) > 1e-6) axes.Add(new object[] { true, cs[0], "the part's mid plane across model " + nm[k] + " (" + nm[k].ToLowerInvariant() + " = " + Ctx.N(cm[k]) + ")" });
                    if (Math.Abs(ay) > 1 - 1e-6 && Math.Abs(cs[1] - o[1]) > 1e-6) axes.Add(new object[] { false, cs[1], "the part's mid plane across model " + nm[k] + " (" + nm[k].ToLowerInvariant() + " = " + Ctx.N(cm[k]) + ")" });
                }
            }
            foreach (object[] a in axes)
            {
                bool vert = (bool)a[0]; double c = (double)a[1]; double miss = 0; int off = 0;
                foreach (double[] p in pts)
                {
                    double rx = vert ? 2 * c - p[0] : p[0], ry = vert ? p[1] : 2 * c - p[1];
                    if ((vert ? Math.Abs(p[0] - c) : Math.Abs(p[1] - c)) > tol) off++;
                    double best = double.MaxValue; foreach (double[] q in pts) best = Math.Min(best, Hyp(q[0] - rx, q[1] - ry));
                    miss = Math.Max(miss, best); if (miss > tol) break;
                }
                if (miss > tol || off < 2) continue;
                r.Observations.Add((miss > On ? "nearly symmetric about " + a[2] + ", largest miss " + Ctx.N(miss) + " mm: symmetric?" : "symmetric about " + a[2] + " as drawn" + (r.Rel.Contains("S:any") ? "" : ", with no symmetric relation")));
            }
        }

        static double[] PartBox(IModelDoc2 doc)
        {
            IPartDoc part = doc as IPartDoc; if (part == null) return null;
            object[] bodies = null; try { bodies = part.GetBodies2(0, true) as object[]; } catch { }
            if (bodies == null || bodies.Length == 0) return null;
            double[] r = { double.MaxValue, double.MaxValue, double.MaxValue, double.MinValue, double.MinValue, double.MinValue };
            foreach (object bo in bodies)
            {
                double[] b = null; try { b = ((IBody2)bo).GetBodyBox() as double[]; } catch { }
                if (b == null) continue; for (int i = 0; i < 3; i++) { r[i] = Math.Min(r[i], b[i] * 1000); r[i + 3] = Math.Max(r[i + 3], b[i + 3] * 1000); }
            }
            return r[0] > r[3] ? null : r;
        }

        // Global variables with their values (document units).
        static List<KeyValuePair<string, double>> Globals(IModelDoc2 doc)
        {
            List<KeyValuePair<string, double>> r = new List<KeyValuePair<string, double>>(); if (doc == null) return r;
            IEquationMgr em = null; try { em = doc.GetEquationMgr() as IEquationMgr; } catch { }
            if (em == null) return r;
            int n = 0; try { n = em.GetCount(); } catch { }
            for (int i = 0; i < n; i++)
            {
                bool gv = false; try { gv = em.get_GlobalVariable(i); } catch { }
                if (!gv) continue;
                string q = null; try { q = em.get_Equation(i); } catch { }
                string lhs, rhs; if (q == null || !Par.SplitEquation(q, out lhs, out rhs)) continue;
                double v = double.NaN; try { v = em.get_Value(i); } catch { }
                if (!double.IsNaN(v)) r.Add(new KeyValuePair<string, double>(lhs.Trim().Trim('"'), v));
            }
            return r;
        }

        // ------------------------------------------------------------------------------------------------ (f) curves, text, blocks
        static void CurvesOf(Rd d, RoughReport r)
        {
            foreach (RoughSeg g in d.Segs)
            {
                if (g.Kind == "spline")
                    r.Curves.Add("spline " + g.Id + (g.Construction ? " (construction)" : "") + ", " + g.Fit.Count + " fit points: " + string.Join(", ", g.Fit.Select(p => p.ToString() + " " + p.ModelText).ToArray()) + "; adopted as lines and arcs through them, and listed (M7)");
                else if (g.Kind == "ellipse" && g.Fit.Count == 3)
                    r.Curves.Add((g.Open ? "elliptical arc " : "ellipse ") + g.Id + ": centre " + g.Fit[0] + " " + g.Fit[0].ModelText + ", major point " + g.Fit[1] + ", minor point " + g.Fit[2] +
                        (g.Open ? ", from " + g.Start + " to " + g.End : "") + "; adopted as lines along it, and listed (M7)");
                else if (g.Kind == "parabola") r.Curves.Add("parabola " + g.Id + (g.Start != null ? " from " + g.Start + " to " + g.End : "") + "; adopted as a line, and listed");
                else if (g.Kind == "text") r.Curves.Add("text " + g.Id + ": listed, never adopted");
            }
            int texts = 0; try { object[] ts = d.S.GetSketchTextSegments() as object[]; if (ts != null) texts = ts.Length; } catch { }
            if (texts > 0 && !d.Segs.Any(x => x.Kind == "text")) r.Curves.Add(texts + " text segment(s): listed, never adopted");
            int blocks = 0; try { blocks = d.S.GetSketchBlockInstanceCount(); } catch { }
            if (blocks > 0) r.Curves.Add(blocks + " sketch block instance(s): listed, never adopted");
        }

        // ------------------------------------------------------------------------------------------------ (g) size, centroid, overlaps
        static void SizeOf(RoughReport r)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue, sx = 0, sy = 0, sl = 0;
            foreach (RoughSeg g in r.Segments)
            {
                if (g.Construction || g.Kind == "text") continue;
                for (int i = 0; i < g.Poly.Count; i++)
                {
                    double[] p = g.Poly[i]; x0 = Math.Min(x0, p[0]); y0 = Math.Min(y0, p[1]); x1 = Math.Max(x1, p[0]); y1 = Math.Max(y1, p[1]);
                    if (i == 0) continue; double[] q = g.Poly[i - 1]; double l = Hyp(p[0] - q[0], p[1] - q[1]); sx += l * (p[0] + q[0]) / 2; sy += l * (p[1] + q[1]) / 2; sl += l;
                }
            }
            if (x0 > x1) { foreach (RoughPoint p in r.Points.Values) { x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); } }
            if (x0 > x1) { r.SizeText = "size: the sketch is empty"; return; }
            r.Box = new double[] { x0, y0, x1, y1 }; r.Width = x1 - x0; r.Height = y1 - y0; r.Size = Math.Max(r.Width, r.Height);
            r.Centroid = sl > 0 ? new double[] { sx / sl, sy / sl } : new double[] { (x0 + x1) / 2, (y0 + y1) / 2 };
            r.CentroidModel = r.Xf == null ? new double[3] : r.Xf.ToModel(r.Centroid[0], r.Centroid[1]);
        }

        static void Overlaps(Rd d, RoughReport r)
        {
            if (r.Box == null) return;
            string size = "size " + Ctx.N(r.Width) + " x " + Ctx.N(r.Height) + " mm (sketch x by y), box (" + Ctx.N(r.Box[0]) + ", " + Ctx.N(r.Box[1]) + ") to (" + Ctx.N(r.Box[2]) + ", " + Ctx.N(r.Box[3]) +
                "); centroid (" + Ctx.N(r.Centroid[0]) + ", " + Ctx.N(r.Centroid[1]) + ") model " + P3(r.CentroidModel);
            if (d.Xf == null || d.Doc == null) { r.SizeText = size + "."; return; }
            Stopwatch w = Stopwatch.StartNew(); bool cut = false;
            IFeature f = null; try { f = d.Doc.FirstFeature() as IFeature; } catch { }
            int guard = 0;
            while (f != null && guard++ < 5000)
            {
                if (w.ElapsedMilliseconds > Budget) { cut = true; break; }
                try
                {
                    object[] fs = f.GetFaces() as object[];
                    if (fs != null && fs.Length > 0)
                    {
                        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
                        foreach (object fo in fs)
                        {
                            double[] b = ((IFace2)fo).GetBox() as double[]; if (b == null) continue;
                            for (int c = 0; c < 8; c++)
                            {
                                double[] s = d.Xf.FromModel(b[(c & 1) == 0 ? 0 : 3] * 1000, b[(c & 2) == 0 ? 1 : 4] * 1000, b[(c & 4) == 0 ? 2 : 5] * 1000);
                                x0 = Math.Min(x0, s[0]); y0 = Math.Min(y0, s[1]); x1 = Math.Max(x1, s[0]); y1 = Math.Max(y1, s[1]);
                            }
                        }
                        if (x0 <= r.Box[2] + 1e-6 && x1 >= r.Box[0] - 1e-6 && y0 <= r.Box[3] + 1e-6 && y1 >= r.Box[1] - 1e-6) r.Overlaps.Add(f.Name);
                    }
                }
                catch { }
                try { f = f.GetNextFeature() as IFeature; } catch { f = null; }
            }
            r.SizeText = size + "; overlaps the projected boxes of " + (r.Overlaps.Count == 0 ? "no feature" : string.Join(", ", r.Overlaps.Select(x => "'" + x + "'").ToArray())) + (cut ? " (stopped after " + (Budget / 1000) + " s)" : "") + ".";
        }

        // ------------------------------------------------------------------------------------------------ the fingerprint
        static string Print(Rd d)
        {
            List<string> parts = new List<string>();
            foreach (RoughSeg g in d.Segs) parts.Add("S " + g.Id + " " + g.Kind + (g.Construction ? " c" : "") + Fp(g.Start) + Fp(g.End) + Fp(g.Center) + " r" + F4(g.Radius));
            foreach (RoughPoint p in d.Pts.Values) parts.Add("P " + p.Id + " " + F4(p.X) + " " + F4(p.Y));
            try
            {
                object[] rels = d.S.RelationManager.GetRelations(0) as object[];
                if (rels != null) foreach (object ro in rels) { ISketchRelation x = ro as ISketchRelation; if (x == null) continue; object dd = null; try { dd = x.GetDisplayDimension(); } catch { } if (dd == null) parts.Add("R " + SkRead.RelKey(x)); }
            }
            catch { }
            if (d.F != null)
            {
                IDisplayDimension ddim = null; try { ddim = d.F.GetFirstDisplayDimension() as IDisplayDimension; } catch { }
                int guard = 0;
                while (ddim != null && guard++ < 2000)
                {
                    try { IDimension dm = ddim.GetDimension2(0); if (dm != null) { bool ang; string nm = dm.FullName ?? ""; int at = nm.IndexOf('@'); parts.Add("D " + (at > 0 ? nm.Substring(0, at) : nm) + " " + F4(SkRead.DimValue(dm, ddim, out ang))); } } catch { }
                    try { ddim = d.F.GetNextDisplayDimension(ddim) as IDisplayDimension; } catch { ddim = null; }
                }
            }
            parts.Sort(StringComparer.Ordinal);
            using (SHA1 sha = SHA1.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", parts.ToArray())));
                StringBuilder b = new StringBuilder(); for (int i = 0; i < 8; i++) b.Append(h[i].ToString("x2", CultureInfo.InvariantCulture));
                return b.ToString();
            }
        }
        static string Fp(RoughPoint p) { return p == null ? " -" : " " + p.Id + "(" + F4(p.X) + "," + F4(p.Y) + ")"; }
        static string F4(double v) { if (double.IsNaN(v)) return "NaN"; double r = Math.Round(v, 4); if (r == 0) r = 0; return r.ToString("0.0000", CultureInfo.InvariantCulture); }

        // ------------------------------------------------------------------------------------------------ small helpers
        internal static object Late(object o, string member, bool property, params object[] args)
        {
            if (o == null) return null;
            try { return o.GetType().InvokeMember(member, property ? BindingFlags.GetProperty : BindingFlags.InvokeMethod, null, o, args == null || args.Length == 0 ? null : args); }
            catch { return null; }
        }
        internal static double Hyp(double x, double y) { return Math.Sqrt(x * x + y * y); }
        static double Hyp3(double[] a, double[] b) { return Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]) + (a[2] - b[2]) * (a[2] - b[2])); }
        static double[] Mm(double[] m) { return m == null ? null : new double[] { m[0] * 1000, m[1] * 1000, m[2] * 1000 }; }
        internal static string P3(double[] m) { return m == null ? "(?)" : "(" + Ctx.N(m[0]) + ", " + Ctx.N(m[1]) + ", " + Ctx.N(m[2]) + ")"; }
        internal static string Count(int n, string word) { return n + " " + word + (n == 1 ? "" : "s"); }
        static double Norm(double a) { while (a < 0) a += 2 * Math.PI; while (a >= 2 * Math.PI) a -= 2 * Math.PI; return a; }
        // the counter-clockwise sweep from a1 to a2 (ccw) or the clockwise one (not ccw), in (0, 2 pi]
        internal static double Sweep(double a1, double a2, bool ccw) { double s = ccw ? a2 - a1 : a1 - a2; while (s <= 1e-12) s += 2 * Math.PI; while (s > 2 * Math.PI + 1e-12) s -= 2 * Math.PI; return s; }
        // a lies on the counter-clockwise span from a0 of the given sweep
        internal static bool InSpan(double a0, double sweep, double a) { return Norm(a - a0) <= sweep + 1e-9; }
        static List<double[]> Ring(double cx, double cy, double r, double a1, double sweep, bool ccw)
        {
            List<double[]> p = new List<double[]>(); int n = Math.Max(8, (int)Math.Ceiling(sweep / (5 * Math.PI / 180)));
            for (int i = 0; i <= n; i++) { double a = a1 + (ccw ? 1 : -1) * sweep * i / n; p.Add(new double[] { cx + r * Math.Cos(a), cy + r * Math.Sin(a) }); }
            return p;
        }
        static double PolyLength(List<double[]> p) { double l = 0; for (int i = 1; i < p.Count; i++) l += Hyp(p[i][0] - p[i - 1][0], p[i][1] - p[i - 1][1]); return l; }
        internal static double ToSegment(double x, double y, double[] a, double[] b, out double[] foot)
        {
            double dx = b[0] - a[0], dy = b[1] - a[1], l2 = dx * dx + dy * dy;
            double t = l2 < 1e-18 ? 0 : Math.Max(0, Math.Min(1, ((x - a[0]) * dx + (y - a[1]) * dy) / l2));
            foot = new double[] { a[0] + t * dx, a[1] + t * dy }; return Hyp(x - foot[0], y - foot[1]);
        }
        // "P1.2" < "P1.10" < "P2.1"
        internal static int IdCompare(string a, string b)
        {
            double[] x = IdNums(a), y = IdNums(b);
            for (int i = 0; i < Math.Min(x.Length, y.Length); i++) { int c = x[i].CompareTo(y[i]); if (c != 0) return c; }
            int l = x.Length.CompareTo(y.Length); return l != 0 ? l : string.CompareOrdinal(a, b);
        }
        static double[] IdNums(string id)
        {
            List<double> r = new List<double>();
            foreach (string p in (id ?? "").TrimStart('P', 'L', 'A', 'C', 'E', 'S', 'T', 'B').Split('.')) { double v; if (double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) r.Add(v); }
            return r.ToArray();
        }
    }
}
