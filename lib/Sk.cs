// The sketch builder (docs/DESIGN.md A1-A6). A script draws every entity at its final size (AddToDB on, inference off), adds
// relations by selection + SketchAddConstraints (ISketchRelationManager.AddRelation faults SOLIDWORKS, PROBES), then named dimensions
// that adopt the drawn values, and Close() refuses a sketch that is not fully defined. Units are mm and degrees in the sketch's own 2D
// axes (PROBES P12). Runs only inside SOLIDWORKS (the in-process host): a sketch must never stay open between two calls. C# 5.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    public static partial class Sk
    {
        public enum Use { Any, Boss, Cut, Pocket, Revolve }
        internal static SkSketch Active;
        // The view turns to face the sketch's plane when a sketch is begun or opened, as it does for a person sketching, and the
        // finished sketch is fitted and drawn once before it closes. false: the view is left alone.
        public static bool FaceView = true;
        internal static void Face(IModelDoc2 doc)
        {
            if (!FaceView) return;
            try { doc.ClearSelection2(true); doc.ShowNamedView2("*Normal To", -1); } catch { }
        }
        internal static void ShowDrawn(IModelDoc2 doc)
        {
            if (!FaceView) return;
            try { doc.ViewZoomtofit2(); doc.GraphicsRedraw2(); } catch { }
        }
        public static void Reset() { Active = null; }

        internal static readonly Regex DefaultFeatureName = new Regex(@"^(Sketch|3DSketch|Boss-Extrude|Cut-Extrude|Revolve|Cut-Revolve|Fillet|Chamfer|Plane|Axis|LPattern|CirPattern|Mirror|Shell|Combine|Sheet-Metal|Base-Flange|Edge-Flange|Sketched Bend|Flat-Pattern|Miter Flange|Hem|Jog)\d+$", RegexOptions.CultureInvariant);
        static readonly Regex DimName = new Regex(@"^[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant);

        // A purpose name that no feature in the document has yet.
        internal static void CheckFeatureName(IModelDoc2 doc, string name, string what)
        {
            if (string.IsNullOrEmpty(name) || name.Trim() != name) Ctx.Fail(what + " needs a purpose name (for example 'Base profile')");
            if (DefaultFeatureName.IsMatch(name)) Ctx.Fail("'" + name + "' is a SOLIDWORKS default name; give the " + what + " a purpose name (R14)");
            if (name.IndexOf('@') >= 0 || name.IndexOf('"') >= 0) Ctx.Fail(what + " name '" + name + "' may not contain @ or \"");
            IFeature held = FeatureDeep(doc, name);
            if (held != null) Ctx.Fail("the name '" + name + "' is taken: " + Holder(held) + " already has it, and SOLIDWORKS needs a different name for every sketch and feature in a part. " +
                "Give the " + what + " another purpose name; a sketch and the feature made from it are told apart as, for example, '" + name + " profile' and '" + name + "'");
        }

        // "the sketch 'Window'" or "the feature 'Window' [ICE]".
        internal static string Holder(IFeature f)
        {
            string t = ""; try { t = f.GetTypeName2() ?? ""; } catch { }
            return t == "ProfileFeature" || t == "3DProfileFeature" ? "the sketch '" + f.Name + "'" : "the feature '" + f.Name + "'" + (t == "" ? "" : " [" + t + "]");
        }

        // The feature or sketch of that name at any depth of the tree (a sketch inside a feature inside a folder), or null. Case does not
        // matter, as for SOLIDWORKS' own names.
        internal static IFeature FeatureDeep(IModelDoc2 doc, string name)
        {
            IFeature f = doc.FirstFeature() as IFeature; int guard = 0;
            while (f != null && guard++ < 20000) { IFeature hit = Within(f, name, 0); if (hit != null) return hit; f = f.GetNextFeature() as IFeature; }
            return null;
        }
        static IFeature Within(IFeature f, string name, int depth)
        {
            if (string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) return f;
            if (depth > 6) return null;
            IFeature s = null; try { s = f.GetFirstSubFeature() as IFeature; } catch { }
            int guard = 0;
            while (s != null && guard++ < 5000) { IFeature hit = Within(s, name, depth + 1); if (hit != null) return hit; try { s = s.GetNextSubFeature() as IFeature; } catch { s = null; } }
            return null;
        }

        // The failure when SOLIDWORKS kept its own name for a new feature or sketch: who has the name, when the tree or a body shows it.
        internal static string NameRefused(IModelDoc2 doc, IFeature f, string name, string what)
        {
            string got = "?"; try { got = f.Name; } catch { }
            string why = null;
            IFeature held = FeatureDeep(doc, name);
            if (held != null && !Pick.Same(held, f)) why = Holder(held) + " already has it, and every sketch and feature in a part needs its own name";
            if (why == null)
                try
                {
                    object[] bs = ((IPartDoc)doc).GetBodies2(0, false) as object[];
                    if (bs != null) foreach (object b in bs) { string bn = null; try { bn = ((IBody2)b).Name; } catch { } if (string.Equals(bn, name, StringComparison.OrdinalIgnoreCase)) { why = "a solid body is named '" + bn + "'"; break; } }
                }
                catch { }
            return "could not name the " + what + " '" + name + "': SOLIDWORKS kept '" + got + "'" + (why != null ? " because " + why : "; nothing in the feature tree has that name, so a folder, body or configuration of that name may hold it") +
                ". Give it another purpose name";
        }
        internal static void CheckDimName(string name)
        {
            if (name == null || !DimName.IsMatch(name)) Ctx.Fail("dimension name '" + name + "' is not allowed: lower case letters, digits and _, starting with a letter (width, hole_d)");
        }

        internal static void CheckPrefs(ISldWorks app)
        {
            if (app.GetUserPreferenceToggle(10)) Ctx.Fail("the option 'Enter dimension value' (toggle 10) is on, so every dimension would open a dialog. sw_exec turns it off around a script; run the script through sw_exec.");
            if (app.GetUserPreferenceToggle(100)) Ctx.Fail("the option 'prompt to set over-defining dimensions driven' (toggle 100) is on, which would block SOLIDWORKS with a prompt. sw_exec turns it off around a script; run the script through sw_exec.");
        }

        public static IFeature Feature(IModelDoc2 doc, string name)
        {
            IFeature f = doc.FirstFeature() as IFeature;
            while (f != null)
            {
                if (string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) return f;
                IFeature s = f.GetFirstSubFeature() as IFeature;
                while (s != null) { if (string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)) return s; s = s.GetNextSubFeature() as IFeature; }
                f = f.GetNextFeature() as IFeature;
            }
            return null;
        }

        // Opens a sketch on a plane (name or feature) or a planar face, names it at once, and switches to drawing mode.
        // allowFix: the reason a Fixed relation is acceptable in this sketch (R2); without it Fix() is refused.
        public static SkSketch Begin(object where, string name, string allowFix = null)
        {
            if (!Ctx.InHost) Ctx.Fail("Sk.Begin runs only inside SOLIDWORKS: the in-process host is not loaded (see sw_status; sw_session load_host). A sketch must never stay open between two calls.");
            if (Active != null && !Active.Closed) Ctx.Fail("sketch '" + Active.Name + "' is still open: Close() it before beginning another");
            ISldWorks app = Ctx.App; IModelDoc2 doc = Ctx.WriteModel("Sk.Begin");
            if (doc.GetType() != 1) Ctx.Fail("Sk.Begin works in parts only");
            CheckPrefs(app);
            if (doc.SketchManager.ActiveSketch != null) Ctx.Fail("a sketch is already open in this document");
            CheckFeatureName(doc, name, "sketch");

            doc.ClearSelection2(true); bool sel = false; string on = null;
            string ws = where as string; IFeature wf = where as IFeature; IFace2 face = where as IFace2;
            if (ws != null)
            {
                sel = doc.Extension.SelectByID2(ws, "PLANE", 0, 0, 0, false, 0, null, 0);
                if (!sel) { IFeature pf = Feature(doc, ws); sel = pf != null && pf.Select2(false, 0); }
                on = ws;
            }
            else if (wf != null) { sel = wf.Select2(false, 0); on = wf.Name; }
            else if (face != null) { sel = ((IEntity)face).Select4(false, null); IFeature of = null; try { of = face.GetFeature() as IFeature; } catch { } on = "a face of " + (of == null ? "the part" : of.Name); }
            else Ctx.Fail("Sk.Begin: 'where' must be a plane name, a plane feature or a planar face");
            if (!sel) Ctx.Fail("Sk.Begin: could not select " + on);

            doc.SketchManager.InsertSketch(true);
            ISketch sk = doc.SketchManager.ActiveSketch as ISketch;
            if (sk == null) Ctx.Fail("no sketch opened on " + on);
            IFeature f = sk as IFeature;
            if (f == null) { f = doc.FeatureByPositionReverse(0) as IFeature; if (f == null || f.GetTypeName2() != "ProfileFeature") Ctx.Fail("the new sketch's feature was not found"); }
            SkSketch s = new SkSketch(doc, sk, f, name, on, allowFix);
            try { f.Name = name; } catch { }
            Face(doc);
            Active = s;
            Ctx.Print("Sketch '" + name + "' begun on " + on + ": " + s.Xf.AxesText() + ".");
            return s;
        }
    }

    // ---------------------------------------------------------------- handles
    public class SkPoint
    {
        internal SkSketch Owner; internal ISketchPoint P; internal bool IsOrigin; internal bool Free;   // Free: made by Point() and not used by anything yet
        public string Id; public double X, Y;
        public override string ToString() { return Id + " (" + Ctx.N(X) + ", " + Ctx.N(Y) + ")"; }
    }

    public abstract class SkSeg
    {
        internal SkSketch Owner; internal ISketchSegment Seg;
        public string Id; public bool Construction;
        public override string ToString() { return Id; }
        internal abstract double[] Centroid();
    }

    public class SkLine : SkSeg
    {
        public SkPoint Start, End; internal SkPoint mid;
        public double Length { get { return Math.Sqrt((End.X - Start.X) * (End.X - Start.X) + (End.Y - Start.Y) * (End.Y - Start.Y)); } }
        public bool IsHorizontal { get { return Math.Abs(End.Y - Start.Y) < 1e-9; } }
        public bool IsVertical { get { return Math.Abs(End.X - Start.X) < 1e-9; } }
        // A sketch point held at the middle of the line by a Midpoint relation, created on first use.
        public SkPoint Mid { get { if (mid == null) mid = Owner.MidpointOf(this); return mid; } }
        internal override double[] Centroid() { return new double[] { (Start.X + End.X) / 2, (Start.Y + End.Y) / 2 }; }
    }

    public class SkCircle : SkSeg
    {
        public SkPoint Center; public double Diameter;
        internal override double[] Centroid() { return new double[] { Center.X, Center.Y }; }
    }

    public class SkRect
    {
        public SkLine Bottom, Right, Top, Left, Diagonal1, Diagonal2;
        public SkPoint BL, BR, TR, TL, Center;
        public double Width { get { return BR.X - BL.X; } }
        public double Height { get { return TL.Y - BL.Y; } }
        public SkLine[] Lines { get { return new SkLine[] { Bottom, Right, Top, Left }; } }
    }

    public class SkDim
    {
        internal SkSketch Owner; internal IDimension D; internal IDisplayDimension DD;
        public string Name; public double Value; public bool IsAngle; internal string Bound; internal string Measures; internal bool Linked; internal bool Adopted; // Adopted: made with no expected value, so it took the drawn size // Linked: an equation drove it before this script
        internal int Kind = -1; internal object[] Ents; // AddDim kind (0 aligned/length/angle, 1 horizontal, 2 vertical, 3 diameter, 4 radius, 5 offset) and what it measures; unknown for dimensions read from a saved sketch
        internal double SnapTo = double.NaN; // the expected value when the drawn one was off by rounding only (within Sk.LengthTol / AngleTol): Close sets it
        public string FullName { get { return Name + "@" + Owner.Name; } }
        // Links the dimension to a parameter or expression ("plate_w", "\"plate_w\" / 2"); written when the sketch closes.
        public SkDim Bind(string expression) { if (Owner.Closed) Ctx.Fail("Bind after Close: use Par.Bind(\"" + FullName + "\", ...)"); Bound = expression; return this; }
        // Makes it a reference (driven) dimension: it reports the size and no longer fixes it.
        public SkDim Driven()
        {
            if (Bound != null) Ctx.Fail(FullName + " is to be bound to " + Bound + "; a reference dimension cannot be bound");
            D.DrivenState = 1; if (D.DrivenState != 1) Ctx.Fail("could not make " + FullName + " a reference dimension");
            IsDriven = true; return this;
        }
        public bool IsDriven;
        public override string ToString() { return FullName + " = " + Ctx.N(Value) + (IsAngle ? " deg" : " mm"); }
    }

    // ---------------------------------------------------------------- the open sketch
    public partial class SkSketch
    {
        internal IModelDoc2 Doc; internal ISketchManager Sm; internal ISketch S; internal IFeature F;
        public string Name; public string On; public SkXf Xf; public bool Closed; public Sk.Use Usage = Sk.Use.Any; internal bool Traced; // Traced: drawn by Trace from a rough sketch (A9)
        internal string AllowFix; bool oldAddToDB, oldInfer;
        internal Dictionary<string, SkPoint> Pts = new Dictionary<string, SkPoint>();
        internal List<SkSeg> Segs = new List<SkSeg>();
        internal List<SkDim> Dims = new List<SkDim>();
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity, maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        Dictionary<string, int> sideUse = new Dictionary<string, int>();
        public readonly SkPoint Origin;

        internal SkSketch(IModelDoc2 doc, ISketch sk, IFeature f, string name, string on, string allowFix)
        {
            Doc = doc; Sm = doc.SketchManager; S = sk; F = f; Name = name; On = on; AllowFix = allowFix; Xf = new SkXf(sk);
            oldAddToDB = Sm.AddToDB; oldInfer = Sm.AutoInference;
            Sm.AddToDB = true; Sm.AutoInference = false;
            double[] o = Xf.FromModel(0, 0, 0);
            Origin = new SkPoint(); Origin.Owner = this; Origin.IsOrigin = true; Origin.Id = "origin"; Origin.X = o[0]; Origin.Y = o[1];
        }

        void Open() { if (Closed) Ctx.Fail("sketch '" + Name + "' is closed"); if (Sm.ActiveSketch == null) Ctx.Fail("sketch '" + Name + "' is no longer open"); }
        void DrawMode() { Open(); if (!Sm.AddToDB) Sm.AddToDB = true; if (Sm.AutoInference) Sm.AutoInference = false; }
        void Grow(double x, double y) { minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y); }

        internal SkPoint Pt(ISketchPoint p)
        {
            string id = SkRead.PtId(p); SkPoint h;
            if (!Pts.TryGetValue(id, out h)) { h = new SkPoint(); h.Owner = this; h.Id = id; Pts[id] = h; }
            h.P = p; h.X = p.X * 1000; h.Y = p.Y * 1000; return h;
        }

        // ------------------------------------------------ A2 entities
        SkLine MakeLine(double x1, double y1, double x2, double y2, bool construction)
        {
            DrawMode();
            if (Math.Abs(x1 - x2) < 1e-9 && Math.Abs(y1 - y2) < 1e-9) Ctx.Fail("a line needs two different points: (" + Ctx.N(x1) + ", " + Ctx.N(y1) + ") twice");
            ISketchSegment seg = construction ? Sm.CreateCenterLine(Ctx.M(x1), Ctx.M(y1), 0, Ctx.M(x2), Ctx.M(y2), 0) : Sm.CreateLine(Ctx.M(x1), Ctx.M(y1), 0, Ctx.M(x2), Ctx.M(y2), 0);
            if (seg == null) Ctx.Fail((construction ? "CreateCenterLine" : "CreateLine") + " returned nothing for (" + Ctx.N(x1) + ", " + Ctx.N(y1) + ") -> (" + Ctx.N(x2) + ", " + Ctx.N(y2) + ")");
            ISketchLine l = (ISketchLine)seg;
            SkLine h = new SkLine(); h.Owner = this; h.Seg = seg; h.Id = SkRead.SegId(seg); h.Construction = seg.ConstructionGeometry;
            h.Start = Pt((ISketchPoint)l.GetStartPoint2()); h.End = Pt((ISketchPoint)l.GetEndPoint2());
            Segs.Add(h); Grow(x1, y1); Grow(x2, y2);
            return h;
        }
        public SkLine Line(double x1, double y1, double x2, double y2) { return MakeLine(x1, y1, x2, y2, false); }
        // A construction line (centerline).
        public SkLine CLine(double x1, double y1, double x2, double y2) { return MakeLine(x1, y1, x2, y2, true); }
        // A line from one existing point to another (corner to corner, centre to centre): its ends are those points.
        public SkLine Line(SkPoint a, SkPoint b) { return Between(a, b, false); }
        public SkLine CLine(SkPoint a, SkPoint b) { return Between(a, b, true); }
        SkLine Between(SkPoint a, SkPoint b, bool construction)
        {
            if (a == null || b == null) Ctx.Fail("Line between points: a point is null");
            SkLine l = MakeLine(a.X, a.Y, b.X, b.Y, construction); Join(l, true, a); Join(l, false, b); return l;
        }

        // Sketch mm -> model mm, and back. FromModel fails for a point more than Sk.LengthTol (0.0005 mm) off the sketch plane: such a
        // point was meant for another plane (a wrong coordinate), while rounding in computed coordinates stays well inside it.
        public double[] ToModel(double x, double y) { return Xf.ToModel(x, y); }
        public double[] FromModel(double x, double y, double z)
        {
            double[] p = Xf.FromModel(x, y, z);
            if (Math.Abs(p[2]) > Sk.LengthTol) Ctx.Fail("model point (" + Ctx.N(x) + ", " + Ctx.N(y) + ", " + Ctx.N(z) + ") is " + Ctx.N(Math.Abs(p[2]), 8) + " mm off the plane of sketch '" + Name + "' (more than the " +
                Ctx.N(Sk.LengthTol, 6) + " mm Sk.LengthTol allows): it lies on another plane, so one of its coordinates is wrong for this sketch");
            return new double[] { p[0], p[1] };
        }

        // Relations in the sketch, dimensions not counted.
        public int RelationCount()
        {
            int n = 0; object[] rs = S.RelationManager.GetRelations(0) as object[];
            if (rs != null) foreach (object o in rs) { object dd = null; try { dd = ((ISketchRelation)o).GetDisplayDimension(); } catch { } if (dd == null) n++; }
            return n;
        }

        public SkCircle Circle(double cx, double cy, double diameter)
        {
            DrawMode(); if (!(diameter > 0)) Ctx.Fail("circle diameter must be positive (" + Ctx.N(diameter) + ")");
            ISketchSegment seg = Sm.CreateCircleByRadius(Ctx.M(cx), Ctx.M(cy), 0, Ctx.M(diameter / 2));
            if (seg == null) Ctx.Fail("CreateCircleByRadius returned nothing at (" + Ctx.N(cx) + ", " + Ctx.N(cy) + ")");
            SkCircle h = new SkCircle(); h.Owner = this; h.Seg = seg; h.Id = SkRead.SegId(seg); h.Diameter = diameter;
            h.Center = Pt((ISketchPoint)((ISketchArc)seg).GetCenterPoint2());
            Segs.Add(h); Grow(cx - diameter / 2, cy - diameter / 2); Grow(cx + diameter / 2, cy + diameter / 2);
            return h;
        }

        // A construction circle (a bolt circle, or a stand-in for a model hole: Coradial with its edge gives its centre to relate to).
        public SkCircle CCircle(double cx, double cy, double diameter)
        {
            SkCircle h = Circle(cx, cy, diameter); h.Seg.ConstructionGeometry = true; h.Construction = true;
            if (!h.Seg.ConstructionGeometry) Ctx.Fail("could not make circle " + h.Id + " construction geometry");
            return h;
        }

        public SkPoint Point(double x, double y)
        {
            DrawMode();
            ISketchPoint p = Sm.CreatePoint(Ctx.M(x), Ctx.M(y), 0) as ISketchPoint;
            if (p == null) Ctx.Fail("CreatePoint returned nothing at (" + Ctx.N(x) + ", " + Ctx.N(y) + ")");
            Grow(x, y); SkPoint h = Pt(p); h.Free = true; return h;
        }

        void Join(SkLine l, bool atStart, SkPoint target) { JoinAt(l, atStart, target); }

        // Four lines with shared corners and Horizontal / Vertical relations added by the library (not CreateCornerRectangle, whose
        // relations depend on user options 584 and 585).
        public SkRect CornerRect(double x1, double y1, double x2, double y2)
        {
            double xa = Math.Min(x1, x2), xb = Math.Max(x1, x2), ya = Math.Min(y1, y2), yb = Math.Max(y1, y2);
            if (xb - xa < 1e-9 || yb - ya < 1e-9) Ctx.Fail("rectangle (" + Ctx.N(x1) + ", " + Ctx.N(y1) + ") - (" + Ctx.N(x2) + ", " + Ctx.N(y2) + ") has no area");
            SkRect r = new SkRect();
            r.Bottom = Line(xa, ya, xb, ya); r.Right = Line(xb, ya, xb, yb); r.Top = Line(xb, yb, xa, yb); r.Left = Line(xa, yb, xa, ya);
            Join(r.Right, true, r.Bottom.End); Join(r.Top, true, r.Right.End); Join(r.Left, true, r.Top.End); Join(r.Left, false, r.Bottom.Start);
            r.BL = r.Bottom.Start; r.BR = r.Bottom.End; r.TR = r.Top.Start; r.TL = r.Top.End;
            Horizontal(r.Bottom); Horizontal(r.Top); Vertical(r.Left); Vertical(r.Right);
            return r;
        }

        // A corner rectangle plus two construction diagonals and a centre point on both, as SOLIDWORKS draws a center rectangle.
        public SkRect CenterRect(double cx, double cy, double w, double h)
        {
            SkRect r = CornerRect(cx - w / 2, cy - h / 2, cx + w / 2, cy + h / 2);
            r.Diagonal1 = CLine(r.BL.X, r.BL.Y, r.TR.X, r.TR.Y); Join(r.Diagonal1, true, r.BL); Join(r.Diagonal1, false, r.TR);
            r.Diagonal2 = CLine(r.BR.X, r.BR.Y, r.TL.X, r.TL.Y); Join(r.Diagonal2, true, r.BR); Join(r.Diagonal2, false, r.TL);
            r.Center = Point(cx, cy);
            Coincident(r.Center, r.Diagonal1); Coincident(r.Center, r.Diagonal2);
            return r;
        }

        internal SkPoint MidpointOf(SkLine l)
        {
            double[] c = l.Centroid(); SkPoint p = Point(c[0], c[1]); Midpoint(p, l); return p;
        }

        // ------------------------------------------------ A3 relations
        void Select(object[] ents)
        {
            Doc.ClearSelection2(true);
            foreach (object e in ents)
            {
                bool ok; SkPoint p = e as SkPoint; SkSeg s = e as SkSeg;
                if (p != null && p.IsOrigin) ok = Doc.Extension.SelectByID2("Point1@Origin", "EXTSKETCHPOINT", 0, 0, 0, true, 0, null, 0);
                else if (p != null) { ok = p.P.Select4(true, null); p.Free = false; }
                else if (s != null) ok = s.Seg.Select4(true, null);
                else if (e is SkRef) ok = ((SkRef)e).Select();
                else { Ctx.Fail("cannot select " + (e == null ? "null" : e.GetType().Name) + ": pass sketch handles (points, lines, circles) or s.Origin"); return; }
                if (!ok) Ctx.Fail("could not select " + e);
            }
        }
        static string Ids(object[] ents) { return string.Join(", ", ents.Select(e => e == null ? "null" : e.ToString()).ToArray()); }

        List<string> Keys() { List<string> k = new List<string>(); object[] rs = S.RelationManager.GetRelations(0) as object[]; if (rs != null) foreach (object o in rs) k.Add(SkRead.RelKey((ISketchRelation)o)); return k; }
        static List<string> Minus(List<string> a, List<string> b) { List<string> r = new List<string>(a); foreach (string x in b) r.Remove(x); return r; }
        void DeleteKeys(List<string> keys)
        {
            List<string> left = new List<string>(keys); object[] rs = S.RelationManager.GetRelations(0) as object[]; if (rs == null) return;
            foreach (object o in rs) { ISketchRelation r = (ISketchRelation)o; string k = SkRead.RelKey(r); if (left.Remove(k)) S.RelationManager.DeleteRelation((SketchRelation)o); }
        }

        void Rel(string sg, int expect, string label, params object[] ents) { RelOf(sg, new int[] { expect }, label, ents); }
        void RelOf(string sg, int[] expect, string label, object[] ents)
        {
            DrawMode();
            List<string> before = Keys();
            Select(ents); Doc.SketchAddConstraints(sg); Doc.ClearSelection2(true);
            List<string> added = Minus(Keys(), before);
            string what = label + " " + Ids(ents);
            if (added.Count == 0) Ctx.Fail(what + ": SOLIDWORKS added no relation (" + sg + "). " + NothingAdded(expect, ents) + " (the sketch is " + SkRead.StatusName(S.GetConstrainedStatus()) + ")");
            if (!added.Any(k => expect.Any(t => k.StartsWith(t + ":", StringComparison.Ordinal))))
            {
                DeleteKeys(added);
                Ctx.Fail(what + ": SOLIDWORKS added " + string.Join("; ", added.ToArray()) + " instead of a " + SkRead.RelName(expect[0]) + " relation; removed it again");
            }
            int st = S.GetConstrainedStatus();
            if (st >= 4)
            {
                DeleteKeys(added); int st2 = S.GetConstrainedStatus();
                Ctx.Fail(what + " over-defines the sketch (" + SkRead.StatusName(st) + "): it contradicts or repeats what other relations or dimensions already fix. Removed it again; the sketch is " + SkRead.StatusName(st2) + ".");
            }
        }

        // Why SOLIDWORKS added nothing: the same relation is already on these entities (the library's own creators add some), or the
        // sketch already holds what it says through other relations (a repeated relation adds nothing, PROBES P30).
        string NothingAdded(int[] types, object[] ents)
        {
            HashSet<string> own = new HashSet<string>(PointsNow().Keys); foreach (SkSeg s in Segs) own.Add(s.Id);
            List<string> want = new List<string>(); int outside = 0;
            foreach (object e in ents) { SkPoint p = e as SkPoint; SkSeg s = e as SkSeg; if (p != null && !p.IsOrigin) { Reread(p); want.Add(p.Id); } else if (s != null) want.Add(s.Id); else outside++; }
            want.Sort(StringComparer.Ordinal);
            object[] rs = S.RelationManager.GetRelations(0) as object[];
            if (rs != null) foreach (object o in rs)
            {
                ISketchRelation r = (ISketchRelation)o; int t = r.GetRelationType(); if (!types.Contains(t)) continue;
                object[] es = r.GetEntities() as object[]; List<string> ids = new List<string>(); int out2 = 0;
                if (es != null) foreach (object e in es) { string id = SkRead.EntityId(e, own, Name); if (SkRead.IsOutside(id)) out2++; else ids.Add(id); }
                ids.Sort(StringComparer.Ordinal);
                if (out2 == outside && ids.SequenceEqual(want))
                    return "The sketch already has this " + SkRead.RelName(t) + " relation on " + string.Join(", ", want.ToArray()) + (outside > 0 ? " and the outside entity" : "") +
                        ": the library adds it itself in some calls (Slot gives the axis of a slot drawn along sketch x or y Horizontal or Vertical, CornerRect and CenterRect give their sides H/V, Polyline and Path give every axis-aligned line H/V). Leave this call out";
            }
            return "The sketch already holds this through its other relations and dimensions, and a repeated relation adds nothing (PROBES P30), or the entities do not suit a " + SkRead.RelName(types[0]) +
                " relation. s.Report() lists the relations it has";
        }

        public void Horizontal(SkLine l) { Rel("sgHORIZONTAL2D", 4, "horizontal", l); }
        public void Horizontal(SkPoint a, SkPoint b) { Rel("sgHORIZONTALPOINTS2D", 25, "horizontal points", a, b); }
        // A sketch point level with a vertex of an earlier feature (s.Ref(vertex)), in this sketch's x direction (PROBES P97).
        public void Horizontal(SkPoint a, SkRef vertex) { NeedVertex(vertex, "Horizontal"); Rel("sgHORIZONTALPOINTS2D", 25, "horizontal points", a, vertex); }
        public void Vertical(SkLine l) { Rel("sgVERTICAL2D", 5, "vertical", l); }
        public void Vertical(SkPoint a, SkPoint b) { Rel("sgVERTICALPOINTS2D", 26, "vertical points", a, b); }
        // A sketch point in line with a vertex of an earlier feature (s.Ref(vertex)), in this sketch's y direction (PROBES P97).
        public void Vertical(SkPoint a, SkRef vertex) { NeedVertex(vertex, "Vertical"); Rel("sgVERTICALPOINTS2D", 26, "vertical points", a, vertex); }
        static void NeedVertex(SkRef r, string call) { if (r == null || !(r.E is IVertex)) Ctx.Fail(call + " with a model reference takes a vertex of an earlier feature (s.Ref(vertex)), not " + (r == null ? "null" : r.Id)); }
        static void NeedEdge(SkRef r, string call) { if (r == null || !(r.E is IEdge)) Ctx.Fail(call + " with a model reference takes an edge of an earlier feature (s.Ref(edge)), not " + (r == null ? "null" : r.Id)); }
        // A point on another point, or on a line, circle or arc.
        // Two points of this sketch become one point (merged, as SOLIDWORKS does when an end point is dragged onto another; no relation
        // is listed, PROBES P6); a point and the origin or a curve get a coincident relation.
        // Two points drawn at the same place read the same position whether SOLIDWORKS merged them or not, so the merge is checked in the
        // sketch's own point list: one of the two ids must be gone. A circle's centre and a CenterRect centre stayed two points, the circle
        // free, while the old position check passed (2026-12-12). When SOLIDWORKS does not merge, a coincident relation holds the two, and
        // when it takes none, horizontal and vertical point relations do; either way the line printed says which.
        // A vertex of an earlier feature (s.Ref(vertex)) on a sketch line or arc: the line, extended, passes through it (PROBES P97).
        public void Coincident(SkRef vertex, SkSeg curve)
        {
            NeedVertex(vertex, "Coincident"); if (curve == null) Ctx.Fail("Coincident(vertex, curve) needs a sketch line or arc");
            RelOf("sgCOINCIDENT", new int[] { 9 }, "coincident", new object[] { vertex, curve });
        }
        public void Coincident(SkPoint p, object pointOrCurve)
        {
            SkPoint q = pointOrCurve as SkPoint;
            if (q == null || p.IsOrigin || q.IsOrigin) { RelOf("sgCOINCIDENT", new int[] { 9, 42 }, "coincident", new object[] { p, pointOrCurve }); return; }
            DrawMode(); Reread(p); Reread(q); if (p.Id == q.Id) return;
            string pid = p.Id, qid = q.Id; Dictionary<string, ISketchPoint> was = PointsNow();
            Select(new object[] { p, q }); Doc.SketchAddConstraints("sgMERGEPOINTS"); Doc.ClearSelection2(true);
            Dictionary<string, ISketchPoint> now = PointsNow();
            bool pHere = now.ContainsKey(pid), qHere = now.ContainsKey(qid);
            // a handle whose id was not in the list before (a point renamed by an earlier merge) is judged by the count alone
            bool merged = was.ContainsKey(pid) && was.ContainsKey(qid) ? !(pHere && qHere) : now.Count < was.Count;
            if (merged)
            {
                // merged: both handles name the point that is left (one of the two, or a point new to the list)
                ISketchPoint kept = pHere ? now[pid] : qHere ? now[qid] : null;
                if (kept == null) { List<string> fresh = now.Keys.Where(k => !was.ContainsKey(k)).ToList(); if (fresh.Count == 1) kept = now[fresh[0]]; }
                if (kept == null) Ctx.Fail("coincident " + pid + ", " + qid + ": after the merge neither point is in the sketch's point list, and no single new point took their place");
                foreach (SkPoint h in new SkPoint[] { p, q }) { h.P = kept; h.Id = SkRead.PtId(kept); h.X = kept.X * 1000; h.Y = kept.Y * 1000; }
                int st = S.GetConstrainedStatus();
                if (st >= 4) Ctx.Fail("coincident " + pid + ", " + qid + " over-defines the sketch (" + SkRead.StatusName(st) + ")");
                return;
            }
            // not merged: a coincident relation, else the two points kept level and in line
            List<string> before = Keys();
            Select(new object[] { p, q }); Doc.SketchAddConstraints("sgCOINCIDENT"); Doc.ClearSelection2(true);
            List<string> added = Minus(Keys(), before);
            if (added.Any(k => k.StartsWith("9:", StringComparison.Ordinal) || k.StartsWith("42:", StringComparison.Ordinal)))
            {
                int st = S.GetConstrainedStatus();
                if (st >= 4) { DeleteKeys(added); Ctx.Fail("coincident " + pid + ", " + qid + " over-defines the sketch (" + SkRead.StatusName(st) + "): it contradicts or repeats what other relations or dimensions already fix. Removed it again."); }
                Ctx.Print("Coincident " + pid + ", " + qid + ": SOLIDWORKS did not merge the two points, so a coincident relation holds them.");
                return;
            }
            if (added.Count > 0) DeleteKeys(added);
            Horizontal(p, q); Vertical(p, q);
            Ctx.Print("Coincident " + pid + ", " + qid + ": SOLIDWORKS neither merged the two points nor took a coincident relation between them, so a horizontal and a vertical points relation hold them together.");
        }

        // The handle's id as SOLIDWORKS has it now (a merge elsewhere may have renamed its point).
        static void Reread(SkPoint h) { if (h == null || h.IsOrigin || h.P == null) return; try { h.Id = SkRead.PtId(h.P); } catch { } }

        // The sketch's points by id, as SOLIDWORKS lists them now (the origin is not among them, PROBES P5).
        Dictionary<string, ISketchPoint> PointsNow()
        {
            Dictionary<string, ISketchPoint> r = new Dictionary<string, ISketchPoint>();
            object[] ps = S.GetSketchPoints2() as object[];
            if (ps != null) foreach (object o in ps) { ISketchPoint x = o as ISketchPoint; if (x == null) continue; try { r[SkRead.PtId(x)] = x; } catch { } }
            return r;
        }
        public void Midpoint(SkPoint p, SkLine l) { Rel("sgATMIDDLE", 12, "midpoint", p, l); }
        // The midpoint of an edge of an earlier feature (s.Ref(edge)): the point follows the edge's length. If an earlier feature later
        // splits that edge (a notch, a cut), SOLIDWORKS moves the point to the middle of one piece with no error and no dangling relation
        // (PROBES P97), so use it only on a core edge nothing upstream can split; for "centred on the part", Symmetric about a plane or the
        // midpoint of a sketch line.
        public void Midpoint(SkPoint p, SkRef edge)
        {
            NeedEdge(edge, "Midpoint"); Rel("sgATMIDDLE", 12, "midpoint", p, edge);
            Ctx.Print("SKETCH NOTE: " + p.Id + " is at the midpoint of " + edge.Id + ": it stays centred only while nothing before this sketch splits that edge (PROBES P97)");
        }
        // b may be a model edge (s.Ref(edge)) in the calls that take object.
        public void Concentric(SkSeg a, object b) { Rel("sgCONCENTRIC", 10, "concentric", a, b); }
        public void Coradial(SkSeg a, object b) { Rel("sgCORADIAL", 28, "coradial", a, b); }
        public void Tangent(SkSeg a, object b) { Rel("sgTANGENT", 6, "tangent", a, b); }
        // Equal length or equal diameter; with more than two, each is made equal to the first.
        // As long as an edge of an earlier feature (s.Ref(edge)): a line takes the edge's length, an arc or circle its radius (PROBES P97).
        public void Equal(SkSeg a, SkRef edge) { NeedEdge(edge, "Equal"); Rel("sgSAMELENGTH", 14, "equal", a, edge); }
        public void Equal(params SkSeg[] segs) { if (segs.Length < 2) Ctx.Fail("Equal needs two or more entities"); for (int i = 1; i < segs.Length; i++) Rel("sgSAMELENGTH", 14, "equal", segs[0], segs[i]); }
        public void Parallel(SkLine a, object b) { Rel("sgPARALLEL", 7, "parallel", a, b); }
        public void Perpendicular(SkLine a, object b) { Rel("sgPERPENDICULAR", 8, "perpendicular", a, b); }
        public void Collinear(SkLine a, object b) { Rel("sgCOLINEAR", 27, "collinear", a, b); }
        // Two points (or two entities) symmetric about a centerline.
        public void Symmetric(object a, object b, SkLine centerline) { if (!centerline.Construction) Ctx.Fail("Symmetric needs a construction line (CLine) as the axis, not " + centerline.Id); Rel("sgSYMMETRIC", 11, "symmetric", a, b, centerline); }
        // A point where two lines cross, extended if they do not reach: sketch lines or edges of earlier features (s.Ref(edge), PROBES P97).
        public void AtIntersection(SkPoint p, object a, object b)
        {
            foreach (object e in new object[] { a, b }) if (!(e is SkLine) && !(e is SkRef && ((SkRef)e).E is IEdge)) Ctx.Fail("AtIntersection takes two lines: sketch lines or edges of earlier features (s.Ref(edge)), not " + (e == null ? "null" : e.ToString()));
            Rel("sgATINTERSECT", 13, "intersection", p, a, b);
        }
        public void Fix(object e)
        {
            if (AllowFix == null) Ctx.Fail("Fix(" + e + ") is refused (R2): locate it from the origin, a plane or other geometry. If a Fixed relation is really intended, begin the sketch with allowFix: \"reason\".");
            Rel("sgFIXED", 17, "fixed", e);
        }

        // ------------------------------------------------ A4 dimensions
        static double[] CentroidOf(object[] ents)
        {
            double x = 0, y = 0; int n = 0;
            foreach (object e in ents)
            {
                SkPoint p = e as SkPoint; SkSeg s = e as SkSeg;
                if (p != null) { x += p.X; y += p.Y; n++; } else if (s != null) { double[] c = s.Centroid(); x += c[0]; y += c[1]; n++; }
                else if (e is SkRef) { x += ((SkRef)e).X; y += ((SkRef)e).Y; n++; }
            }
            return n == 0 ? new double[] { 0, 0 } : new double[] { x / n, y / n };
        }

        // Text position (sketch mm): 8 mm outside the drawn extent on the side nearest the measured entities, each further dimension on
        // that side 6 mm beyond the last (R13). orient: "h" above/below, "v" left/right, "a" the nearest side.
        double[] Place(string orient, double[] c)
        {
            if (double.IsInfinity(minX)) { minX = maxX = c[0]; minY = maxY = c[1]; }
            Dictionary<string, double> gap = new Dictionary<string, double>();
            if (orient != "v") { gap["top"] = maxY - c[1]; gap["bottom"] = c[1] - minY; }
            if (orient != "h") { gap["right"] = maxX - c[0]; gap["left"] = c[0] - minX; }
            string side = gap.OrderBy(kv => kv.Value).First().Key;
            int k; sideUse.TryGetValue(side, out k); sideUse[side] = k + 1; double off = 8 + 6 * k;
            switch (side)
            {
                case "top": return new double[] { c[0], maxY + off };
                case "bottom": return new double[] { c[0], minY - off };
                case "right": return new double[] { maxX + off, c[1] };
                default: return new double[] { minX - off, c[1] };
            }
        }

        void DeleteDim(IDisplayDimension dd)
        {
            try { Doc.ClearSelection2(true); ((IAnnotation)dd.GetAnnotation()).Select3(false, null); Doc.EditDelete(); } catch { }
            Doc.ClearSelection2(true);
        }

        // kind: 0 AddDimension2, 1 horizontal, 2 vertical, 3 diameter, 4 radial.
        SkDim AddDim(int kind, string name, double expect, double[] at, string measures, params object[] ents)
        {
            Open(); Sk.CheckDimName(name); CheckNotAuto(name);
            foreach (SkDim e in Dims) if (e.Name == name) Ctx.Fail("this sketch already has a dimension named " + name);
            if (Sm.AddToDB) Sm.AddToDB = false; // dimensions are created with AddToDB off (PROBES P6)
            try
            {
                Select(ents);
                double[] q = Xf.ToModel(at[0], at[1]); double x = Ctx.M(q[0]), y = Ctx.M(q[1]), z = Ctx.M(q[2]);
                object o = kind == 1 ? Doc.AddHorizontalDimension2(x, y, z) : kind == 2 ? Doc.AddVerticalDimension2(x, y, z) : kind == 3 ? Doc.AddDiameterDimension2(x, y, z) :
                    kind == 4 ? Doc.AddRadialDimension2(x, y, z) : Doc.AddDimension2(x, y, z);
                Doc.ClearSelection2(true);
                IDisplayDimension dd = o as IDisplayDimension;
                if (dd == null) Ctx.Fail("SOLIDWORKS did not create dimension " + name + " (" + measures + ")");
                IDimension d = dd.GetDimension2(0);
                int st = S.GetConstrainedStatus();
                if (d.DrivenState == 1 || st >= 4)
                {
                    DeleteDim(dd);
                    Ctx.Fail("dimension " + name + " (" + measures + ") would over-define the sketch: what it measures is already fixed by other relations or dimensions. Removed it again; the sketch is " + SkRead.StatusName(S.GetConstrainedStatus()) + ".");
                }
                d.Name = name;
                if (d.FullName == null || !d.FullName.StartsWith(name + "@", StringComparison.Ordinal)) { DeleteDim(dd); Ctx.Fail("could not name the dimension " + name + " (SOLIDWORKS calls it " + d.FullName + ")"); }
                bool ang; double v = SkRead.DimValue(d, dd, out ang);
                double gap = double.IsNaN(expect) ? 0 : Math.Abs(v - expect), tol = Sk.Tol(ang); string unit = ang ? " deg" : " mm";
                if (gap > tol)
                {
                    DeleteDim(dd);
                    string head = "dimension " + name + " measures " + Ctx.NApart(v, expect) + " but " + Ctx.N(expect) + " was expected";
                    // an angle is one of two between the lines; say which one was measured when the other is the expected one (Angle, supplement)
                    if (ang && Math.Abs(v - (180 - expect)) <= tol)
                        Ctx.Fail(head + ": Angle measures between the rays from where the two lines meet towards the middle of each line, " + Ctx.N(v) + " deg here, and " + Ctx.N(expect) +
                            " deg is the other angle between them (180 - " + Ctx.N(v) + "). Pass supplement: true to dimension that one, or expect " + Ctx.N(v) + " if this is the angle you mean");
                    Ctx.Fail(head + ": the geometry was drawn at the wrong size (" + Ctx.N(gap, 8) + unit + " off; up to " + Ctx.N(tol, 6) + unit + " counts as rounding, Sk." + (ang ? "AngleTol" : "LengthTol") + ")");
                }
                SkDim h = new SkDim(); h.Owner = this; h.D = d; h.DD = dd; h.Name = name; h.Value = v; h.Adopted = double.IsNaN(expect); h.IsAngle = ang; h.Measures = measures; h.Kind = kind; h.Ents = ents;
                if (gap > 1e-6) h.SnapTo = expect; // drawn off by rounding only: Close sets the exact value
                Dims.Add(h); return h;
            }
            finally { if (!Closed && Sm.ActiveSketch != null) Sm.AddToDB = true; }
        }

        public SkDim Length(SkLine l, string name, double expect = double.NaN)
        {
            string o = l.IsHorizontal ? "h" : l.IsVertical ? "v" : "a";
            return AddDim(0, name, expect, Place(o, l.Centroid()), "length of " + l.Id, l);
        }
        // The shortest distance between two entities (points, lines, circle centres). Two lines must be parallel: between two lines that
        // are not, AddDimension2 makes an angle.
        public SkDim Dist(object a, object b, string name, double expect = double.NaN)
        {
            SkLine la = a as SkLine, lb = b as SkLine;
            if (la != null && lb != null && !AreParallel(la, lb))
                Ctx.Fail("dimension " + name + ": Dist between two lines measures the gap between parallel lines, and " + la.Id + " and " + lb.Id + " are not parallel, so SOLIDWORKS would make an angle. " +
                    "Use Angle(" + la.Id + ", " + lb.Id + ", ...) for the angle, or pass a point for the distance (a line's Start or End, path.Points[i]; path[i] is a segment).");
            object[] e = { a, b }; return AddDim(0, name, expect, Place("a", CentroidOf(e)), "distance " + a + " to " + b, a, b);
        }
        public SkDim DistH(object a, object b, string name, double expect = double.NaN) { AxisCheck(a, 0, name); AxisCheck(b, 0, name); ZeroCheck(a, b, 0, name); object[] e = { a, b }; return AddDim(1, name, expect, Place("h", CentroidOf(e)), "horizontal distance " + a + " to " + b, a, b); }
        public SkDim DistV(object a, object b, string name, double expect = double.NaN) { AxisCheck(a, 1, name); AxisCheck(b, 1, name); ZeroCheck(a, b, 1, name); object[] e = { a, b }; return AddDim(2, name, expect, Place("v", CentroidOf(e)), "vertical distance " + a + " to " + b, a, b); }
        static bool AreParallel(SkLine a, SkLine b)
        {
            double ax = a.End.X - a.Start.X, ay = a.End.Y - a.Start.Y, bx = b.End.X - b.Start.X, by = b.End.Y - b.Start.Y;
            double la = Math.Sqrt(ax * ax + ay * ay), lb = Math.Sqrt(bx * bx + by * by);
            return la < 1e-12 || lb < 1e-12 || Math.Abs(ax * by - ay * bx) / (la * lb) < 1e-6; // within a microradian: the solver's rounding
        }
        // DistH and DistV measure along one sketch axis, so a line counts only when it runs across that axis (a vertical line for DistH).
        // A horizontal distance to any other line has no single value, so whatever SOLIDWORKS measures is not what the script meant (a
        // path's segment passed for its point over-defined a sketch, 2026-12-12).
        static void AxisCheck(object e, int axis, string name)
        {
            SkLine l = e as SkLine; if (l == null) return;
            double dx = Math.Abs(l.End.X - l.Start.X), dy = Math.Abs(l.End.Y - l.Start.Y), len = Math.Sqrt(dx * dx + dy * dy);
            if ((axis == 0 ? dx : dy) <= 1e-6 * Math.Max(len, 1)) return; // across the axis, within a microradian
            Ctx.Fail("dimension " + name + ": " + (axis == 0 ? "DistH measures along sketch x" : "DistV measures along sketch y") + ", and " + l.Id + " is a line that is not " + (axis == 0 ? "vertical" : "horizontal") +
                ", so the " + (axis == 0 ? "horizontal" : "vertical") + " distance to it has no single value. Pass a point instead: " + l.Id + ".Start or " + l.Id + ".End, or path.Points[i] (path[i] is the path's i-th segment, not a point).");
        }
        // SOLIDWORKS refuses a 0 mm horizontal or vertical dimension (AddHorizontalDimension2 returns nothing): say what to do instead.
        void ZeroCheck(object a, object b, int axis, string name)
        {
            double[] p = PosOf(a), q = PosOf(b); if (p == null || q == null || Math.Abs(p[axis] - q[axis]) > 1e-9) return;
            Ctx.Fail("dimension " + name + ": " + a + " and " + b + " are " + (axis == 0 ? "vertically" : "horizontally") + " in line, so the " + (axis == 0 ? "horizontal" : "vertical") +
                " distance is 0 and SOLIDWORKS will not create it. Use s." + (axis == 0 ? "Vertical" : "Horizontal") + "(" + a + ", " + b + ") to keep them in line instead.");
        }
        static double[] PosOf(object e)
        {
            SkPoint p = e as SkPoint; if (p != null) return new double[] { p.X, p.Y };
            SkRef r = e as SkRef; if (r != null && r.IsVertex) return new double[] { r.X, r.Y };
            return null;
        }
        public SkDim Dia(SkCircle c, string name, double expect = double.NaN)
        {
            double r = c.Diameter / 2 + 5; double[] at = { c.Center.X + r * 0.7071, c.Center.Y + r * 0.7071 };
            return AddDim(3, name, expect, at, "diameter of " + c.Id, c);
        }
        public SkDim Rad(SkSeg arc, string name, double expect = double.NaN)
        {
            double[] c = arc.Centroid(); double r = 5; SkCircle ci = arc as SkCircle; if (ci != null) r += ci.Diameter / 2;
            SkArc ar = arc as SkArc;
            if (ar != null) { double dx = c[0] - ar.Center.X, dy = c[1] - ar.Center.Y, l = Math.Sqrt(dx * dx + dy * dy); if (l > 1e-9) return AddDim(4, name, expect, new double[] { c[0] + 5 * dx / l, c[1] + 5 * dy / l }, "radius of " + arc.Id, arc); }
            return AddDim(4, name, expect, new double[] { c[0] + r * 0.7071, c[1] + r * 0.7071 }, "radius of " + arc.Id, arc);
        }
        // The angle between two lines, as one of the two angles they make: SOLIDWORKS measures the angle on the side where the text is.
        // By default the text sits on the bisector of the rays from where the lines meet (extended if need be) towards the middle of each
        // line, so the angle is the one between those rays: for two lines that meet end to end, the angle inside the corner, between the
        // lines as drawn. supplement: true puts the text between a's ray and the opposite of b's ray, so the angle is the other one,
        // 180 minus that (a ledge's tilt from the wall's extension rather than the corner between ledge and wall).
        public SkDim Angle(SkLine a, SkLine b, string name, double expect = double.NaN, bool supplement = false)
        {
            // text 10 mm from the intersection, along the bisector towards the two lines' midpoints
            double[] ca = a.Centroid(), cb = b.Centroid();
            double dax = a.End.X - a.Start.X, day = a.End.Y - a.Start.Y, dbx = b.End.X - b.Start.X, dby = b.End.Y - b.Start.Y, den = dax * dby - day * dbx;
            if (Math.Abs(den) < 1e-12) Ctx.Fail("Angle: " + a.Id + " and " + b.Id + " are parallel");
            double t = ((b.Start.X - a.Start.X) * dby - (b.Start.Y - a.Start.Y) * dbx) / den; double vx = a.Start.X + t * dax, vy = a.Start.Y + t * day;
            double ux = ca[0] - vx, uy = ca[1] - vy, wx = cb[0] - vx, wy = cb[1] - vy, ul = Math.Sqrt(ux * ux + uy * uy), wl = Math.Sqrt(wx * wx + wy * wy);
            if (supplement)
            {
                // b's ray turned round; a ray of zero length (a line's middle on the meeting point) takes the line's own direction
                if (ul <= 0) { ux = dax; uy = day; ul = Math.Sqrt(dax * dax + day * day); }
                if (wl <= 0) { wx = dbx; wy = dby; wl = Math.Sqrt(dbx * dbx + dby * dby); }
                wx = -wx; wy = -wy;
            }
            double bx = (ul > 0 ? ux / ul : 0) + (wl > 0 ? wx / wl : 0), by = (ul > 0 ? uy / ul : 0) + (wl > 0 ? wy / wl : 0), bl = Math.Sqrt(bx * bx + by * by);
            double[] at = bl > 1e-9 ? new double[] { vx + 10 * bx / bl, vy + 10 * by / bl } : new double[] { vx + 10, vy + 10 };
            return AddDim(0, name, expect, at, "angle " + a.Id + " to " + b.Id + (supplement ? ", the supplement" : ""), a, b);
        }

        // ------------------------------------------------ A5 / A6
        public SkSketch For(Sk.Use use) { Usage = use; return this; }

        public string Report()
        {
            string t = string.Join("\n", SkRead.Describe(Doc, F, true).ToArray()); Ctx.Print(t); return t;
        }

        bool HasRelation(int type)
        {
            object[] rs = S.RelationManager.GetRelations(0) as object[]; if (rs == null) return false;
            foreach (object o in rs) if (((ISketchRelation)o).GetRelationType() == type) return true; return false;
        }

        // Verifies the sketch (R2, R3, R4, then R1: an under-defined sketch fails with the list of what is still free, A8; R17), works out
        // the intent notes, closes it, names it, writes the parameter links, and prints one summary line and the notes.
        // allowUnderDefined: the reason an under-defined sketch is acceptable (stored in the part as a waiver, with what is free).
        public IFeature Close(string allowUnderDefined = null)
        {
            Open();
            if (AllowFix == null && HasRelation(17)) Ctx.Fail("sketch '" + Name + "' has a Fixed relation (R2) and was not begun with allowFix");
            bool hasFix = AllowFix != null && HasRelation(17);
            int dangling = 0; try { dangling = S.RelationManager.GetRelationsCount(1); } catch { }
            if (dangling > 0) { Report(); Ctx.Fail("sketch '" + Name + "' has " + dangling + " dangling relation(s) (R3); its report is in the output"); }
            int st = S.GetConstrainedStatus();
            if (st >= 4) { Report(); Ctx.Fail("sketch '" + Name + "' is " + SkRead.StatusName(st) + " (R3); its report is in the output"); }
            if (Usage != Sk.Use.Any)
            {
                int type = Usage == Sk.Use.Boss ? 3 : Usage == Sk.Use.Revolve ? 6 : 11, open = 0, closed = 0;
                int r = S.CheckFeatureUse(type, ref open, ref closed);
                if (r != 0) Ctx.Fail("sketch '" + Name + "' cannot make a " + Usage + " feature (CheckFeatureUse " + r + ": " + SkRead.CheckUseName(r) + ") (R4)");
                if (Usage != Sk.Use.Cut && closed == 0) Ctx.Fail("sketch '" + Name + "' has no closed contour for a " + Usage + " (" + open + " open contours) (R4)");
            }
            CheckNoAutoDims();
            SkFree waived = null;
            if (st != 3)
            {
                // R1: say exactly what is still free (A8); never fill it automatically
                SkFree free = FindFree(Sk.AnalysisBudgetS);
                if (allowUnderDefined == null)
                {
                    Ctx.Print(free.Text());
                    List<string> what = free.Items.Select(x => x.What).ToList();
                    Ctx.Fail("sketch '" + Name + "' is " + SkRead.StatusName(st) + " (R1): " + (free.Exact ? "" : "at least ") + free.Count + (free.Count == 1 ? " degree of freedom is" : " degrees of freedom are") + " free" +
                        (free.Count > 0 ? " (" + free.Groups() + "): " + string.Join("; ", what.Take(6).ToArray()) + (what.Count > 6 ? "; and " + (what.Count - 6) + " more" : "") : "") +
                        ". Decide what each one means for the design and add the relation or named dimension that says it (the list, with what might hold each, is in the output: 'Missing in'), or Close(allowUnderDefined: \"reason\")");
                }
                waived = free;
            }
            List<string> notes = Notes();
            if (Sk.StrictIntent && notes.Count > 0) Ctx.Fail("sketch '" + Name + "' has " + notes.Count + " intent note(s) and Sk.StrictIntent is on: " + string.Join(" | ", notes.ToArray()));

            Sm.AddToDB = oldAddToDB; Sm.AutoInference = oldInfer;
            Sk.ShowDrawn(Doc);
            Sm.InsertSketch(true);
            if (Doc.SketchManager.ActiveSketch != null) Ctx.Fail("sketch '" + Name + "' did not close");
            Closed = true; Sk.Active = null;
            if (F.Name != Name) F.Name = Name;
            if (F.Name != Name) Ctx.Fail(Sk.NameRefused(Doc, F, Name, "sketch"));

            // A size drawn off its expected value by rounding only (within Sk.LengthTol / AngleTol, AddDim) is set to the exact value now,
            // with the call the rough takeover below uses, so the sketch states what the script stated (2026-12-12: 15.0001 deg for 15).
            // A bound dimension needs none: its link sets the exact value at the next rebuild (Par.Bind takes rounding).
            foreach (SkDim d in Dims)
            {
                if (d.Bound != null || d.IsDriven || double.IsNaN(d.SnapTo)) continue;
                bool a0; double was0 = SkRead.DimValue(d.D, d.DD, out a0); string u0 = d.IsAngle ? " deg" : " mm";
                try { d.D.SetSystemValue3(d.IsAngle ? d.SnapTo * Math.PI / 180.0 : d.SnapTo / 1000.0, 1, null); Doc.EditRebuild3(); } catch { }
                double now0 = SkRead.DimValue(d.D, d.DD, out a0);
                if (Math.Abs(now0 - d.SnapTo) <= 1e-6) { d.Value = d.SnapTo; Ctx.Print("SET " + d.Name + " " + Ctx.NApart(was0, d.SnapTo) + " -> " + Ctx.N(d.SnapTo) + u0 + ": drawn off the expected size by rounding only (Sk." + (d.IsAngle ? "AngleTol" : "LengthTol") + ")"); }
                else Ctx.Print("SKETCH NOTE: " + d.Name + " stays " + Ctx.NApart(now0, d.SnapTo) + u0 + ": SOLIDWORKS did not take the exact " + Ctx.N(d.SnapTo) + u0 + " (rounding only, within Sk." + (d.IsAngle ? "AngleTol" : "LengthTol") + ")");
            }

            List<string> bound = new List<string>();
            // In a sketch traced from a rough sketch (A9), a dimension that took the drawn size gives way to its parameter: the takeover
            // redraws at true size (M6), so moving the geometry is the point there. Everywhere else Par.Bind refuses a move (t18, 2026-12-11).
            foreach (SkDim d in Dims)
                if (d.Bound != null && Traced && d.Adopted)
                {
                    double want = Par.Eval(Par.Rhs(d.Bound)); bool a2; double was = SkRead.DimValue(d.D, d.DD, out a2);
                    if (Math.Abs(want - was) > 1e-6)
                    {
                        d.D.SetSystemValue3(d.IsAngle ? want * Math.PI / 180.0 : want / 1000.0, 1, null); Doc.EditRebuild3();
                        Ctx.Print("MOVED " + d.Name + " " + Ctx.N(was) + " -> " + Ctx.N(want) + (d.IsAngle ? " deg" : " mm") + ": the drawn size gives way to " + Par.Rhs(d.Bound) + " (rough takeover)");
                    }
                }
            foreach (SkDim d in Dims) if (d.Bound != null) { Par.Bind(d.FullName, d.Bound); bound.Add(d.Name + " = " + Par.Rhs(d.Bound)); }
            if (bound.Count > 0) Doc.EditRebuild3();
            ISketch after = F.GetSpecificFeature2() as ISketch; int st2 = after == null ? 1 : after.GetConstrainedStatus();
            if (allowUnderDefined == null && st2 != 3) Ctx.Fail("after linking its parameters sketch '" + Name + "' is " + SkRead.StatusName(st2));
            List<string> waivers = new List<string>();
            if (allowUnderDefined != null) waivers.Add("under-defined accepted: " + allowUnderDefined + (waived == null ? "" : "; " + waived.Count + " degree(s) of freedom free: " + waived.Short()));
            if (hasFix) waivers.Add("fixed accepted: " + AllowFix);
            if (waivers.Count > 0)
                try { ICustomPropertyManager pm = Doc.Extension.get_CustomPropertyManager(""); pm.Add3("swmcp_waiver:" + Name, 30, string.Join(" | ", waivers.ToArray()), 1); } catch { }

            int segs = 0, rels = 0; object[] so = after == null ? null : after.GetSketchSegments() as object[]; if (so != null) segs = so.Length;
            object[] ro = after == null ? null : after.RelationManager.GetRelations(0) as object[];
            if (ro != null) foreach (object o in ro) { object dd = null; try { dd = ((ISketchRelation)o).GetDisplayDimension(); } catch { } if (dd == null) rels++; }
            List<string> dimText = new List<string>();
            foreach (SkDim d in Dims) dimText.Add(d.Name + (d.Bound != null ? " = " + Par.Rhs(d.Bound) : " " + Ctx.N(d.Value) + (d.IsAngle ? " deg" : " mm")));
            Ctx.Print("Sketch '" + Name + "'" + (Editing ? " (edited)" : "") + ": " + SkRead.StatusName(st2).ToLowerInvariant() + (allowUnderDefined != null && st2 != 3 ? " (WAIVED: " + allowUnderDefined + ")" : "") + ", " + segs + " segments, " + rels + " relations, " + Dims.Count + " dimensions" +
                (dimText.Count > 0 ? " (" + string.Join(", ", dimText.ToArray()) + ")" : "") + ".");
            if (waived != null && st2 != 3) Ctx.Print("SKETCH NOTE: waived with " + (waived.Exact ? "" : "at least ") + waived.Count + " degree(s) of freedom free: " + waived.Short() + " (R1)");
            foreach (string n in notes) Ctx.Print("SKETCH NOTE: " + n);
            return F;
        }

        // Soft rules (R7, R9, R10, R19, R20, R22, R23): printed, fatal only with Sk.StrictIntent.
        List<string> Notes()
        {
            List<string> r = new List<string>();
            int segs = Segs.Count; if (segs > 25) r.Add("'" + Name + "' has " + segs + " segments; one purpose per sketch reads better (R9)");
            foreach (IGrouping<string, SkDim> g in Dims.Where(d => d.Bound == null && !d.Linked && !d.IsDriven).GroupBy(d => (d.IsAngle ? "a" : "l") + Ctx.N(double.IsNaN(d.SnapTo) ? d.Value : d.SnapTo)))
                if (g.Count() > 1) r.Add(string.Join(" and ", g.Select(d => d.Name).ToArray()) + " are all " + g.Key.Substring(1) + (g.First().IsAngle ? " deg" : " mm") + " and not linked; if they are the same size by intent, use Equal or one parameter (R7)");
            List<SkCircle> circles = Segs.OfType<SkCircle>().Where(c => !c.Construction).ToList();
            foreach (IGrouping<string, SkCircle> g in circles.GroupBy(c => Ctx.N(c.Diameter)))
                if (g.Count() >= 3 && !HasRelation(14)) r.Add(g.Count() + " circles of " + g.Key + " mm with no Equal relation: repeated holes read better as one hole and a pattern (R10)");
            r.AddRange(IntentNotes());
            return r;
        }
    }
}
