# Phase 2 of docs/DESIGN.md, parameters (B): a plate whose every size is a named parameter, then the parameter list (B2, D3), the tool
# sw_parameters (B5: list, set with the model following, a set that breaks the rebuild and is put back, counts, add, rename, delete,
# bind, unbind), sw_set_dimensions on a linked dimension refused and followed (B6) and on a global variable keeping its unit and note,
# and a failed script leaving the parameters as they were (4.9 a).
# Scratch part in <work_dir>\tests, created by this test and closed at the end.
import os

from host import work  # work_dir from tests/host.py; the folder is made on Windows only
OUT = work("tests")
PLATE = os.path.join(OUT, "t11_plate.SLDPRT")

BUILD = r"""
Par.Set("plate_w", 120, note: "plate width, along X");
Par.Set("plate_d", 80, note: "plate depth, along Z");
Par.Set("plate_t", 6, note: "plate thickness, along Y");
Par.Set("hole_d", 10, note: "hole diameter");
Par.Set("hole_inset", 20, note: "hole centre from the short edge");
Par.Expr("hole_pitch", "\"plate_w\" - 2 * \"hole_inset\"", note: "hole centre to centre");
Par.SetCount("row_n", 2, note: "hole rows along Z");
Par.Set("edge_c", 1, note: "top edge chamfer");
Par.SetAngle("edge_a", 45, note: "chamfer angle");
Par.Set("spare", 3, note: "not used yet");

SkSketch s = Sk.Begin("Top Plane", "Base profile").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 120, 80);
s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "plate_w", 120).Bind("plate_w");
s.Length(r.Left, "plate_d", 80).Bind("plate_d");
s.Close();
Ft.Extrude("Plate", "Base profile", Ft.Blind("plate_t"));

SkSketch h = Sk.Begin("Top Plane", "Hole profile").For(Sk.Use.Cut);
SkCircle a = h.Circle(-40, 0, 10), b = h.Circle(40, 0, 10);
SkLine axis = h.CLine(a.Center, b.Center);
h.Horizontal(axis);
h.Midpoint(h.Origin, axis);
h.Equal(a, b);
h.Dia(a, "hole_d", 10).Bind("hole_d");
h.DistH(a.Center, b.Center, "hole_pitch", 80).Bind("hole_pitch");
h.Close();
Ft.Cut("Holes", "Hole profile", Ft.ThroughAllBoth());
Ft.LinearPattern("Hole rows", "Holes", "-Z", "row_n", "\"plate_d\" / 2 - 10");
Ft.Chamfer("Top chamfer", Pick.OuterEdges(Pick.FaceAt(0, 6, 20), 4), "edge_c");
"""

EDITS = r"""
try { Ft.Edit("Plate", end: Ft.Blind(8)); } catch (__ScriptFail e) { print("refused: " + e.Message); }
Ft.Edit("Plate", end: Ft.MidPlane("plate_t"));
Ft.Edit("Plate", end: Ft.Blind("plate_t"), reverse: true);
Ft.Edit("Plate", reverse: false);
try { Ft.Edit("Holes", end: Ft.ThroughAll()); } catch (__ScriptFail e) { print("refused: " + e.Message); }
Ft.Edit("Holes", end: Ft.ThroughAll(), reverse: true);
Ft.Edit("Holes", end: Ft.ThroughAllBoth());
try { Ft.Edit("Top chamfer", distance: 2); } catch (__ScriptFail e) { print("refused: " + e.Message); }
Ft.Edit("Top chamfer", distance: "\"edge_c\" * 2");
Ft.Edit("Top chamfer", distance: "edge_c", angle: 30);
Ft.Edit("Top chamfer", angle: 45);
try { Ft.Edit("Top chamfer", radius: 2); } catch (__ScriptFail e) { print("refused: " + e.Message); }
try { Ft.Edit("Hole rows", end: Ft.Blind(1)); } catch (__ScriptFail e) { print("refused: " + e.Message); }
"""

FAILS = r"""
Par.Set("plate_w", 160);
Par.Set("new_one", 5, note: "should not survive");
Par.Bind("spare@nowhere", "spare");
"""

STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PLATE, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": BUILD}),
    ("expect_error", False),
    ("expect", "Feature 'Hole rows' [LPattern] of 'Holes': 2 x 30 mm along model -Z; count@Hole rows = \"row_n\", spacing@Hole rows = \"plate_d\" / 2 - 10"),
    ("expect", "Feature 'Top chamfer' [Chamfer]"),
    # D2: the feature tree reads back what each feature is made of
    ("sw_inspect", {"sections": ["features", "dimensions"], "depends": True}),
    ("expect", "  Base profile [ProfileFeature] on Top Plane, FULLY DEFINED; used by 'Plate'; 2 dimensions\n      plate_w@Base profile = 120 mm = \"plate_w\"\n      plate_d@Base profile = 80 mm = \"plate_d\""),
    ("expect", "  Plate [Extrusion] sketch 'Base profile' on Top Plane; blind; depth@Plate = 6 mm = \"plate_t\"; uses 'Top Plane', 'Base profile'; used by 'Holes', 'Top chamfer'"),
    ("expect", "  Holes [ICE] sketch 'Hole profile' on Top Plane; through all, both directions; uses 'Top Plane', 'Plate', 'Hole profile'; used by 'Hole rows'"),
    ("expect", "  Hole rows [LPattern] spacing@Hole rows = 30 mm = \"plate_d\" / 2 - 10; count@Hole rows = 2 = \"row_n\"; uses 'Front Plane', 'Holes'"),
    ("expect", "  Top chamfer [Chamfer] 4 edges; distance@Top chamfer = 1 mm = \"edge_c\"; angle@Top chamfer = 45 deg; uses 'Plate'"),
    ("expect", "  Origin [OriginProfileFeature] uses 'Front Plane'; used by 'Base profile', 'Plate', 'Hole profile', 'Holes'"),
    ("expect", "  Top Plane [RefPlane] plane through (0, 0, 0), normal model +Y; used by 'Base profile', 'Plate', 'Hole profile', 'Holes'"),
    ("expect_not", "] ;"),

    # B2 / D3: the list
    ("sw_parameters", {}),
    ("expect_error", False),
    ("expect", "Parameters: 10"),
    ("expect", "plate_w = 120 mm (length) 'plate width, along X; drives plate_w@Base profile; used in hole_pitch"),
    ("expect", "plate_d = 80 mm (length) 'plate depth, along Z; drives plate_d@Base profile; used in spacing@Hole rows"),
    ("expect", "plate_t = 6 mm (length) 'plate thickness, along Y; drives depth@Plate"),
    ("expect", "hole_pitch = \"plate_w\" - 2 * \"hole_inset\" -> 80 mm (length) 'hole centre to centre; drives hole_pitch@Hole profile"),
    ("expect", "row_n = 2 (count) 'hole rows along Z; drives count@Hole rows"),
    ("expect", "edge_a = 45 deg (angle) 'chamfer angle; drives nothing"),
    ("expect", "spare = 3 mm (length) 'not used yet; drives nothing"),
    ("expect", "hole_inset = 20 mm (length) 'hole centre from the short edge; drives nothing; used in hole_pitch"),
    ("expect", "edge_c = 1 mm (length) 'top edge chamfer; drives distance@Top chamfer"),
    ("expect", "Other equations: 1"),
    ("expect", "\"spacing@Hole rows\" = \"plate_d\" / 2 - 10 -> 30"),
    ("sw_inspect", {"sections": ["parameters"]}),
    ("expect", "row_n = 2 (count)"),

    # B5 bind / set
    ("sw_parameters", {"action": "bind", "dimension": "angle@Top chamfer", "name": "edge_a"}),
    ("expect_error", False),
    ("expect", "Bound angle@Top chamfer = \"edge_a\""),
    ("expect", "Now: edge_a = 45 deg (angle) 'chamfer angle; drives angle@Top chamfer"),
    ("expect", "Measured change: equations 18 -> 19 (1 added, 0 changed, 0 removed).\nNow: 1 solid bodies, volume 55516.38 mm3, bounding box 120 x 6 x 80 mm"),
    ("sw_parameters", {"action": "set", "name": "plate_w", "value": 140}),
    ("expect_error", False),
    ("expect", "Set plate_w: was plate_w = 120 mm (length)"),
    ("expect", "Now: plate_w = 140 mm (length) 'plate width, along X"),
    ("expect", "Measured change: volume 55516.38 -> 65096.38 mm3 (+9580)"),
    ("expect", "-> 140 x 6 x 80 mm"),
    ("sw_parameters", {"action": "set", "name": "hole_inset", "value": -10}),
    ("expect_error", True),
    # SOLIDWORKS has reported this error as Unknown since about 9:20 pm PST on 2026-12-11 (t14 too; PROBES, Other observations).
    ("expect_re", r"REVERTED\. The change made the rebuild fail: ERROR Holes: (CutNotIntersectModel|Unknown)"),
    ("expect", "EQUATIONS RESTORED: 1 rewritten as they were, 0 the script added deleted, 0 put back. After putting the equations back: no rebuild problems, volume 65096.38 mm3 (was 65096.38)."),
    ("sw_parameters", {"action": "set", "name": "row_n", "value": 3}),
    ("expect_error", False),
    ("expect", "Now: row_n = 3 (count)"),
    ("sw_parameters", {"action": "set", "name": "row_n", "value": 2.5}),
    ("expect_error", True),
    ("expect", "a count must be a whole number of at least 1, not 2.5. Nothing was changed."),
    ("sw_parameters", {"action": "set", "name": "row_n", "value": "2"}),
    ("expect", "Now: row_n = 2 (count)"),

    # B6: a linked dimension
    ("sw_set_dimensions", {"values": {"plate_w@Base profile": 150}}),
    ("expect_error", True),
    ("expect", "REFUSED: plate_w@Base profile is driven by parameter \"plate_w\""),
    ("expect", "pass follow_link true to set plate_w"),
    ("sw_set_dimensions", {"values": {"plate_w@Base profile": 120}, "follow_link": True}),
    ("expect_error", False),
    ("expect", "\"plate_w\" = 140mm 'plate width, along X  ->  \"plate_w\" = 120mm 'plate width, along X"),
    ("expect", "volume 65096.38 -> 55516.38 mm3 (-9580)"),
    ("sw_set_dimensions", {"values": {"spare": 4}}),
    ("expect_error", False),
    ("expect", "\"spare\" = 3mm 'not used yet  ->  \"spare\" = 4mm 'not used yet"),

    # B4 through the tool
    ("sw_parameters", {"action": "rename", "name": "hole_inset", "new_name": "hole_edge"}),
    ("expect_error", False),
    ("expect", "Renamed parameter hole_inset -> hole_edge; references updated in hole_pitch."),
    ("expect", "Now: hole_edge = 20 mm (length)"),
    ("sw_parameters", {"action": "delete", "name": "hole_edge"}),
    ("expect_error", True),
    ("expect", "parameter hole_edge is still used by: \"hole_pitch\" ="),
    ("sw_parameters", {"action": "delete", "name": "spare"}),
    ("expect_error", False),
    ("expect", "Deleted parameter \"spare\" = 4mm"),
    ("sw_parameters", {"action": "unbind", "dimension": "angle@Top chamfer"}),
    ("expect_error", False),
    ("expect", "Unbound angle@Top chamfer"),
    ("sw_parameters", {"action": "add", "name": "lip_h", "value": 2.5, "note": "lip height"}),
    ("expect_error", False),
    ("expect", "Now: lip_h = 2.5 mm (length) 'lip height; drives nothing"),
    ("sw_parameters", {"action": "add", "name": "lip_h", "value": 3}),
    ("expect_error", True),
    ("expect", "parameter lip_h already exists"),
    ("sw_parameters", {"action": "add", "name": "Lip H", "value": 3}),
    ("expect_error", True),
    ("expect", "is not allowed"),
    ("sw_parameters", {"action": "add", "name": "tilt", "value": 12, "kind": "angle"}),
    ("expect", "Now: tilt = 12 deg (angle)"),

    # C11: edit in place
    ("sw_session", {"action": "save"}),
    ("sw_exec", {"code": EDITS}),
    ("expect_error", False),
    ("expect", "refused: depth@Plate is linked: \"depth@Plate\" = \"plate_t\". Change the parameter"),
    ("expect", "Edited 'Plate' [Extrusion]: blind -> mid plane 6 mm, depth@Plate = \"plate_t\""),
    ("expect", "Edited 'Plate' [Extrusion]: mid plane -> blind 6 mm, depth@Plate = \"plate_t\"; direction reversed"),
    ("expect", "Edited 'Plate' [Extrusion]: direction as drawn"),
    ("expect", "refused: SOLIDWORKS refused the change to 'Holes' (through all, both directions -> through all; ModifyDefinition returned false, also with selection access). It refuses a change whose result would fail, such as a cut that removes nothing: reverse: true cuts the other way"),
    ("expect", "through all, both directions -> through all; direction reversed"),
    ("expect", "through all -> through all, both directions"),
    ("expect", "refused: distance@Top chamfer is linked: \"distance@Top chamfer\" = \"edge_c\""),
    ("expect", "Edited 'Top chamfer' [Chamfer]: distance@Top chamfer 1 -> 2 mm = \"edge_c\" * 2"),
    ("expect", "distance@Top chamfer 2 -> 1 mm = \"edge_c\"; angle@Top chamfer 45 -> 30 deg"),
    ("expect", "refused: 'Top chamfer' is a chamfer: pass distance or angle"),
    ("expect", "refused: Ft.Edit does not edit a LPattern ('Hole rows') yet"),
    ("expect", "Rebuild problems: none"),
    ("sw_parameters", {}),
    ("expect", "plate_t = 6 mm (length) 'plate thickness, along Y; drives depth@Plate"),
    ("expect", "edge_c = 1 mm (length) 'top edge chamfer; drives distance@Top chamfer"),

    # 4.9 (a): a failed script leaves the parameters as they were
    ("sw_exec", {"code": FAILS}),
    ("expect_error", True),
    ("expect", "there is no dimension spare@nowhere"),
    ("sw_parameters", {}),
    ("expect", "plate_w = 120 mm (length)"),
    ("expect_not", "new_one"),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "rebuild problems: none"),
    ("sw_session", {"action": "close", "name": PLATE, "discard": True}),
    ("expect_error", False),
]
