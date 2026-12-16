// The sketch builder, Phase 2 (docs/DESIGN.md A2 rest, A3 model references, A7 editing a sketch). What is still free in a sketch (A8)
// is lib/SkFree.cs; nothing in the library dimensions a sketch automatically (R17).
// Same rules as lib/Sk.cs: everything is drawn at its final size, joined and related by the library, and Close() verifies. C# 5.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    public static partial class Sk
    {
        // Opens an existing sketch for editing (EditSketch, PROBES P10). Every segment, point and dimension already in it gets a
        // handle: s.Entities, s.Find("L1.1"), s.Find<SkLine>("L1.1"), s.Dim("width"). All of A2-A4 works on it, plus Delete,
        // DeleteRelation and DeleteDim; Close() verifies as for a new sketch. sw_exec saves the document before such a script and, if
        // the script fails, closes it without saving and reopens the saved file (DESIGN 4.9 b: leaving a sketch without keeping the
        // edits opens a dialog, PROBES P23).
        public static SkSketch Edit(string name, string allowFix = null)
        {
            if (!Ctx.InHost) Ctx.Fail("Sk.Edit runs only inside SOLIDWORKS: the in-process host is not loaded (see sw_status). A sketch must never stay open between two calls.");
            if (Active != null && !Active.Closed) Ctx.Fail("sketch '" + Active.Name + "' is still open: Close() it before editing another");
            ISldWorks app = Ctx.App; IModelDoc2 doc = Ctx.WriteModel("Sk.Edit");
            if (doc.GetType() != 1) Ctx.Fail("Sk.Edit works in parts only");
            CheckPrefs(app);
            if (doc.SketchManager.ActiveSketch != null) Ctx.Fail("a sketch is already open in this document");
            IFeature f = Feature(doc, name); if (f == null) Ctx.Fail("there is no sketch named '" + name + "'");
            string t = f.GetTypeName2(); if (t != "ProfileFeature") Ctx.Fail("'" + f.Name + "' is a " + t + (t == "3DProfileFeature" ? " (3D sketches are not edited by the library)" : ", not a sketch"));
            doc.ClearSelection2(true); if (!f.Select2(false, 0)) Ctx.Fail("could not select sketch '" + f.Name + "'");
            doc.EditSketch(); doc.ClearSelection2(true);
            ISketch sk = doc.SketchManager.ActiveSketch as ISketch;
            if (sk == null) Ctx.Fail("EditSketch did not open '" + f.Name + "'");
            string on = "?";
            try { object[] ps = f.GetParents() as object[]; if (ps != null) foreach (object x in ps) { IFeature pf = x as IFeature; if (pf == null) continue; on = pf.GetTypeName2() == "RefPlane" ? pf.Name : "a face of " + pf.Name; break; } } catch { }
            SkSketch s = new SkSketch(doc, sk, f, f.Name, on, allowFix); s.Editing = true; s.Load();
            Face(doc);
            Active = s;
            Ctx.Print("Sketch '" + f.Name + "' opened for editing on " + on + ": " + SkRead.StatusName(sk.GetConstrainedStatus()) + ", " + s.Segs.Count + " segments, " + s.RelationCount() + " relations, " +
                s.Dims.Count + " dimensions; " + s.Xf.AxesText() + ".");
            return s;
        }
    }

    public class SkArc : SkSeg
    {
        public SkPoint Center, Start, End; public double Radius; public bool Ccw; // Ccw: from Start to End counter-clockwise
        internal override double[] Centroid()
        {
            double a1 = Math.Atan2(Start.Y - Center.Y, Start.X - Center.X), a2 = Math.Atan2(End.Y - Center.Y, End.X - Center.X);
            double sweep = Ccw ? a2 - a1 : a1 - a2; while (sweep <= 0) sweep += 2 * Math.PI; double m = a1 + (Ccw ? 1 : -1) * sweep / 2;
            return new double[] { Center.X + Radius * Math.Cos(m), Center.Y + Radius * Math.Sin(m) };
        }
    }

    // A segment the library has no special handle for (ellipse, spline, text).
    public class SkCurve : SkSeg { internal double[] C = { 0, 0 }; internal override double[] Centroid() { return C; } }

    public class SkSlot
    {
        public SkLine Axis, Side1, Side2; public SkArc End1, End2; public SkPoint P1, P2;
        public override string ToString() { return "slot " + Axis.Id; }
    }

    public class SkPolygon
    {
        public SkLine[] Lines; public SkCircle Circle; public SkPoint Center; public SkLine Flat;
    }

    // Model geometry used from a sketch: an edge, a vertex, a face or a plane (s.Ref). Usable wherever a relation or dimension takes
    // an object. X, Y: where it lies in the sketch (projected), for placing dimension text.
    public class SkRef
    {
        internal object E; internal IModelDoc2 Doc; public string Id; public double X, Y; public bool IsVertex;
        public override string ToString() { return Id; }
        internal bool Select()
        {
            IFeature f = E as IFeature; if (f != null) return f.Select2(true, 0);
            IEntity en = E as IEntity; return en != null && en.Select4(true, null);
        }
    }

    // Chained drawing: s.Path(x, y).LineTo(..).ArcTo(..).TangentTo(..).Close(). Consecutive segments share their end points; axis-
    // aligned lines get Horizontal / Vertical relations; TangentTo adds the Tangent relation.
    public class SkPath
    {
        internal SkSketch S; internal double X0, Y0;
        public SkPoint First, Last; public SkSeg LastSeg; public List<SkSeg> Segs = new List<SkSeg>(); public bool Closed;
        public SkLine[] Lines { get { return Segs.OfType<SkLine>().ToArray(); } }
        public SkArc[] Arcs { get { return Segs.OfType<SkArc>().ToArray(); } }
        // path[i] is the i-th segment (a line or an arc), not a point. A dimension to a corner takes path.Points[i] (2026-12-12: a DistH
        // given path[i] measured to a segment and over-defined the sketch; DistH and DistV now refuse a line that is not across them).
        public SkSeg this[int i] { get { return Segs[i]; } }
        // The path's points in drawing order: the start of each segment, then, on an open path, the end of the last. On a closed path
        // Points[i] is where segment i starts and segment i - 1 ends.
        public SkPoint[] Points
        {
            get
            {
                List<SkPoint> r = new List<SkPoint>();
                foreach (SkSeg s in Segs) { SkLine l = s as SkLine; SkArc a = s as SkArc; SkPoint p = l != null ? l.Start : a != null ? a.Start : null; if (p != null) r.Add(p); }
                if (!Closed && Last != null) r.Add(Last);
                return r.ToArray();
            }
        }
        double Cx { get { return Last != null ? Last.X : X0; } }
        double Cy { get { return Last != null ? Last.Y : Y0; } }
        void Open() { if (Closed) Ctx.Fail("the path is already closed"); }
        void Add(SkSeg s, SkPoint start, SkPoint end) { if (First == null) First = start; Last = end; LastSeg = s; Segs.Add(s); }

        public SkPath LineTo(double x, double y)
        {
            Open(); SkLine l = S.Line(Cx, Cy, x, y); if (Last != null) S.JoinAt(l, true, Last);
            if (l.IsHorizontal) S.Horizontal(l); else if (l.IsVertical) S.Vertical(l);
            Add(l, l.Start, l.End); return this;
        }
        // An arc about (cx, cy) from the current point to (x, y).
        public SkPath ArcTo(double cx, double cy, double x, double y, bool ccw = true)
        {
            Open(); SkArc a = S.Arc(cx, cy, Cx, Cy, x, y, ccw); if (Last != null) S.JoinAt(a, true, Last); Add(a, a.Start, a.End); return this;
        }
        // An arc from the current point through (xm, ym) to (x, y).
        public SkPath Arc3To(double xm, double ym, double x, double y)
        {
            Open(); SkArc a = S.Arc3(Cx, Cy, xm, ym, x, y); if (Last != null) S.JoinAt(a, true, Last); Add(a, a.Start, a.End); return this;
        }
        // An arc tangent to the last segment, from its end to (x, y).
        public SkPath TangentTo(double x, double y)
        {
            Open(); if (LastSeg == null) Ctx.Fail("TangentTo needs a segment before it");
            SkArc a = S.TangentArc(LastSeg, x, y); Add(a, a.Start, a.End); return this;
        }
        // Back to the first point: a closing line, or only joined when the path already ends there.
        public SkPath Close()
        {
            Open(); if (First == null || LastSeg == null) Ctx.Fail("Close needs at least one segment");
            if (Math.Abs(Last.X - First.X) < 1e-9 && Math.Abs(Last.Y - First.Y) < 1e-9) S.JoinAt(LastSeg, false, First);
            else { SkPoint f = First; LineTo(f.X, f.Y); S.JoinAt(LastSeg, false, f); First = f; }
            Closed = true; return this;
        }
    }

    public partial class SkSketch
    {
        internal bool Editing;

        // ------------------------------------------------ handles for segments SOLIDWORKS made
        internal SkSeg Handle(ISketchSegment seg)
        {
            int t = seg.GetType(); SkSeg h;
            if (t == 0)
            {
                ISketchLine l = (ISketchLine)seg; SkLine x = new SkLine(); x.Start = Pt((ISketchPoint)l.GetStartPoint2()); x.End = Pt((ISketchPoint)l.GetEndPoint2());
                Grow(x.Start.X, x.Start.Y); Grow(x.End.X, x.End.Y); h = x;
            }
            else if (t == 1)
            {
                ISketchArc a = (ISketchArc)seg; SkPoint c = Pt((ISketchPoint)a.GetCenterPoint2()); double r = a.GetRadius() * 1000;
                if (a.IsCircle() == 1) { SkCircle x = new SkCircle(); x.Center = c; x.Diameter = 2 * r; h = x; }
                else { SkArc x = new SkArc(); x.Center = c; x.Radius = r; x.Start = Pt((ISketchPoint)a.GetStartPoint2()); x.End = Pt((ISketchPoint)a.GetEndPoint2()); x.Ccw = a.GetRotationDir() == 1; h = x; }
                Grow(c.X - r, c.Y - r); Grow(c.X + r, c.Y + r);
            }
            else
            {
                h = new SkCurve();
            }
            h.Owner = this; h.Seg = seg; h.Id = SkRead.SegId(seg); h.Construction = seg.ConstructionGeometry;
            return h;
        }

        // Re-reads a segment's points after SOLIDWORKS merged one of them away. An arc keeps Start at the end nearest the old Start.
        void Reload(SkSeg s)
        {
            SkLine l = s as SkLine; if (l != null) { ISketchLine sl = (ISketchLine)l.Seg; l.Start = Pt((ISketchPoint)sl.GetStartPoint2()); l.End = Pt((ISketchPoint)sl.GetEndPoint2()); return; }
            SkArc a = s as SkArc;
            if (a != null)
            {
                ISketchArc sa = (ISketchArc)a.Seg; double ox = a.Start.X, oy = a.Start.Y; a.Center = Pt((ISketchPoint)sa.GetCenterPoint2());
                SkPoint p1 = Pt((ISketchPoint)sa.GetStartPoint2()), p2 = Pt((ISketchPoint)sa.GetEndPoint2());
                if (Math.Abs(p1.X - ox) + Math.Abs(p1.Y - oy) <= Math.Abs(p2.X - ox) + Math.Abs(p2.Y - oy)) { a.Start = p1; a.End = p2; } else { a.Start = p2; a.End = p1; }
                return;
            }
            SkCircle c = s as SkCircle; if (c != null) c.Center = Pt((ISketchPoint)((ISketchArc)c.Seg).GetCenterPoint2());
        }
        static SkPoint StartOf(SkSeg s) { SkLine l = s as SkLine; if (l != null) return l.Start; SkArc a = s as SkArc; if (a != null) return a.Start; Ctx.Fail(s.Id + " has no start point"); return null; }
        static SkPoint EndOf(SkSeg s) { SkLine l = s as SkLine; if (l != null) return l.End; SkArc a = s as SkArc; if (a != null) return a.End; Ctx.Fail(s.Id + " has no end point"); return null; }
        static SkPoint CenterOf(SkSeg s) { SkArc a = s as SkArc; if (a != null) return a.Center; SkCircle c = s as SkCircle; if (c != null) return c.Center; return null; }

        // Makes the segment's start (or end, or centre with atStart null) the same sketch point as target; the origin, or a point SOLIDWORKS
        // will not merge, is held by a coincident relation instead.
        internal void JoinAt(SkSeg seg, bool atStart, SkPoint target) { JoinPoint(seg, atStart ? StartOf(seg) : EndOf(seg), atStart ? 0 : 1, target); }
        internal void JoinCenter(SkSeg seg, SkPoint target) { JoinPoint(seg, CenterOf(seg), 2, target); }
        void JoinPoint(SkSeg seg, SkPoint p, int which, SkPoint target)
        {
            if (p.Id == target.Id) return;
            // A point made by Point() and used by nothing yet, joined to a new segment's end: SOLIDWORKS left it a separate point beside the
            // end (T4 live 2026-12-11, "tied to nothing"), so delete it and let the handle name the segment's end, which is drawn there.
            if (target.Free && !target.IsOrigin && which != 2)
            {
                Doc.ClearSelection2(true);
                bool gone = target.P.Select4(false, null) && Doc.Extension.DeleteSelection2(0);
                Doc.ClearSelection2(true);
                if (gone) { Reload(seg); SkPoint end = which == 0 ? StartOf(seg) : EndOf(seg); target.P = end.P; target.Id = end.Id; target.X = end.X; target.Y = end.Y; target.Free = false; return; }
            }
            if (!target.IsOrigin)
            {
                Doc.ClearSelection2(true); p.P.Select4(true, null); target.P.Select4(true, null); Doc.SketchAddConstraints("sgMERGEPOINTS"); Doc.ClearSelection2(true);
                Reload(seg); SkPoint now = which == 0 ? StartOf(seg) : which == 1 ? EndOf(seg) : CenterOf(seg);
                if (now.Id == target.Id) return;
                try { string tid = SkRead.PtId(target.P); if (tid == now.Id) { target.Id = tid; return; } } catch { }
                p = now;
            }
            Coincident(p, target);
        }

        HashSet<string> SegIds()
        {
            HashSet<string> r = new HashSet<string>(); object[] ss = S.GetSketchSegments() as object[];
            if (ss != null) foreach (object o in ss) r.Add(SkRead.SegId((ISketchSegment)o)); return r;
        }
        List<SkSeg> NewSegs(HashSet<string> before)
        {
            List<SkSeg> r = new List<SkSeg>(); object[] ss = S.GetSketchSegments() as object[];
            if (ss != null) foreach (object o in ss) { ISketchSegment g = (ISketchSegment)o; if (!before.Contains(SkRead.SegId(g))) { SkSeg h = Handle(g); Segs.Add(h); r.Add(h); } }
            return r;
        }
        List<IDisplayDimension> DisplayDims()
        {
            List<IDisplayDimension> r = new List<IDisplayDimension>(); IDisplayDimension dd = F.GetFirstDisplayDimension() as IDisplayDimension; int g = 0;
            while (dd != null && g++ < 5000) { r.Add(dd); dd = F.GetNextDisplayDimension(dd) as IDisplayDimension; }
            return r;
        }
        static string DimFull(IDisplayDimension dd) { try { return dd.GetDimension2(0).FullName; } catch { return null; } }

        // ------------------------------------------------ A2 entities
        // An arc about (cx, cy) from (x1, y1) to (x2, y2), counter-clockwise unless ccw is false.
        public SkArc Arc(double cx, double cy, double x1, double y1, double x2, double y2, bool ccw = true)
        {
            DrawMode();
            double r1 = Math.Sqrt((x1 - cx) * (x1 - cx) + (y1 - cy) * (y1 - cy)), r2 = Math.Sqrt((x2 - cx) * (x2 - cx) + (y2 - cy) * (y2 - cy));
            if (r1 < 1e-9) Ctx.Fail("arc about (" + Ctx.N(cx) + ", " + Ctx.N(cy) + "): the start point is the centre");
            if (Math.Abs(r1 - r2) > 1e-6) Ctx.Fail("arc about (" + Ctx.N(cx) + ", " + Ctx.N(cy) + "): the end point is " + Ctx.N(r2) + " mm from the centre, the start " + Ctx.N(r1) + " mm");
            ISketchSegment seg = Sm.CreateArc(Ctx.M(cx), Ctx.M(cy), 0, Ctx.M(x1), Ctx.M(y1), 0, Ctx.M(x2), Ctx.M(y2), 0, (short)(ccw ? 1 : -1));
            if (seg == null) Ctx.Fail("CreateArc returned nothing for the arc about (" + Ctx.N(cx) + ", " + Ctx.N(cy) + ")");
            return ArcHandle(seg, x1, y1);
        }
        // An arc from (x1, y1) through (xm, ym) to (x2, y2).
        public SkArc Arc3(double x1, double y1, double xm, double ym, double x2, double y2)
        {
            DrawMode();
            ISketchSegment seg = Sm.Create3PointArc(Ctx.M(x1), Ctx.M(y1), 0, Ctx.M(x2), Ctx.M(y2), 0, Ctx.M(xm), Ctx.M(ym), 0);
            if (seg == null) Ctx.Fail("Create3PointArc returned nothing for (" + Ctx.N(x1) + ", " + Ctx.N(y1) + ") through (" + Ctx.N(xm) + ", " + Ctx.N(ym) + ") to (" + Ctx.N(x2) + ", " + Ctx.N(y2) + "): are the three points in line?");
            return ArcHandle(seg, x1, y1);
        }
        // An arc tangent to the segment 'from' at its end point, ending at (x2, y2); joined and with a Tangent relation.
        public SkArc TangentArc(SkSeg from, double x2, double y2)
        {
            DrawMode(); SkPoint s0 = EndOf(from);
            ISketchSegment seg = Sm.CreateTangentArc(Ctx.M(s0.X), Ctx.M(s0.Y), 0, Ctx.M(x2), Ctx.M(y2), 0, 1);
            if (seg == null) Ctx.Fail("CreateTangentArc returned nothing from the end of " + from.Id + " to (" + Ctx.N(x2) + ", " + Ctx.N(y2) + ")");
            SkArc a = ArcHandle(seg, s0.X, s0.Y); JoinAt(a, true, s0); Tangent(from, a); return a;
        }
        SkArc ArcHandle(ISketchSegment seg, double sx, double sy)
        {
            SkArc a = (SkArc)Handle(seg);
            // SOLIDWORKS may store the arc the other way round: Start is the end the caller gave first
            if (Math.Abs(a.Start.X - sx) + Math.Abs(a.Start.Y - sy) > Math.Abs(a.End.X - sx) + Math.Abs(a.End.Y - sy)) { SkPoint t = a.Start; a.Start = a.End; a.End = t; a.Ccw = !a.Ccw; }
            Segs.Add(a); double[] m = a.Centroid(); Grow(m[0], m[1]); return a;
        }

        public SkPath Path(double x, double y) { Open(); SkPath p = new SkPath(); p.S = this; p.X0 = x; p.Y0 = y; return p; }
        // Lines through x, y pairs, joined end to end (and back to the first point when closed), with Horizontal / Vertical on
        // axis-aligned lines.
        public SkPath Polyline(bool closed, params double[] xy)
        {
            if (xy == null || xy.Length < 4 || xy.Length % 2 != 0) Ctx.Fail("Polyline needs x, y pairs: at least two points");
            int n = xy.Length / 2; if (closed && n < 3) Ctx.Fail("a closed polyline needs three points or more");
            SkPath p = Path(xy[0], xy[1]); for (int i = 1; i < n; i++) p.LineTo(xy[2 * i], xy[2 * i + 1]);
            if (closed) p.Close(); return p;
        }

        // A straight slot from (x1, y1) to (x2, y2) (the arc centres): two lines and two arcs, tangent where they meet, the arcs equal,
        // and a construction axis between the centres, given Horizontal / Vertical here when it lies along sketch x or y (a second
        // Horizontal / Vertical on it adds nothing and is refused). Dimension it with Length(slot.Axis, ...) and Dist(slot.Side1,
        // slot.Side2, ...) or Rad(slot.End1, ...); a slot at a slant needs its Angle.
        public SkSlot Slot(double x1, double y1, double x2, double y2, double width)
        {
            double L = Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));
            if (L < 1e-9) Ctx.Fail("a slot needs two different centre points"); if (!(width > 0)) Ctx.Fail("slot width must be positive (" + Ctx.N(width) + ")");
            double ux = (x2 - x1) / L, uy = (y2 - y1) / L, nx = -uy, ny = ux, h = width / 2;
            SkSlot r = new SkSlot();
            r.Side1 = Line(x1 + nx * h, y1 + ny * h, x2 + nx * h, y2 + ny * h);
            r.End2 = Arc(x2, y2, x2 + nx * h, y2 + ny * h, x2 - nx * h, y2 - ny * h, false); JoinAt(r.End2, true, r.Side1.End);
            r.Side2 = Line(x2 - nx * h, y2 - ny * h, x1 - nx * h, y1 - ny * h); JoinAt(r.Side2, true, r.End2.End);
            r.End1 = Arc(x1, y1, x1 - nx * h, y1 - ny * h, x1 + nx * h, y1 + ny * h, false); JoinAt(r.End1, true, r.Side2.End); JoinAt(r.End1, false, r.Side1.Start);
            r.Axis = CLine(x1, y1, x2, y2); JoinAt(r.Axis, true, r.End1.Center); JoinAt(r.Axis, false, r.End2.Center);
            Tangent(r.Side1, r.End2); Tangent(r.Side2, r.End2); Tangent(r.Side2, r.End1); Tangent(r.Side1, r.End1);
            Equal(r.End1, r.End2);
            if (Math.Abs(uy) < 1e-12) Horizontal(r.Axis); else if (Math.Abs(ux) < 1e-12) Vertical(r.Axis);
            r.P1 = r.Axis.Start; r.P2 = r.Axis.End; return r;
        }

        // A regular polygon about (cx, cy), across flats = the construction circle's diameter (CreatePolygon with an inscribed circle).
        // flatAngle: direction from the centre to the middle of one flat, degrees (-90: a flat at the bottom). That flat gets Horizontal
        // or Vertical when it is one, so the polygon cannot turn; dimension Circle's diameter and locate Center.
        public SkPolygon Polygon(double cx, double cy, int sides, double acrossFlats, double flatAngle = -90)
        {
            DrawMode(); if (sides < 3 || sides > 40) Ctx.Fail("a polygon needs 3 to 40 sides (" + sides + ")"); if (!(acrossFlats > 0)) Ctx.Fail("across flats must be positive");
            // CreatePolygon takes a corner; the construction circle it draws touches the flats (PROBES, 2026-12-11)
            double r = acrossFlats / 2, a = flatAngle * Math.PI / 180, fx = cx + r * Math.Cos(a), fy = cy + r * Math.Sin(a);
            double R = r / Math.Cos(Math.PI / sides), va = a + Math.PI / sides;
            object[] pa = Sm.CreatePolygon(Ctx.M(cx), Ctx.M(cy), 0, Ctx.M(cx + R * Math.Cos(va)), Ctx.M(cy + R * Math.Sin(va)), 0, sides, true) as object[];
            if (pa == null) Ctx.Fail("CreatePolygon returned nothing");
            SkPolygon h = new SkPolygon(); List<SkLine> lines = new List<SkLine>();
            foreach (object o in pa)
            {
                ISketchSegment g = o as ISketchSegment; if (g == null) continue; SkSeg x = Handle(g); Segs.Add(x);
                if (x is SkLine) lines.Add((SkLine)x); else if (x is SkCircle) h.Circle = (SkCircle)x;
            }
            if (lines.Count != sides || h.Circle == null) Ctx.Fail("CreatePolygon made " + lines.Count + " lines" + (h.Circle == null ? " and no circle" : "") + " for " + sides + " sides");
            h.Lines = lines.ToArray(); h.Center = h.Circle.Center;
            h.Flat = lines.OrderBy(l => { double[] c = l.Centroid(); return (c[0] - fx) * (c[0] - fx) + (c[1] - fy) * (c[1] - fy); }).First();
            if (Math.Abs(h.Flat.End.Y - h.Flat.Start.Y) < 1e-6) Horizontal(h.Flat);
            else if (Math.Abs(h.Flat.End.X - h.Flat.Start.X) < 1e-6) Vertical(h.Flat);
            else Ctx.Print("SKETCH NOTE: polygon flat " + h.Flat.Id + " is at " + Ctx.N(flatAngle + 90) + " deg; dimension an angle to stop it turning");
            return h;
        }

        // Offsets a chain (the entity and everything joined to it) by distance with SketchOffset2; the offset dimension is named. reverse
        // offsets to the other side. Returns the new segments.
        public List<SkSeg> Offset(object entity, double distance, string name, bool reverse = false)
        {
            DrawMode(); Sk.CheckDimName(name); CheckNotAuto(name); if (Dims.Any(d => d.Name == name)) Ctx.Fail("this sketch already has a dimension named " + name);
            if (!(distance > 0)) Ctx.Fail("offset distance must be positive (" + Ctx.N(distance) + "); pass reverse: true for the other side");
            HashSet<string> before = SegIds(); HashSet<string> dimsBefore = new HashSet<string>(DisplayDims().Select(DimFull).Where(x => x != null));
            Select(new object[] { entity }); bool ok = Sm.SketchOffset2(Ctx.M(reverse ? -distance : distance), false, true, 0, 0, true); Doc.ClearSelection2(true);
            if (!ok) Ctx.Fail("SketchOffset2 refused the offset of " + entity + " by " + Ctx.N(distance));
            List<SkSeg> made = NewSegs(before);
            if (made.Count == 0) Ctx.Fail("the offset of " + entity + " made no segments");
            IDisplayDimension dd = DisplayDims().FirstOrDefault(x => { string n = DimFull(x); return n != null && !dimsBefore.Contains(n); });
            if (dd == null) Ctx.Fail("the offset of " + entity + " has no dimension");
            IDimension dm = dd.GetDimension2(0); dm.Name = name;
            bool ang; SkDim h = new SkDim(); h.Owner = this; h.D = dm; h.DD = dd; h.Name = name; h.Value = SkRead.DimValue(dm, dd, out ang); h.IsAngle = ang; h.Measures = "offset of " + entity; h.Kind = 5; h.Ents = new object[] { entity }; Dims.Add(h);
            int st = S.GetConstrainedStatus(); if (st >= 4) Ctx.Fail("the offset of " + entity + " over-defines the sketch (" + SkRead.StatusName(st) + ")");
            Ctx.Print("Offset of " + entity + " by " + Ctx.N(distance) + " mm: " + string.Join(", ", made.Select(x => x.Id).ToArray()) + "; dimension " + name + ".");
            return made;
        }

        // ------------------------------------------------ A3 model references (PROBES P14)
        // A model edge, vertex or face, or a plane (name or feature), for relations and dimensions: s.Dist(p, s.Ref(edge), "inset").
        public SkRef Ref(object entity)
        {
            Open(); if (entity == null) Ctx.Fail("Ref(null)");
            SkRef r = new SkRef(); r.Doc = Doc; double[] at = null;
            string pn = entity as string; if (pn != null) { IFeature pf = Sk.Feature(Doc, pn); if (pf == null) Ctx.Fail("there is no plane '" + pn + "'"); entity = pf; }
            if (entity is SkRef) return (SkRef)entity;
            IEdge e = entity as IEdge; IVertex v = entity as IVertex; IFace2 fa = entity as IFace2; IFeature fe = entity as IFeature;
            if (v != null) { double[] p = (double[])v.GetPoint(); at = new double[] { p[0] * 1000, p[1] * 1000, p[2] * 1000 }; r.IsVertex = true; r.Id = "model vertex (" + Ctx.N(at[0]) + ", " + Ctx.N(at[1]) + ", " + Ctx.N(at[2]) + ")"; }
            else if (e != null)
            {
                double[] cp = e.GetCurveParams2() as double[];
                if (cp != null && cp.Length >= 6) { at = new double[] { (cp[0] + cp[3]) * 500, (cp[1] + cp[4]) * 500, (cp[2] + cp[5]) * 500 }; r.Id = "model edge (" + Ctx.N(cp[0] * 1000) + ", " + Ctx.N(cp[1] * 1000) + ", " + Ctx.N(cp[2] * 1000) + ") - (" + Ctx.N(cp[3] * 1000) + ", " + Ctx.N(cp[4] * 1000) + ", " + Ctx.N(cp[5] * 1000) + ")"; }
                else r.Id = "model edge";
            }
            else if (fa != null) { double[] b = fa.GetBox() as double[]; if (b != null) at = new double[] { (b[0] + b[3]) * 500, (b[1] + b[4]) * 500, (b[2] + b[5]) * 500 }; r.Id = "model face"; }
            else if (fe != null) { if (fe.GetTypeName2() != "RefPlane") Ctx.Fail("Ref: '" + fe.Name + "' is a " + fe.GetTypeName2() + ", not a plane"); r.Id = "plane '" + fe.Name + "'"; at = Xf.ToModel(Origin.X, Origin.Y); }
            else Ctx.Fail("Ref takes a model edge, vertex or face, or a plane; not " + entity.GetType().Name);
            r.E = entity;
            if (at != null) { double[] q = Xf.FromModel(at[0], at[1], at[2]); r.X = q[0]; r.Y = q[1]; }
            return r;
        }

        // Convert Entities (SketchUseEdge3): copies model edges (or every edge of a face) into the sketch, tied to them by an "on edge"
        // relation, so they stay fully defined and follow the model. Returns the new segments.
        public List<SkSeg> Convert(params object[] edges)
        {
            DrawMode(); if (edges == null || edges.Length == 0) Ctx.Fail("Convert needs model edges or a face");
            HashSet<string> before = SegIds(); Doc.ClearSelection2(true);
            // a face is converted edge by edge: converting the face itself gives "offset edge" relations and a 0 mm default-named
            // dimension (t10, 2026-12-11), edges give the plain "convert entity" relation (PROBES P14)
            List<IEdge> list = new List<IEdge>();
            foreach (object o in edges)
            {
                object x = o is SkRef ? ((SkRef)o).E : o;
                IFace2 fa = x as IFace2; if (fa != null) { object[] fe = fa.GetEdges() as object[]; if (fe != null) foreach (object eo in fe) list.Add((IEdge)eo); continue; }
                IEdge ed = x as IEdge; if (ed == null) Ctx.Fail("Convert takes model edges or faces, not " + (o == null ? "null" : o.GetType().Name)); list.Add(ed);
            }
            foreach (IEdge ed in list) if (!((IEntity)ed).Select4(true, null)) Ctx.Fail("could not select a model edge for Convert");
            bool ok = Sm.SketchUseEdge3(false, false); Doc.ClearSelection2(true);
            List<SkSeg> made = NewSegs(before);
            if (!ok || made.Count == 0) Ctx.Fail("Convert Entities made nothing");
            int st = S.GetConstrainedStatus(); if (st >= 4) Ctx.Fail("Convert over-defines the sketch (" + SkRead.StatusName(st) + ")");
            Ctx.Print("Converted " + made.Count + " model edge(s): " + string.Join(", ", made.Select(x => x.Id).ToArray()) + ".");
            return made;
        }

        // ------------------------------------------------ A7 editing
        internal void Load()
        {
            object[] ss = S.GetSketchSegments() as object[]; if (ss != null) foreach (object o in ss) Segs.Add(Handle((ISketchSegment)o));
            object[] ps = S.GetSketchPoints2() as object[]; if (ps != null) foreach (object o in ps) { SkPoint p = Pt((ISketchPoint)o); Grow(p.X, p.Y); }
            Dictionary<string, string> links = SkRead.Links(Doc);
            foreach (IDisplayDimension dd in DisplayDims())
            {
                try
                {
                    IDimension d = dd.GetDimension2(0); bool ang; SkDim h = new SkDim(); h.Owner = this; h.D = d; h.DD = dd; h.Name = d.Name; h.Value = SkRead.DimValue(d, dd, out ang); h.IsAngle = ang;
                    h.Linked = links.ContainsKey(SkRead.ShortName(d.FullName).ToLowerInvariant()); h.IsDriven = d.DrivenState == 1 && !h.Linked; Dims.Add(h);
                }
                catch { }
            }
        }

        // Segments and the points not on a segment.
        public List<object> Entities
        {
            get
            {
                List<object> r = new List<object>(Segs.Cast<object>()); HashSet<string> onSeg = new HashSet<string>();
                foreach (SkSeg s in Segs) { SkLine l = s as SkLine; SkArc a = s as SkArc; SkCircle c = s as SkCircle; if (l != null) { onSeg.Add(l.Start.Id); onSeg.Add(l.End.Id); } if (a != null) { onSeg.Add(a.Start.Id); onSeg.Add(a.End.Id); onSeg.Add(a.Center.Id); } if (c != null) onSeg.Add(c.Center.Id); }
                foreach (SkPoint p in Pts.Values) if (!onSeg.Contains(p.Id)) r.Add(p);
                return r;
            }
        }
        // A handle by the id sw_inspect sketch prints (L1.1, A2.1, C3.1, P4.5).
        public object Find(string id)
        {
            foreach (SkSeg s in Segs) if (s.Id == id) return s;
            SkPoint p; if (Pts.TryGetValue(id, out p)) return p;
            Ctx.Fail("sketch '" + Name + "' has no entity " + id + " (it has " + string.Join(", ", Segs.Select(x => x.Id).Concat(Pts.Keys).ToArray()) + ")"); return null;
        }
        public T Find<T>(string id) where T : class
        {
            object o = Find(id); T t = o as T; if (t == null) Ctx.Fail(id + " is a " + o.GetType().Name + ", not a " + typeof(T).Name); return t;
        }
        public SkDim Dim(string name)
        {
            SkDim d = Dims.FirstOrDefault(x => x.Name == name); if (d == null) Ctx.Fail("sketch '" + Name + "' has no dimension " + name + " (it has " + string.Join(", ", Dims.Select(x => x.Name).ToArray()) + ")"); return d;
        }

        // Deletes a segment or a point; dimensions and relations on it go with it.
        public void Delete(object handle)
        {
            DrawMode(); SkSeg sg = handle as SkSeg; SkPoint pt = handle as SkPoint;
            if (sg == null && pt == null) Ctx.Fail("Delete takes a segment or point handle"); if (pt != null && pt.IsOrigin) Ctx.Fail("the origin cannot be deleted");
            string id = sg != null ? sg.Id : pt.Id;
            Select(new object[] { handle }); bool ok = Doc.Extension.DeleteSelection2(0); Doc.ClearSelection2(true);
            if (!ok) Ctx.Fail("SOLIDWORKS did not delete " + id);
            if (sg != null) Segs.Remove(sg); else Pts.Remove(pt.Id);
            HashSet<string> left = new HashSet<string>(DisplayDims().Select(DimFull).Where(x => x != null).Select(SkRead.ShortName), StringComparer.OrdinalIgnoreCase);
            List<SkDim> gone = Dims.Where(d => !left.Contains(d.FullName)).ToList();
            foreach (SkDim d in gone) { Par.Unbind(d.FullName); Dims.Remove(d); }
            Ctx.Print("Deleted " + id + (gone.Count > 0 ? " and its dimension(s) " + string.Join(", ", gone.Select(d => d.Name).ToArray()) : "") + "; the sketch is " + SkRead.StatusName(S.GetConstrainedStatus()) + "." +
                (Editing && sg != null ? " Later features and sketches that referenced the edge or face it made lose that reference (PROBES P98): to change a segment, draw its successor and s.Replace(old, new)." : ""));
        }

        // Replaces a segment with another one drawn in this sketch (Replace Entity, SketchReplace2; PROBES P98). Later features and
        // sketches that referenced the edge or face the old segment made keep their references, now on the new one; delete and redraw
        // breaks them (5 of 8 relations dangled in P98). Dimensions on the old segment stay, on the new one; the old segment's own
        // relations (horizontal, tangent, ...) go with it and are listed: add back the ones that still hold. Draw the successor on the
        // old one's end points when they stay (s.Line(old.Start, old.End)) so the profile stays joined.
        public void Replace(SkSeg old, SkSeg with)
        {
            DrawMode();
            if (old == null || with == null) Ctx.Fail("Replace needs the segment to replace and the segment that takes its place");
            if (ReferenceEquals(old, with)) Ctx.Fail("Replace: " + old.Id + " cannot replace itself");
            if (!Segs.Contains(old) || !Segs.Contains(with)) Ctx.Fail("Replace takes two segments of this sketch ('" + Name + "')");
            string oldId = old.Id; List<string> before = Keys();
            Doc.ClearSelection2(true);
            bool a = old.Seg.Select4(false, null), b = with.Seg.Select4(true, null);
            if (!a || !b) { Doc.ClearSelection2(true); Ctx.Fail("could not select " + oldId + " and " + with.Id + " to replace one with the other"); }
            bool ok = Sm.SketchReplace2(false, false); Doc.ClearSelection2(true);
            if (!ok) Ctx.Fail("SOLIDWORKS refused to replace " + oldId + " with " + with.Id + " (SketchReplace2)");
            Segs.Remove(old);
            List<string> after = Keys();
            List<string> lost = before.Where(k => k.Contains(oldId) && !after.Contains(k.Replace(oldId, with.Id))).ToList();
            Ctx.Print("Replaced " + oldId + " with " + with.Id + ": what later features and sketches referenced on " + oldId + " now references " + with.Id +
                (lost.Count > 0 ? "; relations that went with " + oldId + ": " + string.Join("; ", lost.Select(k => { int c = k.IndexOf(':'), t; return c > 0 && int.TryParse(k.Substring(0, c), out t) ? SkRead.RelName(t) + " " + k.Substring(c + 1).Trim().TrimEnd(',') : k; }).ToArray()) + " (add back the ones that still hold)" : "") +
                "; the sketch is " + SkRead.StatusName(S.GetConstrainedStatus()) + ".");
        }

        // Deletes the relation of that kind (as sw_inspect prints it: "horizontal", "coincident", "tangent", ...) on exactly these
        // entities. A model reference (s.Ref) matches any outside entity.
        public void DeleteRelation(string kind, params object[] ents)
        {
            Open(); int type = SkRead.RelType(kind); if (type < 0) Ctx.Fail("unknown relation kind '" + kind + "'");
            List<string> want = new List<string>(); int outside = 0;
            foreach (object e in ents) { SkPoint p = e as SkPoint; SkSeg s = e as SkSeg; if (p != null && !p.IsOrigin) want.Add(p.Id); else if (s != null) want.Add(s.Id); else outside++; }
            want.Sort(StringComparer.Ordinal);
            HashSet<string> own = new HashSet<string>(Pts.Keys); foreach (SkSeg s in Segs) own.Add(s.Id);
            object[] rs = S.RelationManager.GetRelations(0) as object[]; List<string> same = new List<string>();
            if (rs != null) foreach (object o in rs)
            {
                ISketchRelation r = (ISketchRelation)o; if (r.GetRelationType() != type) continue; object dd = null; try { dd = r.GetDisplayDimension(); } catch { } if (dd != null) continue;
                object[] es = r.GetEntities() as object[]; List<string> ids = new List<string>(); int out2 = 0;
                if (es != null) foreach (object e in es) { string id = SkRead.EntityId(e, own, Name); if (SkRead.IsOutside(id)) out2++; else ids.Add(id); }
                ids.Sort(StringComparer.Ordinal); same.Add(string.Join(" ", ids.ToArray()) + (out2 > 0 ? " + " + out2 + " outside" : ""));
                if (out2 == outside && ids.SequenceEqual(want))
                {
                    int n0 = RelationCount(); S.RelationManager.DeleteRelation((SketchRelation)o);
                    if (RelationCount() != n0 - 1) Ctx.Fail("SOLIDWORKS did not delete the " + SkRead.RelName(type) + " relation on " + string.Join(", ", want.ToArray()));
                    Ctx.Print("Deleted " + SkRead.RelName(type) + " " + string.Join(" ", want.ToArray()) + "; the sketch is " + SkRead.StatusName(S.GetConstrainedStatus()) + ".");
                    return;
                }
            }
            Ctx.Fail("no " + SkRead.RelName(type) + " relation on " + string.Join(", ", want.ToArray()) + (same.Count > 0 ? "; " + SkRead.RelName(type) + " relations here: " + string.Join("; ", same.ToArray()) : "; the sketch has none of that kind") +
                ". (Points merged into one have no relation to delete.)");
        }

        // Deletes a dimension by name, first removing the equation that drives it.
        public void DeleteDim(string name)
        {
            Open(); SkDim d = Dim(name); string full = d.FullName;
            bool unbound = Par.Unbind(full); DeleteDim(d.DD);
            if (DisplayDims().Any(x => { string n = DimFull(x); return n != null && n.StartsWith(full + "@", StringComparison.OrdinalIgnoreCase); })) Ctx.Fail("SOLIDWORKS did not delete dimension " + full);
            Dims.Remove(d);
            Ctx.Print("Deleted dimension " + full + (unbound ? " (and its equation)" : "") + "; the sketch is " + SkRead.StatusName(S.GetConstrainedStatus()) + ".");
        }
    }
}
