# T19a (Phase 5, N1 and N2 core, 2026-12-12): the typed sheet-metal library on scratch parts, before t19 (which also needs P40 to
# P42 for Sm.SetIn, Sm.Bends, Sm.FlatDxf and Sm.Check). Numbers worked by hand:
#   plate 200 x 120, t = r = 6.35, K 0.44, flanges 50 and 40 from the outer virtual sharp, material inside:
#     OSSB = r + t = 12.7, BA = (pi/2)(r + K t) = 14.36336, BD = 2 OSSB - BA = 11.03664, flat = 200 + 50 + 40 - 2 BD = 267.9267;
#   sm_t 4.7625 (sm_r = sm_t): BA 10.77252, BD 8.27748, flat 273.445; then sm_k 0.33: BA 9.94958, BD 9.10042, flat 271.7992.
#   A sketched bend keeps the flat: 200 x 120. A 20 mm hole is cut before it (P41b: a cut before a sketched bend made it fail).
# Scratch parts <work_dir>\t19a_plate.SLDPRT and t19a_bend.SLDPRT, closed at the end discarding changes.
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from host import WORK  # noqa: E402

PLATE = WORK + r"\t19a_plate.SLDPRT"
BEND = WORK + r"\t19a_bend.SLDPRT"

MEMBERS = r"""
static string Box()
{
    object[] bs = (object[])((IPartDoc)Ctx.Model()).GetBodies2(0, true); double[] b = (double[])((IBody2)bs[0]).GetBodyBox();
    return "from (" + R(b[0]) + ", " + R(b[1]) + ", " + R(b[2]) + ") to (" + R(b[3]) + ", " + R(b[4]) + ", " + R(b[5]) + ")";
}
static string R(double m) { return Math.Round(m * 1000, 4).ToString(); }
static string Flat()
{
    IModelDoc2 doc = Ctx.Model(); IFeature fp = null; IFeature f = (IFeature)doc.FirstFeature();
    while (f != null) { if (f.GetTypeName2() == "FlatPattern") fp = f; f = (IFeature)f.GetNextFeature(); }
    fp.SetSuppression2(1, 1, null); doc.EditRebuild3();
    object[] bs = (object[])((IPartDoc)doc).GetBodies2(0, true); double[] b = (double[])((IBody2)bs[0]).GetBodyBox();
    string r = R(b[3] - b[0]) + " x " + R(b[4] - b[1]) + " x " + R(b[5] - b[2]);
    fp.SetSuppression2(0, 1, null); doc.EditRebuild3();
    return r + (fp.IsSuppressed() ? "" : " (LEFT FLAT)");
}
static void Plate()
{
    Par.Set("sm_t", 6.35, note: "T19A thickness, 1/4 in");
    Par.Expr("sm_r", "\"sm_t\"", note: "T19A bend radius = t (placeholder, M10)");
    Par.Expr("sm_k", "0.44", note: "T19A K-factor (placeholder, M10)");
    SkSketch s = Sk.Begin("Top Plane", "Plate profile");
    SkRect r = s.CenterRect(0, 0, 200, 120); s.Coincident(r.Center, s.Origin);
    s.Length(r.Bottom, "plate_w", 200); s.Length(r.Left, "plate_d", 120);
    s.Close();
    Ft.BaseFlange("Plate", "Plate profile");
}
"""


def ex(code, **kw):
    a = {"code": code, "members": MEMBERS, "render": False}
    a.update(kw)
    return ("sw_exec", a)


STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PLATE, "overwrite": True}),
    ex('Plate(); print("T19A plate " + Box() + "; flat " + Flat());'),
    ("expect_error", False),
    ("expect", "Sketch 'Plate profile': fully defined"),
    ("expect", "Base flange 'Plate' [SMBaseFlange] from 'Plate profile' (closed: a plate): thickness 6.35 mm = sm_t, bend radius 6.35 mm = sm_r"),
    ("expect", "T19A plate from (-100, -6.35, -60) to (100, 0, 60); flat 200 x 6.35 x 120"),
    ex('Par.Set("flange_h", 50, note: "T19A right flange, outer height"); Par.Set("lip_h", 40, note: "T19A left lip, outer height");\n'
       'Ft.EdgeFlange("Right flange", Pick.EdgeAt(100, 0, 0), "flange_h");\n'
       'Ft.EdgeFlange("Left lip", Pick.EdgeAt(-100, 0, 0), "lip_h");\n'
       'print("T19A flanged " + Box() + "; flat " + Flat());'),
    ("expect_error", False),
    ("expect", "Sketch 'Right flange profile' (edited): fully defined"),
    ("expect", "Edge flange 'Right flange' [EdgeFlange] on "),
    ("expect", "length 50 mm (flange_len@Right flange profile"),
    ("expect_not", "also added"),
    ("expect_not", "SKETCH NOTE"),
    ("expect", "Edge flange 'Left lip' [EdgeFlange] on "),
    ("expect", "T19A flanged from (-100, -6.35, -60) to (100, 43.65, 60); flat 267.9267 x 6.35 x 120"),
    ("sw_render", {"views": ["iso"]}),
    ex('Ft.EdgeFlange("Odd flange", Pick.EdgeAt(0, 0, 60), 30, radius: 3);'),
    ("expect_error", True),
    ("expect", "a bend radius of its own needs a reason (R27)"),
    ex('Par.Set("sm_t", 4.7625, note: "T19A thickness, 3/16 in"); Sm.Sync(); print("T19A synced t " + Box() + "; flat " + Flat());'),
    ("expect_error", False),
    ("expect", "Sheet metal synced: thickness 4.7625 mm = sm_t, bend radius 4.7625 mm = sm_r"),
    ("expect", "T19A synced t from (-100, -4.7625, -60) to (100, 45.2375, 60); flat 273.445 x 4.7625 x 120"),
    ex('Par.Expr("sm_k", "0.33", note: "T19A K-factor"); Sm.Sync(); print("T19A synced K " + Box() + "; flat " + Flat());'),
    ("expect_error", False),
    ("expect", "K 0.33 written into the own allowance of 'Right flange', 'Left lip'"),
    ("expect", "T19A synced K from (-100, -4.7625, -60) to (100, 45.2375, 60); flat 271.7992 x 4.7625 x 120"),
    ("sw_check", {"action": "health"}),
    ("sw_session", {"action": "close", "name": PLATE, "discard": True}),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": BEND, "overwrite": True}),
    ex('Plate();\n'
       'SkSketch hs = Sk.Begin(Pick.FaceAt(0, 0, 30), "Hole sketch"); SkCircle hc = hs.Circle(0, 0, 20); hs.Coincident(hc.Center, hs.Origin); hs.Dia(hc, "hole_d", 20); hs.Close();\n'
       'Ft.Cut("Hole", "Hole sketch", Ft.ThroughAllBoth());\n'
       'SkSketch b = Sk.Begin(Pick.FaceAt(0, 0, 30), "Bend 1 line");\n'
       'double[] a1 = b.FromModel(-60, 0, -60), a2 = b.FromModel(-60, 0, 60);\n'
       'SkLine l = b.Line(a1[0], a1[1], a2[0], a2[1]);\n'
       'b.Coincident(l.Start, b.Ref(Pick.EdgeAt(0, 0, -60))); b.Coincident(l.End, b.Ref(Pick.EdgeAt(0, 0, 60)));\n'
       'b.Parallel(l, b.Ref(Pick.EdgeAt(-100, 0, 0)));\n'
       'b.Dist(l.Start, b.Ref(Pick.EdgeAt(-100, 0, 0)), "bend_x", 40);\n'
       'b.Close();\n'
       'Ft.SketchedBend("Bend 1", Pick.FaceAt(0, 0, 30), "Bend 1 line", 90, fixedFace: new double[] { 50, 0, 0 });\n'
       'print("T19A bent " + Box() + "; flat " + Flat());'),
    ("expect_error", False),
    ("expect", "Sketch 'Bend 1 line': fully defined"),
    ("expect", "Sketched bend 'Bend 1' [SM3dBend] on line 'Bend 1 line': 90 deg (angle@"),
    ("expect", "bend centreline, fixed side at (50, 0, 0), bend radius sm_r"),
    # The bend takes sm_k 0.44 (SOLIDWORKS makes it with its own K 0.5): BA (pi/2)(6.35 + 0.44 * 6.35) = 14.3634, half of it each
    # side of the centreline, 0.2992 mm less per side than with K 0.5 (-65.2191 / 38.8691).
    ("expect", "own K 0.44 = sm_k (SOLIDWORKS gave it 0.5)"),
    ("expect", "T19A bent from (-65.5183, -6.35, -60) to (100, 39.1683, 60)"),
    ("expect", "; flat 200 x 6.35 x 120"),
    ("sw_render", {"views": ["iso"]}),
    ("sw_session", {"action": "close", "name": BEND, "discard": True}),
]
