# T3 (docs/DESIGN.md section 8, Phase 7): the bracket brief built from its parameters only, the way the library builds parts:
# Part.Start (Y up), every dimension named and bound, derived spacings written as equations so the part follows the brief's flex ranges
# (hole pitch along the leg from leg_a, thick, fillet_r and hole_inset; the slot group centred across the width; the slot centred on the
# upright's free height; the slot pattern suppressed by an equation when slot_n is 1, since a one-instance pattern is a rebuild error),
# and intent notes on the two features a reader would ask about (C10).
# Pass when: health clean; Expect.Box(60, 40, 50) and Expect.Holes(4.5, 4) pass; flex passes over the brief's ranges (leg_a 40-90,
# leg_b 30-60, width 30-80, thick 3-6, hole_d 3.4-5.5, slot_n 1-3: 12 cases); sw_inspect outline is at most 40 lines and names every
# parameter and feature; the F1 check passes on it (front view: model +Y up the picture, 1.5 wide to 1 tall for X 60 by Y 40).
# Scratch part in <work_dir>\tests, created by this test and closed at the end. The user's T4 on T3 uses a delivered copy, made apart.
import ntpath

from host import work

BRACKET = ntpath.join(work("tests"), "T3_bracket.SLDPRT")
CHECK_ARG = "action"   # sw_check's selector (src/Check.cs)

PARAMS = ["leg_a", "leg_b", "width", "thick", "fillet_r", "hole_d", "hole_inset", "hole_px", "hole_pz", "slot_w", "slot_len", "slot_y",
          "slot_n", "slot_pitch", "slot_edge", "edge_c"]
FEATURES = ["Print", "L profile", "Bracket", "Bend fillet", "Hole profile", "Hole", "Holes", "Slot profile", "Slot", "Slots",
            "End chamfer"]

BUILD = r"""
Part.Start(up: "y");
Par.Set("leg_a", 60, note: "base leg length, along X");
Par.Set("leg_b", 40, note: "upright height, along Y");
Par.Set("width", 50, note: "bracket width, along Z");
Par.Set("thick", 4, note: "plate thickness");
Par.Set("fillet_r", 3, note: "inside bend radius");
Par.Set("hole_d", 4.5, note: "base leg hole diameter");
Par.Set("hole_inset", 10, note: "hole centre from the leg's end and side edges");
Par.Expr("hole_px", "\"leg_a\" - \"thick\" - \"fillet_r\" - 2 * \"hole_inset\"", note: "hole pitch along the leg: inset from the end and from the bend");
Par.Expr("hole_pz", "\"width\" - 2 * \"hole_inset\"", note: "hole pitch across the leg");
Par.Set("slot_w", 5); Par.Set("slot_len", 15, note: "slot end centre to end centre");
Par.Expr("slot_y", "(\"leg_b\" + \"thick\" + \"fillet_r\") / 2", note: "slot centre height: the middle of the upright above the bend");
Par.SetCount("slot_n", 2); Par.Set("slot_pitch", 20);
Par.Expr("slot_edge", "(\"width\" - (\"slot_n\" - 1) * \"slot_pitch\") / 2", note: "first slot centre from the front edge: the group centred across the width");
Par.Set("edge_c", 0.5, note: "chamfer on the base leg's end");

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
Ft.Note("Bend fillet", "inside bend radius: keeps the bend from cracking under the winch strap load");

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
double[] a1 = q.FromModel(0, 16, 10), a2 = q.FromModel(0, 31, 10);
SkSlot sl = q.Slot(a1[0], a1[1], a2[0], a2[1], 5);
q.Length(sl.Axis, "slot_len", 15).Bind("slot_len");
q.Dist(sl.Side1, sl.Side2, "slot_w", 5).Bind("slot_w");
q.Dist(sl.Axis.Mid, q.Ref(bottomEdge), "slot_y", 23.5).Bind("slot_y");
q.Dist(sl.Axis.Mid, q.Ref(frontEdge), "slot_edge", 15).Bind("slot_edge");
q.Close();
Ft.Cut("Slot", "Slot profile", Ft.ThroughAll());
Ft.LinearPattern("Slots", "Slot", "-Z", "slot_n", "slot_pitch");
Ft.SuppressWhen("Slots", "\"slot_n\" < 2");
Ft.Note("Slots", "strap slots, centred across the width whatever the count; one slot = the pattern suppressed");

Ft.Chamfer("End chamfer", Pick.OuterEdges(Pick.FaceAt(60, 2, 0), 4), "edge_c");
"""

STEPS = [
    ("sw_session", {"action": "close", "name": BRACKET, "discard": True}),   # a leftover from an earlier run, if any
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": BRACKET, "overwrite": True}),
    ("stop_on_error", True),
    ("sw_exec", {"code": BUILD, "render": False, "timeout_s": 240}),
    ("expect", "Note on 'Bend fillet': "),
    ("expect", "Note on 'Slots': "),
    ("expect", "'Slots' is suppressed while \"slot_n\" < 2: "),
    ("expect", "now unsuppressed"),
    ("sw_session", {"action": "save"}),
    # ---------------------------------------------------------------- health, box, holes
    ("sw_check", {CHECK_ARG: "health"}),
    ("expect", "HEALTH: clean ("),
    ("sw_exec", {"code": "Expect.Box(60, 40, 50); Expect.Holes(4.5, 4); Expect.FullyDefined();", "render": False}),
    ("expect", "EXPECT ok: box"),
    ("expect", "EXPECT ok: 4 holes of 4.5 mm"),
    ("expect_not", "Changed: added"),
    # ---------------------------------------------------------------- flex over the brief's ranges
    ("sw_check", {CHECK_ARG: "flex", "parameters": ["leg_a", "leg_b", "width", "thick", "hole_d", "slot_n"],
                  "ranges": {"leg_a": [40, 90], "leg_b": [30, 60], "width": [30, 80], "thick": [3, 6], "hole_d": [3.4, 5.5],
                             "slot_n": [1, 3]}, "timeout_s": 300}),
    ("expect_error", False),
    ("expect", "FLEX: 12 of 12 cases rebuild cleanly."),
    # ---------------------------------------------------------------- outline
    ("sw_inspect", {"sections": ["outline"]}),
    ("expect_lines_at_most", 40),
    ("expect", "up = +Y"),
] + [("expect", "  " + n + " = ") for n in PARAMS] + [("expect", "  " + f + " [") for f in FEATURES if f not in ("L profile", "Hole profile", "Slot profile")] + [
    ("expect", "note: \"inside bend radius: keeps the bend from cracking"),
    ("expect", "note: \"strap slots, centred across the width"),
    # ---------------------------------------------------------------- F1
    ("sw_render", {"views": ["front", "right"]}),
    ("expect", "Views with Y up, from coordinate system 'Print'."),
    ("expect_re", r"front \[up \+Y, right \+X\]: [0-9.]+% of the picture is model, 1\.(4[6-9]|5|5[0-4]) wide : 1 tall"),
    ("expect_re", r"right \[up \+Y, right -Z\]: [0-9.]+% of the picture is model, 1\.(2[2-9]|3) wide : 1 tall"),
    ("sw_session", {"action": "close", "name": BRACKET, "discard": True}),
]
