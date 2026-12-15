# Phase 2 of docs/DESIGN.md, features: the bracket brief (section 8) built with C1-C6 and every dimension named and bound; selectors
# (C6) find every face and edge from geometry; linear patterns along model axes, checked for the side the copies land on; fillet and
# chamfer (C3); then C11 delete (refused with children, restored from the file) and suppress, and B4 parameter rename and delete.
# A second part, a flanged hub, covers revolve and revolve cut (C2), reference axis and planes (C4), circular pattern and mirror (C5).
# Scratch parts in <work_dir>\tests, created by this test and closed at the end.
import os

from host import work  # work_dir from tests/host.py; the folder is made on Windows only
OUT = work("tests")
BRACKET = os.path.join(OUT, "t12_bracket.SLDPRT")
HUB = os.path.join(OUT, "t12_hub.SLDPRT")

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

Ft.Chamfer("End chamfer", Pick.OuterEdges(Pick.FaceAt(60, 2, 0), 4), "edge_c");
"""

DELETE_PARENT = r"""
Ft.Delete("Hole");
"""

EDITS = r"""
Ft.Delete("End chamfer");
Ft.Suppress("Slots");
Ft.Unsuppress("Slots");
Par.Rename("hole_px", "hole_pitch_x");
try { Par.Delete("hole_inset"); } catch (__ScriptFail e) { print("in use: " + e.Message); }
Par.Set("spare", 1); Par.Delete("spare");
"""

HUB_BUILD = r"""
Par.Set("flange_r", 30); Par.Set("flange_t", 5); Par.Set("hub_r", 10); Par.Set("hub_h", 30);
Par.Set("bolt_d", 5); Par.Set("bolt_r", 22, note: "bolt circle radius"); Par.SetCount("bolt_n", 3);

Ft.Axis("Hub axis", "Front Plane", "Right Plane");
SkSketch p = Sk.Begin("Front Plane", "Hub profile").For(Sk.Use.Boss);
SkPath l = p.Polyline(true, 0, 0, 30, 0, 30, 5, 10, 5, 10, 30, 0, 30);
p.Coincident(l.First, p.Origin);
p.Length(l.Lines[0], "flange_r", 30).Bind("flange_r");
p.Length(l.Lines[1], "flange_t", 5).Bind("flange_t");
p.Length(l.Lines[4], "hub_r", 10).Bind("hub_r");
p.Length(l.Lines[5], "hub_h", 30).Bind("hub_h");
p.Close();
Ft.Revolve("Hub", "Hub profile", "Hub axis");

SkSketch g = Sk.Begin("Front Plane", "Groove profile").For(Sk.Use.Cut);
SkRect r = g.CornerRect(9, 15, 11, 18);
g.Length(r.Bottom, "groove_depth", 2); g.Length(r.Left, "groove_w", 3); g.DistH(g.Origin, r.BL, "groove_r", 9); g.DistV(g.Origin, r.BL, "groove_y", 15);
g.Close();
Ft.Revolve("Groove", "Groove profile", "Hub axis", cut: true);

SkSketch b = Sk.Begin(Pick.FaceAt(27, 5, 0), "Bolt profile").For(Sk.Use.Cut);
double[] at = b.FromModel(22, 5, 0);
SkCircle c = b.Circle(at[0], at[1], 5);
b.Dia(c, "bolt_d", 5).Bind("bolt_d");
b.DistH(b.Origin, c.Center, "bolt_r", 22).Bind("bolt_r");
b.Horizontal(b.Origin, c.Center);
b.Close();
Ft.Cut("Bolt hole", "Bolt profile", Ft.ThroughAll());
Ft.CircularPattern("Bolt holes", "Bolt hole", "Hub axis", "bolt_n");
Ft.Mirror("Bolt mirror", new string[] { "Bolt hole", "Bolt holes" }, "Right Plane");

Ft.OffsetPlane("Groove plane", "Top Plane", 16.5);
Ft.AnglePlane("Tilted plane", "Front Plane", "Hub axis", 30);
Ft.MidPlane("Flange mid", Pick.FaceAt(27, 5, 0), Pick.FaceAt(12, 0, 0));
print("bolt holes: " + Pick.CylFaces("Bolt hole").Count + " seed wall, rims on the flange top " + Pick.Rim(Pick.CylFaces("Bolt hole", 1)[0], Pick.FaceAt(27, 5, 0)).Count);
"""

STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": BRACKET, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": BUILD}),
    ("expect_error", False),
    ("expect", "Sketch 'L profile': fully defined"),
    ("expect", "Feature 'Bracket' [Extrusion] from 'L profile': mid plane 50 mm on both sides of the sketch plane, depth@Bracket = \"width\"; volume 0 -> 19200 mm3."),
    ("expect", "Feature 'Bend fillet' [Fillet]: radius 3 mm on 1 edge (tangent propagation), radius@Bend fillet = \"fillet_r\"; volume 19200 -> 19296.5708 mm3."),
    ("expect", "Sketch 'Hole profile': fully defined"),
    ("expect", "volume 19296.5708 -> 19232.9536 mm3."),
    ("expect", "Feature 'Holes' [LPattern] of 'Hole': 2 x 30 mm along model -X, 2 x 30 mm along model -Z; count@Holes, spacing@Holes = \"hole_px\", count2@Holes, spacing2@Holes = \"hole_pz\"; copies centred -20, 0, -20 mm from the seed; volume 19232.9536 -> 19042.1018 mm3."),
    ("expect", "Sketch 'Slot profile': fully defined"),
    ("expect", "volume 19042.1018 -> 18663.562 mm3."),
    ("expect", "Feature 'Slots' [LPattern] of 'Slot': 2 x 20 mm along model -Z; count@Slots = \"slot_n\", spacing@Slots = \"slot_pitch\"; copies centred 0, 0, -20 mm from the seed; volume 18663.562 -> 18285.0222 mm3."),
    ("expect", "Feature 'End chamfer' [Chamfer]: 0.5 mm x 45 deg on 4 edges, distance@End chamfer = \"edge_c\", angle@End chamfer"),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "(all fully defined)"),
    ("expect", "rebuild problems: none"),
    ("sw_inspect", {"sections": ["features"], "depends": True}),
    ("expect", "  Bracket [Extrusion] sketch 'L profile' on Front Plane; mid plane; depth@Bracket = 50 mm = \"width\"; uses 'Front Plane', 'L profile'; used by 'Bend fillet', 'Hole profile', 'Hole', 'Slot profile', 'Slot', 'End chamfer'"),
    ("expect", "  Bend fillet [Fillet] 1 edge; radius@Bend fillet = 3 mm = \"fillet_r\"; uses 'Bracket'"),
    ("expect", "  Hole [ICE] sketch 'Hole profile' on a face of Bracket; through all; uses 'Bracket', 'Hole profile'; used by 'Holes'"),
    ("expect", "  Holes [LPattern] spacing@Holes = 30 mm = \"hole_px\"; count@Holes = 2; spacing2@Holes = 30 mm = \"hole_pz\"; count2@Holes = 2"),
    ("expect", "  End chamfer [Chamfer] 4 edges; distance@End chamfer = 0.5 mm = \"edge_c\""),
    ("sw_session", {"action": "save"}),
    ("expect_error", False),

    ("sw_exec", {"code": DELETE_PARENT}),
    ("expect_error", True),
    ("expect", "'Hole' has features that depend on it: 'Holes'. Delete them first, or pass withChildren: true to delete them too."),
    ("expect", "RESTORED FROM " + BRACKET),
    ("sw_exec", {"code": EDITS}),
    ("expect_error", False),
    ("expect", "Deleted 'End chamfer'; 1 parameter link(s) removed first; volume"),
    ("expect", "-> 18285.0222 mm3."),
    ("expect", "Suppressed 'Slots' [LPattern]; volume 18285.0222 -> 18663.562 mm3."),
    ("expect", "Unsuppressed 'Slots' [LPattern]; volume 18663.562 -> 18285.0222 mm3."),
    ("expect", "Renamed parameter hole_px -> hole_pitch_x; references updated in spacing@Holes."),
    ("expect", "in use: parameter hole_inset is still used by:"),
    ("expect", "Deleted parameter \"spare\""),
    ("sw_inspect", {"sections": ["equations"]}),
    ("expect", "hole_pitch_x"),
    ("expect_not", "hole_px"),
    ("expect_not", "edge_c@"),
    ("sw_session", {"action": "close", "name": BRACKET, "discard": True}),
    ("expect_error", False),

    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": HUB, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": HUB_BUILD}),
    ("expect_error", False),
    ("expect", "Axis 'Hub axis': where 'Front Plane' meets 'Right Plane'"),
    ("expect", "along model +Y"),
    ("expect", "Feature 'Hub' [Revolution] from 'Hub profile' about 'Hub axis': 360 deg, angle@Hub; volume 0 -> 21991.1486 mm3."),
    ("expect", "Feature 'Groove' [RevCut] from 'Groove profile' about 'Hub axis': 360 deg, angle@Groove; volume 21991.1486 -> 21812.0778 mm3."),
    ("expect", "volume 21812.0778 -> 21713.903 mm3."),
    ("expect", "Feature 'Bolt holes' [CirPattern] of 'Bolt hole': 3 equally spaced over 360 deg about 'Hub axis'; count@Bolt holes = \"bolt_n\", angle@Bolt holes; volume 21713.903 -> 21517.5535 mm3."),
    ("expect", "Feature 'Bolt mirror' [MirrorPattern] of 'Bolt hole', 'Bolt holes' about 'Right Plane'; volume 21517.5535 -> 21223.0292 mm3."),
    ("expect", "Plane 'Groove plane': 16.5 mm from 'Top Plane', offset@Groove plane; plane through (0, 16.5, 0), normal model +Y."),
    ("expect", "Plane 'Tilted plane': 30 deg to 'Front Plane' through 'Hub axis', angle@Tilted plane"),
    ("expect", "Plane 'Flange mid': midway between"),
    ("expect", "normal model"),
    ("expect", "bolt holes: 1 seed wall, rims on the flange top 1"),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "volume 21223.03 mm3"),
    ("expect", "(all fully defined)"),
    ("expect", "rebuild problems: none"),
    ("sw_session", {"action": "close", "name": HUB, "discard": True}),
    ("expect_error", False),
]
