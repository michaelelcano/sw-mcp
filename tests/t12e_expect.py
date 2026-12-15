# Phase 2 of docs/DESIGN.md, E2 expectations in scripts (lib/Expect.cs), on t12's bracket (its build script copied here without the end
# chamfer): every Expect call passing on the finished bracket (volume, box, bodies, holes, fully defined, healthy), holes of other
# diameters telling partial cylinders (slot ends, the bend fillet) from holes; then failing calls: a script that adds a chamfer and then
# expects the old volume fails and is rolled back (the chamfer and its parameter gone, the volume as before), and wrong counts and sizes
# fail with what was measured.
# Scratch part in <work_dir>\tests, created by this test and closed at the end.
import os

from host import work  # work_dir from tests/host.py; the folder is made on Windows only
OUT = work("tests")
BRACKET = os.path.join(OUT, "t12e_bracket.SLDPRT")

# tests/t12_features.py BUILD, without edge_c and the End chamfer: volume 18285.0222 mm3, box 60 x 40 x 50, four 4.5 mm holes.
BUILD = r"""
Par.Set("leg_a", 60, note: "base leg length, along X");
Par.Set("leg_b", 40, note: "upright height, along Y");
Par.Set("width", 50, note: "bracket width, along Z");
Par.Set("thick", 4, note: "plate thickness");
Par.Set("fillet_r", 3, note: "inside bend radius");
Par.Set("hole_d", 4.5, note: "base leg hole diameter");
Par.Set("hole_inset", 10, note: "hole centre from the leg's end and side edges");
Par.Set("hole_px", 30, note: "hole pitch along the leg");
Par.Expr("hole_pz", "\"width\" - 2 * \"hole_inset\"", note: "hole pitch across the leg");
Par.Set("slot_w", 5); Par.Set("slot_len", 15, note: "slot end centre to end centre");
Par.Set("slot_y", 25, note: "slot centre height"); Par.Set("slot_edge", 15, note: "first slot centre from the front edge");
Par.SetCount("slot_n", 2); Par.Set("slot_pitch", 20);

SkSketch p = Sk.Begin("Front Plane", "L profile").For(Sk.Use.Boss);
SkPath l = p.Polyline(true, 0, 0, 60, 0, 60, 4, 4, 4, 4, 40, 0, 40);
p.Coincident(l.First, p.Origin);
p.Length(l.Lines[0], "leg_a", 60).Bind("leg_a");
p.Length(l.Lines[1], "base_t", 4).Bind("thick");
p.Length(l.Lines[4], "upright_t", 4).Bind("thick");
p.Length(l.Lines[5], "leg_b", 40).Bind("leg_b");
p.Close();
Ft.Extrude("Bracket", "L profile", Ft.MidPlane("width"));

Ft.Fillet("Bend fillet", Pick.EdgesBetween(Pick.FaceAt(30, 4, 0), Pick.FaceAt(4, 20, 0), 1), "fillet_r");

IFace2 top = Pick.FaceAt(30, 4, 0);
IEdge endEdge = Pick.EdgesBetween(top, Pick.FaceAt(60, 2, 0), 1)[0], sideEdge = Pick.EdgesBetween(top, Pick.Face(0, 0, 1), 1)[0];
SkSketch h = Sk.Begin(top, "Hole profile").For(Sk.Use.Cut);
double[] at = h.FromModel(50, 4, 15);
SkCircle c = h.Circle(at[0], at[1], 4.5);
h.Dia(c, "hole_d", 4.5).Bind("hole_d");
h.Dist(c.Center, h.Ref(endEdge), "hole_inset_x", 10).Bind("hole_inset");
h.Dist(c.Center, h.Ref(sideEdge), "hole_inset_z", 10).Bind("hole_inset");
h.Close();
Ft.Cut("Hole", "Hole profile", Ft.ThroughAll());
Ft.LinearPattern("Holes", "Hole", "-X", 2, "hole_px", 2, "hole_pz", "-Z");

IFace2 outer = Pick.Face(-1, 0, 0);
IEdge bottomEdge = Pick.EdgesBetween(outer, Pick.Face(0, -1, 0), 1)[0], frontEdge = Pick.EdgesBetween(outer, Pick.Face(0, 0, 1), 1)[0];
SkSketch q = Sk.Begin(outer, "Slot profile").For(Sk.Use.Cut);
double[] a1 = q.FromModel(0, 17.5, 10), a2 = q.FromModel(0, 32.5, 10);
SkSlot sl = q.Slot(a1[0], a1[1], a2[0], a2[1], 5);
q.Length(sl.Axis, "slot_len", 15).Bind("slot_len");
q.Dist(sl.Side1, sl.Side2, "slot_w", 5).Bind("slot_w");
q.Dist(sl.Axis.Mid, q.Ref(bottomEdge), "slot_y", 25).Bind("slot_y");
q.Dist(sl.Axis.Mid, q.Ref(frontEdge), "slot_edge", 15).Bind("slot_edge");
q.Close();
Ft.Cut("Slot", "Slot profile", Ft.ThroughAll());
Ft.LinearPattern("Slots", "Slot", "-Z", "slot_n", "slot_pitch");
"""

# Every expectation, passing. The tolerance floor for 18285 mm3 is 2.5e-6 x 18285.0222 = 0.0457 mm3.
EXPECT_ALL = r"""
Expect.Volume(18285.0222);
Expect.Volume(18285, 0.1);
Expect.Box(60, 40, 50);
Expect.Bodies(1);
Expect.Holes(4.5, 4);
Expect.Holes(5, 0);
Expect.Holes(6, 0);
Expect.FullyDefined();
Expect.Healthy();
"""

# Adds the end chamfer, then expects the volume from before it: the script fails and sw_exec rolls the chamfer and edge_c back.
CHAMFER_THEN_EXPECT = r"""
Par.Set("edge_c", 0.5, note: "chamfer on the base leg's end");
Ft.Chamfer("End chamfer", Pick.OuterEdges(Pick.FaceAt(60, 2, 0), 4), "edge_c");
Expect.Volume(18285.0222);
"""

STEPS = [
    ("sw_session", {"action": "close", "name": "t12e_bracket", "discard": True}),   # a leftover from an earlier run, if any
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": BRACKET, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": BUILD}),
    ("expect_error", False),
    ("expect", "volume 18663.562 -> 18285.0222 mm3."),
    ("sw_session", {"action": "save"}),
    ("expect_error", False),

    # 1. each expectation passing
    ("sw_exec", {"code": EXPECT_ALL}),
    ("expect_error", False),
    ("expect", "EXPECT ok: volume 18285.0222 mm3 (expected 18285.0222 +- 0.0457)"),
    ("expect", "EXPECT ok: volume 18285.0222 mm3 (expected 18285 +- 0.1)"),
    ("expect", "EXPECT ok: box 60 x 40 x 50 mm, from (0, 0, -25) to (60, 40, 25)"),
    ("expect", "EXPECT ok: 1 visible solid body"),
    ("expect", "EXPECT ok: 4 holes of 4.5 mm at ("),
    ("expect", "EXPECT ok: 0 holes of 5 mm; "),
    ("expect", "partial cylinders (fillets, slot ends) left out"),
    ("expect", "EXPECT ok: 0 holes of 6 mm; 1 partial cylinder (fillets, slot ends) left out"),
    ("expect", "EXPECT ok: 3 sketches fully defined"),
    ("expect", "EXPECT ok: HEALTH: clean ("),
    ("expect_not", "EXPECT FAILED"),

    # 2. a failing expectation rolls the script back
    ("sw_exec", {"code": CHAMFER_THEN_EXPECT}),
    ("expect_error", True),
    ("expect", "Feature 'End chamfer' [Chamfer]: 0.5 mm x 45 deg on 4 edges"),
    ("expect", "EXPECT FAILED: volume is "),
    ("expect", "expected 18285.0222 +- 0.0457 mm3"),
    ("expect", "ROLLED BACK"),
    ("expect", "End chamfer"),
    ("expect", "match the state before the script"),
    ("expect_not", "NOT ROLLED BACK"),
    ("sw_inspect", {"sections": ["features"]}),
    ("expect_not", "End chamfer"),
    ("sw_parameters", {}),
    ("expect_not", "edge_c"),
    ("sw_exec", {"code": "Expect.Volume(18285.0222); Expect.Holes(4.5, 4);"}),
    ("expect_error", False),
    ("expect", "EXPECT ok: volume 18285.0222 mm3"),
    ("expect", "EXPECT ok: 4 holes of 4.5 mm"),

    # 3. wrong expectations fail with what was measured (nothing added, so nothing to roll back)
    ("sw_exec", {"code": "Expect.Holes(4.5, 3);"}),
    ("expect_error", True),
    ("expect", "EXPECT FAILED: 4 holes of 4.5 mm at ("),
    ("expect", ", expected 3"),
    ("sw_exec", {"code": "Expect.Box(60, 40, 49);"}),
    ("expect_error", True),
    ("expect", "EXPECT FAILED: box is 60 x 40 x 50 mm"),
    ("expect", "Z 50 (expected 49)"),
    ("sw_exec", {"code": "Expect.Bodies(2);"}),
    ("expect_error", True),
    ("expect", "EXPECT FAILED: 1 visible solid body"),
    ("expect", ", expected 2"),
    ("sw_exec", {"code": "Expect.Volume(18285.1);"}),
    ("expect_error", True),
    ("expect", "EXPECT FAILED: volume is 18285.0222 mm3, expected 18285.1 +- 0.0457 mm3"),

    ("sw_session", {"action": "close", "name": BRACKET, "discard": True}),
    ("expect_error", False),
    ("sw_status", {}),
    ("expect_not", "t12e_"),
]
