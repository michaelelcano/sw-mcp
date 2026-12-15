// A9 (docs/DESIGN.md): adopting a sketch the user drew by hand. Runs in an sw_exec script (Trace and Keep in the host; Read anywhere).
//   RoughSketch r = Rough.Read("Sketch5")   D8's reading (lib/SkRough.cs) as data: r.Plane (a plane name or IFace2, for Sk.Begin),
//                                           r.Contours (the user's segment ids in order, Closed), r.Notes, r.Report (everything D8 read).
//   RoughSketch h = r.Healed(snap: 0.5)     a copy with gaps closed at their midpoint, ends within snap mm moved onto the model edge
//                                           or vertex they are near (seen along the normal), zero-length and duplicate segments
//                                           dropped; h.Moves lists every point moved more than 0.05 mm, from -> to, and each drop.
//   RoughMap m = s.Trace(h.Contour)         in a new sketch on the same plane or face: the user's contour redrawn at true size as lines and
//                                           arcs with shared end points and no other relation; m.Line("L3.1"), m.Arc("A4.1"),
//                                           m.Point("P6.2") (or m.PointAt(x, y)) give the new handle for what the user drew.
//   Rough.Keep("Sketch5", "rib")            keeps the user's sketch as drawn (R24): renamed 'Rough rib', hidden, filed in folder 'Rough
//                                           sketches', recorded in custom property swmcp_rough:Rough rib (purpose, date, fingerprint).
//                                           It refuses a sketch a feature uses (M6); every Ft creator refuses a kept one (lib/Ft.cs).
// Never done to the user's sketch, by anything here: no entity is moved, merged (MergePoints), deleted, trimmed or added; no relation or
// dimension is added, deleted or changed; no Repair Sketch, Close Sketch to Model, DeriveSketch, copy and paste, Convert Entities or
// SketchUseEdge3 of the user's segments; it is not opened for editing and never becomes a profile. Rough.Keep changes only its name, its
// visibility, its folder and the part's custom property. Healed works on a copy; Trace reads the user's coordinates and draws in the new sketch.
// C# 5.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    public sealed class RoughSketch
    {
        public string Name;                       // the user's sketch
        public object Plane;                      // the plane's name, or the face (IFace2) while SOLIDWORKS returns it; null when the face is gone
        public string Where = "";                 // D8 (a): plane or face in model terms, with the Pick call
        public List<RoughContour> Contours = new List<RoughContour>();
        public List<RoughSeg> Segments = new List<RoughSeg>();
        public List<string> Notes = new List<string>();   // D8 (c) and (e) on the user's sketch as drawn
        public List<string> Moves = new List<string>();   // Healed: every point moved over 0.05 mm, every segment dropped
        public RoughReport Report;
        public bool IsHealed;
        public string Fingerprint { get { return Report == null ? "" : Report.Fingerprint; } }

        // The one contour; fails naming them when there are several or none.
        public RoughContour Contour
        {
            get
            {
                if (Contours.Count == 1) return Contours[0];
                Ctx.Fail("'" + Name + "'" + (IsHealed ? " (healed)" : "") + " has " + Contours.Count + " contours" + (Contours.Count == 0 ? "" : ": " + string.Join("; ", Contours.Select((c, i) => "Contours[" + i + "] " + c.Text()).ToArray())) + ". Pick one with Contours[i].");
                return null;
            }
        }

        // The closed loops, largest box first.
        public List<RoughContour> Loops
        {
            get { return Contours.Where(c => c.Closed).OrderByDescending(c => BoxArea(c)).ToList(); }
        }

        public override string ToString()
        {
            return "rough sketch '" + Name + "'" + (IsHealed ? " (healed)" : "") + ": " + Contours.Count(c => c.Closed) + " closed, " + Contours.Count(c => !c.Closed) + " open";
        }

        // A copy healed for tracing. The user's sketch is not touched; Moves says what changed in the copy.
        public RoughSketch Healed(double snap = 0.5)
        {
            if (Report == null) Ctx.Fail("Healed: read the sketch with Rough.Read first");
            if (snap < 0 || double.IsNaN(snap)) Ctx.Fail("Healed: snap is a distance in mm, 0 or more (" + Ctx.N(snap) + ")");
            RoughSketch h = new RoughSketch(); h.Name = Name; h.Plane = Plane; h.Where = Where; h.Report = Report; h.IsHealed = true; h.Notes = new List<string>(Notes);
            Dictionary<string, RoughPoint> map = new Dictionary<string, RoughPoint>();
            List<RoughSeg> segs = new List<RoughSeg>();
            foreach (RoughSeg g in Segments) segs.Add(g.Copy(map));
            SkXf xf = Report.Xf;
            Heal w = new Heal(); w.Segs = segs; w.Xf = xf; w.Moves = h.Moves;

            // 1. zero-length segments (their ends merged) and duplicates
            foreach (RoughSeg g in segs.ToList())
                if (g.Open && !g.Construction && (g.Kind == "line" || g.Kind == "arc") && SkRough.Hyp(g.End.X - g.Start.X, g.End.Y - g.Start.Y) < 1e-4)
                {
                    segs.Remove(g); w.Merge(g.Start, g.End);
                    h.Moves.Add("dropped " + g.Id + ": zero length (" + Ids(g.End) + " merged into " + g.Start.Id + ")");
                }
            for (int i = 0; i < segs.Count; i++)
                for (int j = segs.Count - 1; j > i; j--)
                    if (!segs[i].Construction && !segs[j].Construction && SkRough.Duplicate(segs[i], segs[j])) { h.Moves.Add("dropped " + segs[j].Id + ": a duplicate of " + segs[i].Id); segs.RemoveAt(j); }

            // 2. gaps: the closest pair of free ends first, again until none is left under the gap tolerance
            for (int guard = 0; guard < 500; guard++)
            {
                List<string> br; List<RoughContour> cs = SkRough.Graph(segs, out br);
                RoughPoint ba = null, bb = null; double bd = double.MaxValue;
                List<KeyValuePair<RoughPoint, RoughContour>> ends = new List<KeyValuePair<RoughPoint, RoughContour>>();
                foreach (RoughContour c in cs) if (!c.Closed && c.First != null) { ends.Add(new KeyValuePair<RoughPoint, RoughContour>(c.First, c)); ends.Add(new KeyValuePair<RoughPoint, RoughContour>(c.Last, c)); }
                for (int i = 0; i < ends.Count; i++)
                    for (int j = i + 1; j < ends.Count; j++)
                    {
                        RoughPoint a = ends[i].Key, b = ends[j].Key; if (a == b || a.Id == b.Id) continue;
                        double d = SkRough.Hyp(a.X - b.X, a.Y - b.Y);
                        if (d >= Report.GapTol || d >= bd) continue;
                        RoughContour ca = ends[i].Value;
                        // a chain closed on itself needs a shape: three segments, or two when one is curved
                        if (ca == ends[j].Value && !(ca.Segs.Count >= 3 || ca.Segs.Count == 2 && ca.Segs.Any(x => x.Kind != "line"))) continue;
                        ba = a; bb = b; bd = d;
                    }
                if (ba == null) break;
                double mx = (ba.X + bb.X) / 2, my = (ba.Y + bb.Y) / 2;
                string withB = Ids(bb), withA = Ids(ba);
                w.Move(ba, mx, my, "gap " + Ctx.N(bd) + " mm closed with " + withB);
                w.Move(bb, mx, my, "gap " + Ctx.N(bd) + " mm closed with " + withA);
                w.Merge(ba, bb);
            }

            // 3. ends near model geometry, seen along the sketch normal
            if (snap > 0 && Report.Prims.Count > 0)
            {
                HashSet<RoughPoint> done = new HashSet<RoughPoint>();
                foreach (RoughSeg g in segs)
                {
                    if (g.Construction || g.Kind == "text") continue;
                    foreach (RoughPoint p in new RoughPoint[] { g.Start, g.End })
                    {
                        if (p == null || !done.Add(p)) continue;
                        double d; double[] foot; RoughPrim q = Report.Nearest(p.X, p.Y, out d, out foot);
                        if (q == null || foot == null || d < 1e-4 || d > snap) continue;
                        w.Move(p, foot[0], foot[1], "onto " + q.What + ", " + q.Pick);
                    }
                }
            }

            // 4. what the moves made zero length
            foreach (RoughSeg g in segs.ToList())
                if (g.Open && g.Kind == "line" && SkRough.Hyp(g.End.X - g.Start.X, g.End.Y - g.Start.Y) < 1e-4)
                {
                    segs.Remove(g); w.Merge(g.Start, g.End);
                    h.Moves.Add("dropped " + g.Id + ": zero length after healing (" + Ids(g.End) + " merged into " + g.Start.Id + ")");
                }

            foreach (RoughSeg g in segs) Reshape(g);
            List<string> branches; h.Segments = segs; h.Contours = SkRough.Graph(segs, out branches);
            foreach (RoughContour c in h.Contours) c.Xf = xf;
            foreach (string b in branches) h.Moves.Add("left as drawn: " + b + " (Trace takes one contour at a time)");
            return h;
        }

        // "P6.2", or "P1.1+P6.2" once a gap merged them
        static string Ids(RoughPoint p) { return p.Ids.Count <= 1 ? p.Id : string.Join("+", p.Ids.ToArray()); }

        static double BoxArea(RoughContour c)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            foreach (RoughSeg g in c.Segs) foreach (double[] q in g.Poly) { x0 = Math.Min(x0, q[0]); y0 = Math.Min(y0, q[1]); x1 = Math.Max(x1, q[0]); y1 = Math.Max(y1, q[1]); }
            return x0 > x1 ? 0 : (x1 - x0) * (y1 - y0);
        }

        // A segment's polyline after its ends moved: the ends follow, a line stays straight.
        static void Reshape(RoughSeg g)
        {
            if (g.Start == null || g.End == null || g.Poly.Count < 2) return;
            if (g.Kind == "line" || g.Kind == "parabola") { g.Poly = new List<double[]> { new double[] { g.Start.X, g.Start.Y }, new double[] { g.End.X, g.End.Y } }; g.Length = SkRough.Hyp(g.End.X - g.Start.X, g.End.Y - g.Start.Y); return; }
            g.Poly[0] = new double[] { g.Start.X, g.Start.Y }; g.Poly[g.Poly.Count - 1] = new double[] { g.End.X, g.End.Y };
        }

        // The healing steps on the copy.
        sealed class Heal
        {
            public List<RoughSeg> Segs; public SkXf Xf; public List<string> Moves;
            public void Move(RoughPoint p, double x, double y, string why)
            {
                double d = SkRough.Hyp(p.X - x, p.Y - y);
                if (d > 0.05) Moves.Add(Ids(p) + " (" + Ctx.N(p.X) + ", " + Ctx.N(p.Y) + ") -> (" + Ctx.N(x) + ", " + Ctx.N(y) + "), moved " + Ctx.N(d) + " mm (" + why + ")");
                p.X = x; p.Y = y; if (Xf != null) p.Model = Xf.ToModel(x, y);
            }
            // drop becomes keep: every segment that used drop uses keep, which answers to both sets of ids
            public void Merge(RoughPoint keep, RoughPoint drop)
            {
                if (keep == drop) return;
                foreach (string id in drop.Ids) if (!keep.Ids.Contains(id)) keep.Ids.Add(id);
                foreach (RoughSeg g in Segs)
                {
                    if (g.Start == drop) g.Start = keep; if (g.End == drop) g.End = keep; if (g.Center == drop) g.Center = keep;
                    for (int i = 0; i < g.Fit.Count; i++) if (g.Fit[i] == drop) g.Fit[i] = keep;
                }
            }
        }
    }

    // The user's ids -> the handles Trace drew in the new sketch.
    public sealed class RoughMap
    {
        internal Dictionary<string, List<SkSeg>> BySeg = new Dictionary<string, List<SkSeg>>(StringComparer.OrdinalIgnoreCase);
        internal Dictionary<string, SkPoint> ByPoint = new Dictionary<string, SkPoint>(StringComparer.OrdinalIgnoreCase);
        public List<SkSeg> All = new List<SkSeg>();          // in contour order
        public List<SkLine> Lines = new List<SkLine>();
        public List<SkArc> Arcs = new List<SkArc>();
        public List<SkCircle> Circles = new List<SkCircle>();
        public List<string> Notes = new List<string>();     // what was not traced as drawn (splines, ellipses)
        public SkPoint First, Last;                          // an open chain's two ends; null for a closed contour

        public List<SkSeg> Segs(string id)
        {
            List<SkSeg> l = null;
            if (id == null || !BySeg.TryGetValue(id, out l)) Ctx.Fail("no segment " + (id ?? "(null)") + " in the traced contour; it has " + string.Join(", ", BySeg.Keys.ToArray()));
            return l;
        }
        public SkSeg Seg(string id)
        {
            List<SkSeg> l = Segs(id);
            if (l.Count != 1) Ctx.Fail(id + " was traced as " + l.Count + " segments (" + string.Join(", ", l.Select(x => x.Id).ToArray()) + "): use m.Segs(\"" + id + "\")");
            return l[0];
        }
        public SkLine Line(string id) { SkSeg s = Seg(id); SkLine l = s as SkLine; if (l == null) Ctx.Fail(id + " was traced as " + Kind(s) + " " + s.Id + ", not a line"); return l; }
        public SkArc Arc(string id) { SkSeg s = Seg(id); SkArc a = s as SkArc; if (a == null) Ctx.Fail(id + " was traced as " + Kind(s) + " " + s.Id + ", not an arc"); return a; }
        public SkCircle Circle(string id) { SkSeg s = Seg(id); SkCircle c = s as SkCircle; if (c == null) Ctx.Fail(id + " was traced as " + Kind(s) + " " + s.Id + ", not a circle"); return c; }
        public SkPoint Point(string id)
        {
            SkPoint p = null;
            if (id == null || !ByPoint.TryGetValue(id, out p)) Ctx.Fail("no point " + (id ?? "(null)") + " in the traced contour; it has " + string.Join(", ", ByPoint.Keys.OrderBy(x => x, StringComparer.Ordinal).ToArray()));
            return p;
        }
        // The new sketch's point at (x, y) (mm in the new sketch), within 0.01 mm.
        public SkPoint PointAt(double x, double y)
        {
            List<SkPoint> hits = new List<SkPoint>();
            foreach (SkPoint p in Points()) if (SkRough.Hyp(p.X - x, p.Y - y) < 0.01 && !hits.Contains(p)) hits.Add(p);
            if (hits.Count != 1) Ctx.Fail(hits.Count + " traced points at (" + Ctx.N(x) + ", " + Ctx.N(y) + "), 1 expected; the points are " + string.Join(", ", Points().Distinct().Select(p => p.ToString()).ToArray()));
            return hits[0];
        }
        // The traced line or arc with ends at these two points (either way round), within 0.01 mm.
        public SkLine LineAt(double x1, double y1, double x2, double y2) { SkLine l = SegAt(x1, y1, x2, y2) as SkLine; if (l == null) Ctx.Fail("the segment from (" + Ctx.N(x1) + ", " + Ctx.N(y1) + ") to (" + Ctx.N(x2) + ", " + Ctx.N(y2) + ") is not a line"); return l; }
        public SkArc ArcAt(double x1, double y1, double x2, double y2) { SkArc a = SegAt(x1, y1, x2, y2) as SkArc; if (a == null) Ctx.Fail("the segment from (" + Ctx.N(x1) + ", " + Ctx.N(y1) + ") to (" + Ctx.N(x2) + ", " + Ctx.N(y2) + ") is not an arc"); return a; }
        SkSeg SegAt(double x1, double y1, double x2, double y2)
        {
            foreach (SkSeg s in All)
            {
                SkPoint a = Start(s), b = End(s); if (a == null || b == null) continue;
                bool fw = SkRough.Hyp(a.X - x1, a.Y - y1) < 0.01 && SkRough.Hyp(b.X - x2, b.Y - y2) < 0.01, bw = SkRough.Hyp(a.X - x2, a.Y - y2) < 0.01 && SkRough.Hyp(b.X - x1, b.Y - y1) < 0.01;
                if (fw || bw) return s;
            }
            Ctx.Fail("no traced segment from (" + Ctx.N(x1) + ", " + Ctx.N(y1) + ") to (" + Ctx.N(x2) + ", " + Ctx.N(y2) + "); the segments are " + string.Join(", ", All.Select(s => s.Id + " " + (Start(s) == null ? "" : Start(s) + " -> " + End(s))).ToArray()));
            return null;
        }
        IEnumerable<SkPoint> Points() { foreach (SkSeg s in All) { SkPoint a = Start(s), b = End(s); if (a != null) yield return a; if (b != null) yield return b; } }
        internal static SkPoint Start(SkSeg s) { SkLine l = s as SkLine; if (l != null) return l.Start; SkArc a = s as SkArc; return a == null ? null : a.Start; }
        internal static SkPoint End(SkSeg s) { SkLine l = s as SkLine; if (l != null) return l.End; SkArc a = s as SkArc; return a == null ? null : a.End; }
        static string Kind(SkSeg s) { return s is SkLine ? "line" : s is SkArc ? "arc" : s is SkCircle ? "circle" : "curve"; }
        public override string ToString() { return string.Join(", ", BySeg.Select(kv => kv.Key + " -> " + string.Join("+", kv.Value.Select(x => x.Id).ToArray())).ToArray()); }
    }

    public partial class SkSketch
    {
        // Draws one contour of the user's sketch (as read or healed) into this sketch at true size: lines as lines, arcs through their three
        // points, circles as circles; a spline as one arc when its fit points lie within 0.1 mm of the arc through its ends and middle,
        // else lines through its fit points; an ellipse or a parabola as lines along it (all listed in m.Notes). Consecutive segments
        // share their end points; no other relation is added. The user's points go through model space, so this sketch must lie in the user's plane.
        public RoughMap Trace(RoughContour c)
        {
            DrawMode(); Traced = true;
            if (c == null) Ctx.Fail("Trace: no contour (r.Contour, r.Contours[i] or r.Loops[0] of Rough.Read)");
            if (c.Xf == null) Ctx.Fail("Trace: the contour has no sketch transform; take it from Rough.Read");
            if (c.Segs.Count == 0) Ctx.Fail("Trace: the contour is empty");
            RoughMap m = new RoughMap();
            // every point of the contour must lie in this sketch's plane
            foreach (RoughSeg g in c.Segs)
                foreach (RoughPoint p in new RoughPoint[] { g.Start, g.End, g.Center, g.Mid })
                {
                    if (p == null) continue;
                    double[] q = c.Xf.ToModel(p.X, p.Y), s = Xf.FromModel(q[0], q[1], q[2]);
                    if (Math.Abs(s[2]) > 1e-5) Ctx.Fail("the user's point " + (p.Id == "" ? "on " + g.Id : p.Id) + " model (" + Ctx.N(q[0]) + ", " + Ctx.N(q[1]) + ", " + Ctx.N(q[2]) + ") is " + Ctx.N(s[2]) + " mm off the plane of sketch '" + Name + "': begin this sketch on the plane or face the user's sketch is on (Rough.Read(...).Plane)");
                }

            List<List<SkSeg>> made = new List<List<SkSeg>>(); SkPoint prevEnd = null;
            for (int i = 0; i < c.Segs.Count; i++)
            {
                RoughSeg g = c.Segs[i]; RoughPoint a = c.From(i), b = c.To(i); List<SkSeg> here = new List<SkSeg>();
                if (g.Kind == "circle")
                {
                    double[] cc = Here(c, g.Center.X, g.Center.Y); SkCircle ci = Circle(cc[0], cc[1], 2 * g.Radius); here.Add(ci); m.Circles.Add(ci);
                }
                else if (g.Kind == "line" || g.Kind == "parabola" || g.Kind == "arc" && g.Mid == null)
                {
                    if (a == null || b == null) Ctx.Fail(g.Id + " has no end points to trace");
                    double[] p1 = Here(c, a.X, a.Y), p2 = Here(c, b.X, b.Y); here.Add(Line(p1[0], p1[1], p2[0], p2[1]));
                    if (g.Kind != "line") m.Notes.Add(g.Id + " (" + g.Kind + ") traced as a line from " + a.Id + " to " + b.Id);
                }
                else if (g.Kind == "arc")
                {
                    double[] p1 = Here(c, a.X, a.Y), pm = Here(c, g.Mid.X, g.Mid.Y), p2 = Here(c, b.X, b.Y); here.Add(Arc3(p1[0], p1[1], pm[0], pm[1], p2[0], p2[1]));
                }
                else if (g.Kind == "spline" || g.Kind == "ellipse")
                {
                    List<double[]> pts = new List<double[]>();
                    if (g.Kind == "spline") foreach (RoughPoint f in g.Fit) pts.Add(new double[] { f.X, f.Y });
                    else { int step = Math.Max(1, g.Poly.Count / 16); for (int k = 0; k < g.Poly.Count; k += step) pts.Add(g.Poly[k]); if (!SamePt(pts[pts.Count - 1], g.Poly[g.Poly.Count - 1])) pts.Add(g.Poly[g.Poly.Count - 1]); }
                    if (c.Reversed[i]) pts.Reverse();
                    if (a != null) pts[0] = new double[] { a.X, a.Y };
                    if (b != null) pts[pts.Count - 1] = new double[] { b.X, b.Y };
                    bool loop = a == null || b == null || a == b;
                    double[] arc = loop ? null : ArcThrough(pts);
                    if (arc != null)
                    {
                        double[] p1 = Here(c, pts[0][0], pts[0][1]), pm = Here(c, arc[0], arc[1]), p2 = Here(c, pts[pts.Count - 1][0], pts[pts.Count - 1][1]);
                        here.Add(Arc3(p1[0], p1[1], pm[0], pm[1], p2[0], p2[1]));
                        m.Notes.Add(g.Id + " (" + g.Kind + ", " + pts.Count + " points) traced as one arc: every point lies within 0.1 mm of it");
                    }
                    else
                    {
                        if (loop && !SamePt(pts[0], pts[pts.Count - 1])) pts.Add(pts[0]);
                        for (int k = 0; k + 1 < pts.Count; k++)
                        {
                            if (SamePt(pts[k], pts[k + 1])) continue;
                            double[] p1 = Here(c, pts[k][0], pts[k][1]), p2 = Here(c, pts[k + 1][0], pts[k + 1][1]);
                            SkLine l = Line(p1[0], p1[1], p2[0], p2[1]); if (here.Count > 0) JoinAt(l, true, EndOf(here[here.Count - 1])); here.Add(l);
                        }
                        if (loop && here.Count > 1) JoinAt(here[here.Count - 1], false, StartOf(here[0]));
                        m.Notes.Add(g.Id + " (" + g.Kind + ") traced as " + here.Count + " lines through " + (g.Kind == "spline" ? "its fit points" : "points along it") + ": smooth it with arcs, or keep it, by intent");
                    }
                }
                else Ctx.Fail(g.Id + " is a " + g.Kind + ": Trace draws lines, arcs, circles, splines and ellipses");

                if (here.Count == 0) Ctx.Fail(g.Id + " traced as nothing");
                if (!(here[0] is SkCircle))
                {
                    if (prevEnd != null) JoinAt(here[0], true, prevEnd);
                    prevEnd = EndOf(here[here.Count - 1]);
                }
                made.Add(here);
            }
            // a closed contour of several segments: the last end is the first start (a lone closed spline or ellipse closed itself above)
            if (c.Closed && made.Count > 1 && !(made[0][0] is SkCircle))
            {
                List<SkSeg> tail = made[made.Count - 1];
                JoinAt(tail[tail.Count - 1], false, StartOf(made[0][0]));
            }

            // handles after every merge, then the user's ids
            foreach (List<SkSeg> l in made) foreach (SkSeg s in l) { if (!(s is SkCircle)) Reload(s); }
            for (int i = 0; i < c.Segs.Count; i++)
            {
                RoughSeg g = c.Segs[i]; List<SkSeg> l = made[i];
                m.BySeg[g.Id] = l;
                foreach (SkSeg s in l) { m.All.Add(s); SkLine sl = s as SkLine; if (sl != null) m.Lines.Add(sl); SkArc sa = s as SkArc; if (sa != null) m.Arcs.Add(sa); }
                SkCircle sc = l[0] as SkCircle;
                if (sc != null) { MapIds(m, g.Center, sc.Center); continue; }
                MapIds(m, c.From(i), RoughMap.Start(l[0]));
                MapIds(m, c.To(i), RoughMap.End(l[l.Count - 1]));
                SkArc arcHandle = l.Count == 1 ? l[0] as SkArc : null;
                if (arcHandle != null && g.Kind == "arc") MapIds(m, g.Center, arcHandle.Center);
                if (g.Kind == "spline" && l.Count == g.Fit.Count - 1)
                    for (int k = 1; k + 1 < g.Fit.Count; k++) MapIds(m, g.Fit[c.Reversed[i] ? g.Fit.Count - 1 - k : k], RoughMap.Start(l[k]));
            }
            if (!c.Closed && m.All.Count > 0) { m.First = RoughMap.Start(m.All[0]); m.Last = RoughMap.End(m.All[m.All.Count - 1]); }

            List<string> pairs = new List<string>();
            for (int i = 0; i < c.Segs.Count; i++) pairs.Add(c.Segs[i].Id + " -> " + string.Join("+", made[i].Select(hs => hs.Id).ToArray()));
            Ctx.Print("Traced " + (c.Closed ? "the closed loop " : "the open chain ") + string.Join(", ", c.Segs.Select(rs => rs.Id).ToArray()) + " of '" + RoughName(c) + "' into sketch '" + Name + "' as " +
                string.Join(", ", pairs.ToArray()) +
                "; ends shared, no other relation added" + (m.Notes.Count > 0 ? "; " + string.Join("; ", m.Notes.ToArray()) : "") + ".");
            return m;
        }

        // the user's sketch (mm) -> this sketch (mm), through model space
        double[] Here(RoughContour c, double x, double y) { double[] q = c.Xf.ToModel(x, y); return FromModel(q[0], q[1], q[2]); }

        static bool SamePt(double[] a, double[] b) { return SkRough.Hyp(a[0] - b[0], a[1] - b[1]) < 1e-6; }

        static void MapIds(RoughMap m, RoughPoint his, SkPoint mine)
        {
            if (his == null || mine == null) return;
            if (his.Id != "") m.ByPoint[his.Id] = mine;
            foreach (string id in his.Ids) m.ByPoint[id] = mine;
        }

        static string RoughName(RoughContour c)
        {
            foreach (RoughSeg g in c.Segs) { try { ISketch sk = g.Seg == null ? null : g.Seg.GetSketch() as ISketch; IFeature f = sk as IFeature; if (f != null) return f.Name; } catch { } }
            return "the user's sketch";
        }

        // The middle point of the arc through the first, middle and last points when every point lies within 0.1 mm of it; else null.
        static double[] ArcThrough(List<double[]> pts)
        {
            if (pts.Count < 3) return null;
            double[] a = pts[0], b = pts[pts.Count / 2], e = pts[pts.Count - 1];
            double d = 2 * (a[0] * (b[1] - e[1]) + b[0] * (e[1] - a[1]) + e[0] * (a[1] - b[1]));
            if (Math.Abs(d) < 1e-9) return null;
            double a2 = a[0] * a[0] + a[1] * a[1], b2 = b[0] * b[0] + b[1] * b[1], e2 = e[0] * e[0] + e[1] * e[1];
            double cx = (a2 * (b[1] - e[1]) + b2 * (e[1] - a[1]) + e2 * (a[1] - b[1])) / d, cy = (a2 * (e[0] - b[0]) + b2 * (a[0] - e[0]) + e2 * (b[0] - a[0])) / d;
            double r = SkRough.Hyp(a[0] - cx, a[1] - cy);
            foreach (double[] p in pts) if (Math.Abs(SkRough.Hyp(p[0] - cx, p[1] - cy) - r) > 0.1) return null;
            return b;
        }
    }

    public static class Rough
    {
        public const string FolderName = "Rough sketches";
        static readonly Regex PurposeText = new Regex(@"^[A-Za-z0-9][A-Za-z0-9 _\-]{0,39}$", RegexOptions.CultureInvariant);

        // D8's reading of the user's sketch as data. Nothing in the sketch changes.
        public static RoughSketch Read(string sketch)
        {
            IModelDoc2 doc = Ctx.Model();
            if (doc.GetType() != 1) Ctx.Fail("Rough.Read works in parts only");
            IFeature f = Sk.Feature(doc, sketch);
            if (f == null) Ctx.Fail("there is no sketch named '" + sketch + "'");
            string t = f.GetTypeName2();
            if (t != "ProfileFeature") Ctx.Fail("'" + f.Name + "' is a " + t + (t == "3DProfileFeature" ? ": Rough.Read reads 2D sketches" : ", not a sketch"));
            RoughReport rep = SkRough.Read(doc, f);
            RoughSketch r = new RoughSketch(); r.Name = f.Name; r.Report = rep; r.Where = rep.Where;
            r.Plane = rep.PlaneName != null ? (object)rep.PlaneName : rep.Face;
            r.Segments = rep.Segments; r.Contours = rep.Contours; r.Notes = rep.Notes();
            string where = rep.PlaneName != null ? "on " + rep.PlaneName : rep.Face != null ? "on a face" : "on a face SOLIDWORKS no longer returns (r.Plane is null: begin the new sketch on a plane through it)";
            Ctx.Print("Read sketch '" + f.Name + "' " + where + ": " + rep.Segments.Count + " segment" + (rep.Segments.Count == 1 ? "" : "s") + ", " + SkRough.Count(rep.OpenChains, "open chain") + ", " + SkRough.Count(rep.ClosedLoops, "closed loop") +
                (rep.Gaps.Count > 0 ? ", " + SkRough.Count(rep.Gaps.Count, "gap") + " (" + string.Join(", ", rep.Gaps.Select(x => Ctx.N(x.Distance) + " mm").ToArray()) + ")" : "") +
                ", " + SkRough.Count(rep.Observations.Count, "observation") + "; fingerprint " + rep.Fingerprint + ". Nothing in it changed" +
                (rep.UsedBy.Count > 0 ? "; it is used by " + string.Join(", ", rep.UsedBy.Select(x => "'" + x + "'").ToArray()) : "") + ".");
            return r;
        }

        // Keeps the user's sketch exactly as drawn (R24): renamed 'Rough <purpose>', hidden, filed in folder 'Rough sketches', recorded in the
        // custom property swmcp_rough:<new name> = "purpose <p>; kept <date>; was <old name>; fingerprint <key>". Returns the new name.
        public static string Keep(string sketch, string purpose)
        {
            IModelDoc2 doc = Ctx.WriteModel("Rough.Keep");
            if (doc.GetType() != 1) Ctx.Fail("Rough.Keep works in parts only");
            if (doc.SketchManager.ActiveSketch != null) Ctx.Fail("a sketch is still open: Close() it first");
            string p = (purpose ?? "").Trim();
            if (!PurposeText.IsMatch(p)) Ctx.Fail("Rough.Keep needs a purpose of letters, digits, spaces, _ or - (at most 40), such as \"rib\": the sketch is renamed 'Rough rib'");
            IFeature f = Sk.Feature(doc, sketch);
            if (f == null) Ctx.Fail("there is no sketch named '" + sketch + "'");
            string t = f.GetTypeName2();
            if (t != "ProfileFeature" && t != "3DProfileFeature") Ctx.Fail("'" + f.Name + "' is a " + t + ", not a sketch");
            List<string> users = new List<string>();
            try { object[] ch = f.GetChildren() as object[]; if (ch != null) foreach (object o in ch) { IFeature cf = o as IFeature; if (cf != null) users.Add(cf.Name); } } catch { }
            if (users.Count > 0) Ctx.Fail("'" + f.Name + "' is used by " + string.Join(", ", users.Select(x => "'" + x + "'").ToArray()) + ": a sketch a feature is built from is not kept as a rough sketch, since keeping it would rename and hide what the feature uses. Ask the user first; to adopt it, draw the profile in a new sketch (Rough.Read, s.Trace) and re-profile that feature only when the user asks.");

            string old = f.Name, name = "Rough " + p;
            if (!string.Equals(old, name, StringComparison.OrdinalIgnoreCase))
            {
                IFeature other = Sk.Feature(doc, name);
                if (other != null) Ctx.Fail("a feature named '" + name + "' already exists: give Rough.Keep another purpose");
            }
            string print = SkRough.Fingerprint(doc, f);

            // the name
            if (old != name) { f.Name = name; if (f.Name != name) Ctx.Fail("SOLIDWORKS did not rename '" + old + "' to '" + name + "' (it is '" + f.Name + "')"); }

            // hidden (BlankSketch hides the selected sketch; IFeature.Visible reads it back)
            string shown = Hide(doc, f);

            // the folder
            Ft.Folder(FolderName, name);

            // the record: R24 reads it, every Ft creator refuses the sketch
            string val = "purpose " + p + "; kept " + DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "; was " + old + "; fingerprint " + print;
            ICustomPropertyManager pm = doc.Extension.get_CustomPropertyManager("");
            if (pm == null) Ctx.Fail("the part has no custom property manager: '" + name + "' was renamed and filed but not recorded as kept");
            if (!string.Equals(old, name, StringComparison.OrdinalIgnoreCase) && Ft.RoughProp(doc, old) != null)
            {
                object gone = null; try { gone = pm.GetType().InvokeMember("Delete2", System.Reflection.BindingFlags.InvokeMethod, null, pm, new object[] { "swmcp_rough:" + old }); } catch { }
                if (gone == null) { try { pm.GetType().InvokeMember("Delete", System.Reflection.BindingFlags.InvokeMethod, null, pm, new object[] { "swmcp_rough:" + old }); } catch { } }
            }
            pm.Add3("swmcp_rough:" + name, 30, val, 1);   // 30 text, 1 delete and add
            string back = Ft.RoughProp(doc, name);
            if (back != val) Ctx.Fail("the custom property swmcp_rough:" + name + " reads '" + (back ?? "(missing)") + "', not '" + val + "'");

            Ctx.Print("Kept sketch '" + old + "' as drawn: " + (old != name ? "renamed '" + name + "', " : "") + shown + ", in folder '" + FolderName + "', recorded as swmcp_rough:" + name + " = " + val +
                ". No feature may be built from it; R1, R6 and R14 skip it (R24).");
            return name;
        }

        static string Hide(IModelDoc2 doc, IFeature f)
        {
            int hide = Ft.FtEnum("swVisibilityState_e", "swVisibilityStateHide", 1);
            object before = null; try { before = f.GetType().InvokeMember("Visible", System.Reflection.BindingFlags.GetProperty, null, f, null); } catch { }
            if (before is int && (int)before == hide) return "already hidden";
            doc.ClearSelection2(true);
            bool sel = false; try { sel = f.Select2(false, 0); } catch { }
            string err = null;
            if (!sel) err = "it could not be selected";
            else { try { ((object)doc).GetType().InvokeMember("BlankSketch", System.Reflection.BindingFlags.InvokeMethod, null, doc, null); } catch (Exception e) { err = "BlankSketch failed: " + (e.InnerException != null ? e.InnerException.Message : e.Message); } }
            doc.ClearSelection2(true);
            object after = null; try { after = f.GetType().InvokeMember("Visible", System.Reflection.BindingFlags.GetProperty, null, f, null); } catch { }
            if (after is int && (int)after == hide) return "hidden";
            return "hide not confirmed (" + (err ?? "IFeature.Visible reads " + (after == null ? "nothing" : Convert.ToString(after, CultureInfo.InvariantCulture))) + ")";
        }
    }
}
