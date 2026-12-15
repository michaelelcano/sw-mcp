# Phase 12 MR5 and MR12 (2026-12-14): sketch relations to the geometry of earlier features, and Replace in an edited sketch.
# A block 100 (X) x 20 (Y) x 60 (Z) on the Top Plane, centred on the origin, block_w and block_d bound to parameters, with a 20 mm
# through hole at x = -25. A sketch 'Snaps' on its top face (sketch x = model +X, sketch y = model -Z) ties points and lines to the
# block's edges and vertices with every relation PROBES P97 found accepted:
#  - Midpoint(point, s.Ref(edge)), Equal(line, s.Ref(edge)), Horizontal and Vertical(point, s.Ref(vertex)),
#    Coincident(s.Ref(vertex), line), AtIntersection(point, s.Ref(edge), s.Ref(edge)), Collinear(line, s.Ref(edge)),
#    Tangent(line, s.Ref(circular edge));
#  - the wrong kind of reference is refused with the way out (a vertex to Midpoint, an edge to Horizontal);
#  - change test: block 140 x 80, and every snapped entity follows with no dangling relation;
#  - Replace (P98): the block's front line replaced in 'Block profile', the snaps keep their references (0 dangling, no rebuild
#    problem), the dimension stays, the lost Horizontal is named; Delete in an edited sketch points at Replace.
# Needs the in-process host (sw_session load_host). Scratch part t35.SLDPRT in <work_dir>\tests, closed without saving at the end.
import ntpath

from host import work

OUT = work("tests")
PART = ntpath.join(OUT, "t35.SLDPRT")

MEMBERS = r"""
static string Dump(string sketchName)
{
    IModelDoc2 d = Ctx.Model(); ISketch sk = (ISketch)Sk.Feature(d, sketchName).GetSpecificFeature2();
    IMathUtility mu = (IMathUtility)Ctx.App.GetMathUtility(); IMathTransform t = (IMathTransform)sk.ModelToSketchTransform.Inverse();
    Func<ISketchPoint, string> P = p => { double[] a = (double[])((IMathPoint)((IMathPoint)mu.CreatePoint(new double[] { p.X, p.Y, 0 })).MultiplyTransform(t)).ArrayData; return "(" + Ctx.N(a[0] * 1000) + ", " + Ctx.N(a[1] * 1000) + ", " + Ctx.N(a[2] * 1000) + ")"; };
    List<string> o = new List<string>();
    foreach (object so in (object[])sk.GetSketchSegments() ?? new object[0]) { ISketchLine l = so as ISketchLine; if (l != null) o.Add("line " + P((ISketchPoint)l.GetStartPoint2()) + "-" + P((ISketchPoint)l.GetEndPoint2()) + " len " + Ctx.N(((ISketchSegment)so).GetLength() * 1000)); }
    foreach (object po in (object[])sk.GetSketchPoints2() ?? new object[0]) o.Add("pt " + P((ISketchPoint)po));
    object[] dg = (object[])sk.RelationManager.GetRelations(1);
    return sketchName + ": " + string.Join("; ", o.ToArray()) + "; dangling " + (dg == null ? 0 : dg.Length) + ", broken " + sk.RelationManager.GetRelationsCount(6);
}
static IVertex V(double x, double y, double z) { foreach (object fo in (object[])((IPartDoc)Ctx.Model()).GetBodies2(0, true)) foreach (object eo in (object[])((IBody2)fo).GetVertices()) { double[] p = (double[])((IVertex)eo).GetPoint(); if (Math.Abs(p[0] * 1000 - x) < 0.01 && Math.Abs(p[1] * 1000 - y) < 0.01 && Math.Abs(p[2] * 1000 - z) < 0.01) return (IVertex)eo; } Ctx.Fail("no vertex at " + x + ", " + y + ", " + z); return null; }
static double[] At(SkSketch k, double x, double y, double z) { return k.FromModel(x, y, z); }
"""

BASE = r"""
Par.Set("block_w", 100, note: "block width, along X");
Par.Set("block_d", 60, note: "block depth, along Z");
SkSketch s = Sk.Begin("Top Plane", "Block profile").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 100, 60);
s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "block_w", 100).Bind("block_w");
s.Length(r.Left, "block_d", 60).Bind("block_d");
s.Close();
Ft.Extrude("Block", "Block profile", Ft.Blind(20));
SkSketch h = Sk.Begin(Pick.Face(0, 1, 0), "Hole profile").For(Sk.Use.Cut);
double[] c = h.FromModel(-25, 20, 0);
SkCircle ci = h.Circle(c[0], c[1], 20);
h.Horizontal(ci.Center, h.Origin);
h.Dia(ci, "hole_d", 20);
h.Dist(ci.Center, h.Ref("Right Plane"), "hole_x", 25);
h.Close();
Ft.Cut("Hole", "Hole profile", Ft.ThroughAll());
"""

SNAPS = r"""
IEdge front = Pick.EdgeAt(0, 20, 30), right = Pick.EdgeAt(50, 20, 0), hole = Pick.EdgeAt(-15, 20, 0);
IVertex fr = V(50, 20, 30), bl = V(-50, 20, -30);
SkSketch k = Sk.Begin(Pick.Face(0, 1, 0), "Snaps").For(Sk.Use.Any);
double[] a;
a = At(k, 5, 20, 27); SkPoint pm = k.Point(a[0], a[1]); k.Midpoint(pm, k.Ref(front));
double[] e1 = At(k, -20, 20, 0), e2 = At(k, 10, 20, 0); SkLine le = k.Line(e1[0], e1[1], e2[0], e2[1]); k.Equal(le, k.Ref(right));
a = At(k, 20, 20, 10); SkPoint ph = k.Point(a[0], a[1]); k.Horizontal(ph, k.Ref(fr));
a = At(k, 30, 20, -10); SkPoint pv = k.Point(a[0], a[1]); k.Vertical(pv, k.Ref(fr));
double[] t1 = At(k, -40, 20, -10), t2 = At(k, -10, 20, 20); SkLine lt = k.Line(t1[0], t1[1], t2[0], t2[1]); k.Coincident(k.Ref(bl), lt);
a = At(k, 40, 20, 20); SkPoint pi = k.Point(a[0], a[1]); k.AtIntersection(pi, k.Ref(front), k.Ref(right));
double[] c1 = At(k, -30, 20, 25), c2 = At(k, 30, 20, 26); SkLine lc = k.Line(c1[0], c1[1], c2[0], c2[1]); k.Collinear(lc, k.Ref(front));
double[] g1 = At(k, -40, 20, -12), g2 = At(k, -10, 20, -11); SkLine lg = k.Line(g1[0], g1[1], g2[0], g2[1]); k.Tangent(lg, k.Ref(hole));
try { k.Midpoint(pv, k.Ref(fr)); } catch (Exception x) { print("refused: " + x.Message); }
try { k.Horizontal(pv, k.Ref(front)); } catch (Exception x) { print("refused: " + x.Message); }
k.Close(allowUnderDefined: "t35 tests relations to model geometry; the lines keep free lengths");
print(Dump("Snaps"));
"""

CHANGE = r"""
Par.Set("block_w", 140); Par.Set("block_d", 80);
"""

DUMP = r"""
print(Dump("Snaps"));
"""

REPLACE = r"""
SkSketch s = Sk.Edit("Block profile");
SkLine front = null;
foreach (object e in s.Entities) { SkLine l = e as SkLine; if (l == null || l.Construction) continue; double[] p = s.ToModel(l.Start.X, l.Start.Y), q = s.ToModel(l.End.X, l.End.Y); if (Math.Abs(p[2] - 40) < 0.01 && Math.Abs(q[2] - 40) < 0.01) front = l; }
SkLine nl = s.Line(front.Start, front.End);
s.Replace(front, nl);
s.Horizontal(nl);
s.Close();
"""

DELETE_HINT = r"""
SkSketch s = Sk.Edit("Snaps");
SkLine lc = null;
foreach (object e in s.Entities) { SkLine l = e as SkLine; if (l == null) continue; double[] p = s.ToModel(l.Start.X, l.Start.Y), q = s.ToModel(l.End.X, l.End.Y); if (Math.Abs(p[2] - 40) < 0.01 && Math.Abs(q[2] - 40) < 0.01) lc = l; }
s.Delete(lc);
s.Close(allowUnderDefined: "t35 tests relations to model geometry; the lines keep free lengths");
"""

STEPS = [
    ("sw_session", {"action": "load_host"}),
    ("expect_error", False),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": BASE, "render": False}),
    ("expect_error", False),
    ("expect", "volume 0 -> 120000 mm3"),

    ("sw_exec", {"code": SNAPS, "members": MEMBERS, "render": False}),
    ("expect_error", False),
    ("expect", "SKETCH NOTE: "),
    ("expect", "it stays centred only while nothing before this sketch splits that edge (PROBES P97)"),
    ("expect", "refused: Midpoint with a model reference takes an edge of an earlier feature (s.Ref(edge))"),
    ("expect", "refused: Horizontal with a model reference takes a vertex of an earlier feature (s.Ref(vertex))"),
    ("expect", "pt (0, 20, 30)"),       # midpoint of the front edge
    ("expect", "len 60"),               # equal to the right edge
    ("expect", "pt (20, 20, 30)"),      # level with the front-right vertex
    ("expect", "pt (50, 20, -10)"),     # in line with it
    ("expect", "pt (50, 20, 30)"),      # where the front and right edges meet
    ("expect_re", r"line \(-30, 20, 30\)-\([0-9.]+, 20, 30\)"),   # collinear with the front edge
    ("expect", "dangling 0, broken 0"),

    ("sw_exec", {"code": CHANGE, "render": False}),
    ("expect_error", False),
    ("expect", "bounding box 100 x 20 x 60 mm, from (-50, 0, -30) to (50, 20, 30) -> 140 x 20 x 80 mm"),
    ("sw_exec", {"code": DUMP, "members": MEMBERS, "render": False}),
    ("expect_error", False),
    ("expect", "pt (0, 20, 40)"),
    ("expect", "len 80"),
    ("expect", "pt (20, 20, 40)"),
    ("expect", "pt (70, 20, -10)"),
    ("expect", "pt (70, 20, 40)"),
    ("expect", "dangling 0, broken 0"),

    ("sw_exec", {"code": REPLACE, "render": False}),
    ("expect_error", False),
    ("expect_re", r"Replaced L[0-9.]+ with L[0-9.]+: what later features and sketches referenced on L[0-9.]+ now references L[0-9.]+; "
                  r"relations that went with L[0-9.]+: horizontal"),
    ("expect", "Sketch 'Block profile' (edited): fully defined"),
    ("expect_not", "NEW REBUILD PROBLEMS"),
    ("sw_exec", {"code": DUMP, "members": MEMBERS, "render": False}),
    ("expect_error", False),
    ("expect", "pt (0, 20, 40)"),
    ("expect", "dangling 0, broken 0"),

    ("sw_exec", {"code": DELETE_HINT, "render": False}),
    ("expect_error", False),
    ("expect", "lose that reference (PROBES P98): to change a segment, draw its successor and s.Replace(old, new)."),

    ("sw_session", {"action": "close", "name": PART, "discard": True}),
]
