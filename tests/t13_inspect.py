# Phase 3 of docs/DESIGN.md: sw_inspect outline (D4 version 2), selection (D6 with the owner line), sketches (D9), sketch detail adopt
# (D8 on a clean sketch) and sw_render sketch / dimensions (D7), all on t12's bracket started with Part.Start.
#   D4: the outline fits in 40 lines and shows every parameter and feature name; leg_a is tagged [X], leg_b [Y], width (depth@Bracket)
#       [Z]; the absorbed sketch 'L profile' is folded into Bracket's line; feature: "bracket" expands it with the D1 block of 'L profile';
#       feature: "bend_fillet" finds 'Bend fillet' (case, spaces and underscores folded); two features that fold alike are refused with
#       both names, and the name as typed picks one; the header reads health not run, then the verdict after sw_check health.
#   D6: a face, an edge and a dimension selected by script print the Pick calls that select them again (checked with IsSame), the
#       owner feature's outline line, and the dimension with its link and tag.
#   D9: one line per sketch (lib/Track.cs). D8: detail adopt prints the D1 block and the rough read-back; a name that matches three
#       sketches is refused.
#   D7: a sketch rendered normal to its plane, then two sketches with feature dimensions, each one image, on a saved part that stays
#       saved, with every sketch's visibility put back.
# Scratch part in <work_dir>\tests (tests/host.py), created by this test and closed at the end. Needs the in-process host (Part.Start and
# the sketches of the build script run inside SOLIDWORKS).
import ntpath

from host import work  # work_dir from tests/host.py; the folder is made on Windows only

OUT = work("tests")
BRACKET = ntpath.join(OUT, "t13_bracket.SLDPRT")

PARAMS = ["leg_a", "leg_b", "width", "thick", "fillet_r", "hole_d", "hole_inset", "hole_px", "hole_pz", "slot_w", "slot_len",
          "slot_y", "slot_edge", "slot_n", "slot_pitch", "edge_c"]
FEATURES = ["Print", "Bracket", "Bend fillet", "Hole", "Holes", "Slot", "Slots", "End chamfer"]

# t12's bracket (docs/DESIGN.md section 8), started with Part.Start (the 'Print' coordinate system the outline reads "up" from).
BUILD = r"""
Part.Start();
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

# D6: the upright's outer face (x = 0), the upright's top edge (y = 40, along Z) and the dimension leg_b, selected by script and kept
# (keep_selection_after). The dimension is selected through its annotation, else by its full name.
SELECT = r"""
IFace2 outer = Pick.Face(-1, 0, 0);
IEdge topEdge = Pick.EdgesBetween(Pick.FaceAt(2, 40, 0), outer, 1)[0];
IFeature lp = Feat("L profile"); if (lp == null) Fail("no sketch 'L profile'");
IDisplayDimension dd = lp.GetFirstDisplayDimension() as IDisplayDimension;
while (dd != null && dd.GetDimension2(0).Name != "leg_b") dd = lp.GetNextDisplayDimension(dd) as IDisplayDimension;
if (dd == null) Fail("no dimension leg_b on 'L profile'");
doc.ClearSelection2(true);
if (!Select(outer)) Fail("the face was not selected");
if (!Select(topEdge, true)) Fail("the edge was not selected");
bool dim = false; try { dim = ((IAnnotation)dd.GetAnnotation()).Select3(true, null); } catch { }
string how = "annotation";
if (!dim) { dim = doc.Extension.SelectByID2("leg_b@L profile@" + doc.GetTitle(), "DIMENSION", 0, 0, 0, true, 0, null, 0); how = "name"; }
print("selected: " + ((ISelectionMgr)doc.SelectionManager).GetSelectedObjectCount2(-1) + (dim ? ", leg_b with it (by " + how + ")" : ", leg_b NOT selected"));
"""

# The Pick calls sw_inspect printed select the same face and edge again (keep_selection: the selection above is read, not cleared).
SAME = r"""
ISelectionMgr sm = (ISelectionMgr)doc.SelectionManager;
IFace2 f1 = sm.GetSelectedObject6(1, -1) as IFace2; IEdge e2 = sm.GetSelectedObject6(2, -1) as IEdge;
if (f1 == null || e2 == null) Fail("the selection is gone: " + sm.GetSelectedObjectCount2(-1) + " objects selected");
print(app.IsSame(f1, {face_call}) == 1 ? "same face" : "a different face");
print(app.IsSame(e2, {edge_call}) == 1 ? "same edge" : "a different edge");
"""

STEPS = [
    ("sw_session", {"action": "close", "name": "t13_bracket", "discard": True}),  # a leftover of an earlier run; not checked
    ("sw_session", {"action": "load_host"}),
    ("expect_error", False),
    ("stop_on_error", True),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": BRACKET, "overwrite": True}),
    ("sw_exec", {"code": BUILD}),
    ("expect", "Sketch 'L profile': fully defined"),
    ("sw_session", {"action": "save"}),
    ("stop_on_error", False),

    # ---- D4: the outline
    ("sw_inspect", {"sections": ["outline"], "max_lines": 40}),
    ("expect_error", False),
    ("expect_lines_at_most", 40),
    ("expect_not", "more lines not shown"),
    ("expect", "Outline of t13_bracket"),
    ("expect", ": up = +Y; health not run."),
    ("expect", "leg_a = 60 mm -> leg_a@L profile [X]"),
    ("expect", "leg_b = 40 mm -> leg_b@L profile [Y]"),
    ("expect", "width = 50 mm -> depth@Bracket [Z]"),
    ("expect", "thick = 4 mm -> base_t@L profile [Y], upright_t@L profile [X]"),
    ("expect", "hole_inset = 10 mm -> "),
    ("expect", "; used in hole_pz"),
    ("expect", "Front Plane, Top Plane, Right Plane"),
    ("expect", " [reference]"),
    ("expect", "  Bracket [Extrusion] sketch 'L profile' on Front Plane; mid plane; depth@Bracket = 50 mm = \"width\" [Z]; "),
    ("expect", "leg_a = 60 mm = \"leg_a\" [X]"),
    ("expect", "base_t = 4 mm = \"thick\" [Y]"),
    ("expect", "upright_t = 4 mm = \"thick\" [X]"),
    ("expect", "leg_b = 40 mm = \"leg_b\" [Y]"),
    ("expect", "radius@Bend fillet = 3 mm = \"fillet_r\" [R]"),
    ("expect", "hole_d = 4.5 mm = \"hole_d\" [Ø]"),
    ("expect", "  Holes [LPattern] "),
    ("expect", "  Slots [LPattern] "),
    ("expect", "  End chamfer [Chamfer] "),
    ("expect_not", "  L profile ["),  # folded into Bracket's line
    ("expect_not", "(default name)"),
    ("expect_not", "(new)"),
    ("expect_not", "ERROR"),
] + [("expect", "  " + n + " = ") for n in PARAMS] + [("expect", "  " + n + " [") for n in FEATURES] + [
    # one feature expanded, by a loose name
    ("sw_inspect", {"sections": ["outline"], "feature": "bracket"}),
    ("expect_error", False),
    ("expect", "  Bracket [Extrusion] sketch 'L profile' on Front Plane"),
    ("expect", "  Sketch 'L profile' (2D, on Front Plane"),
    ("expect_not", "Parameters ("),
    ("sw_inspect", {"sections": ["outline"], "feature": "bend_fillet"}),
    ("expect_error", False),
    ("expect", "  Bend fillet [Fillet] "),
    ("sw_inspect", {"sections": ["outline"], "feature": "no_such"}),
    ("expect_error", True),
    ("expect", "No feature is named like 'no_such' (case, spaces and underscores are ignored). Nothing was read."),
    # two names that fold alike: both named; the name as typed picks one
    ("sw_exec", {"code": "Ft.OffsetPlane(\"Bend_fillet\", \"Top Plane\", 70);"}),
    ("expect_error", False),
    ("sw_inspect", {"sections": ["outline"], "feature": "bendfillet"}),
    ("expect_error", True),
    ("expect", "'bendfillet' matches 2 features: 'Bend fillet', 'Bend_fillet'. Give the full name. Nothing was read."),
    ("sw_inspect", {"sections": ["outline"], "feature": "Bend_fillet"}),
    ("expect_error", False),
    ("expect", "  Bend_fillet [RefPlane] "),
    ("expect", "@Bend_fillet = 70 mm [Y]"),
    ("expect_not", "[Fillet]"),
    ("sw_exec", {"code": "Ft.Delete(\"Bend_fillet\");"}),
    ("expect_error", False),
    # the header shows sw_check health's verdict while the part is unchanged
    ("sw_check", {"action": "health"}),
    ("expect", "HEALTH:"),
    ("sw_inspect", {"sections": ["outline"]}),
    ("expect_re", r"^Outline of t13_bracket[^\n]*: up = \+Y; HEALTH: "),
    ("expect_not", "health not run"),

    # ---- D6: the selection
    ("sw_exec", {"code": SELECT, "keep_selection_after": True}),
    ("expect_error", False),
    ("expect", "selected: 3, leg_b with it"),
    ("sw_inspect", {"sections": ["selection"]}),
    ("expect_error", False),
    ("expect", "Selected objects: 3"),
    ("expect", "planar face, normal model -X"),
    ("expect", "select again: Pick.Face(-1, 0, 0)"),
    ("expect", "     owner: Bracket [Extrusion] sketch 'L profile' on Front Plane"),
    ("expect", "line edge"),
    ("expect", "length 50 mm"),
    ("expect", "select again: Pick.EdgesBetween("),
    ("expect", "dimension leg_b@L profile = 40 mm = \"leg_b\" [Y]"),
    ("capture", ("face_call", r"^  1: .*; select again: (Pick\.\w+\([^)]*\))$")),
    ("capture", ("edge_call", r"^  2: .*; select again: (Pick\.EdgesBetween\(.*\)\[\d+\])$")),
    ("sw_exec", {"code": SAME, "keep_selection": True}),
    ("expect_error", False),
    ("expect", "same face"),
    ("expect", "same edge"),

    # ---- D9: one line per sketch
    ("sw_inspect", {"sections": ["sketches"]}),
    ("expect_error", False),
    ("expect", "Sketches: 3"),
    ("expect", "  L profile on Front Plane, used by 'Bracket', FULLY DEFINED, 6 segments, 1 closed contour"),
    ("expect", "  Hole profile on a face of Bracket, used by 'Hole', FULLY DEFINED"),
    ("expect", "  Slot profile on a face of Bracket, used by 'Slot', FULLY DEFINED"),
    ("capture", ("lp_line", r"^  (L profile on [^\n]*)$")),
    ("capture", ("hp_line", r"^  (Hole profile on [^\n]*)$")),

    # ---- D8 on a clean sketch: the D1 block and the rough read-back, by a loose name
    ("sw_inspect", {"sections": ["sketch"], "feature": "l_profile", "detail": "adopt"}),
    ("expect_error", False),
    ("expect", "Sketch 'L profile' (2D, on Front Plane"),
    ("expect", "adopt (D8, read only"),
    ("expect", "(c) contours from the end-point graph: "),
    ("sw_inspect", {"sections": ["sketch"], "feature": "profile", "detail": "adopt"}),
    ("expect_error", True),
    ("expect", "'profile' matches 3 sketches: 'L profile', 'Hole profile', 'Slot profile'. Give the full name. Nothing was read."),
    ("sw_inspect", {"sections": ["sketch"], "feature": "L profile", "detail": "rough"}),
    ("expect_error", True),
    ("expect", "detail takes one value, adopt"),

    # ---- D7: sketches rendered on the saved part, which stays saved
    ("sw_session", {"action": "save"}),
    ("expect_error", False),
    ("sw_render", {"sketch": "L profile"}),
    ("expect_error", False),
    ("expect_images", 1),
    ("expect", "Sketch 'L profile', normal to 'L profile' (front view), zoomed to the sketches and the part."),
    ("expect", "Feature dimensions shown, with the sketches' own dimensions"),
    ("expect_not", "EMPTY PICTURE"),
    ("expect_not", "rendering marked the document as changed"),
    ("sw_render", {"sketch": ["l profile", "hole_profile"], "dimensions": True}),
    ("expect_error", False),
    ("expect_images", 1),
    ("expect", "Sketches 'L profile', 'Hole profile', normal to 'L profile' (front view)"),
    ("expect_not", "rendering marked the document as changed"),
    ("sw_render", {"sketch": "no such sketch"}),
    ("expect_error", True),
    ("expect", "No sketch is named like 'no such sketch' (case, spaces and underscores are ignored). Nothing was rendered."),
    ("sw_inspect", {"sections": ["summary", "sketches"]}),
    ("expect", ", saved)"),
    ("expect", "  {lp_line}"),  # each sketch's visibility put back as it was
    ("expect", "  {hp_line}"),
    # feature dimensions alone, on the standard view
    ("sw_render", {"dimensions": True, "views": ["iso"]}),
    ("expect_error", False),
    ("expect_images", 1),
    ("expect", "Feature dimensions shown."),

    ("sw_session", {"action": "close", "name": BRACKET, "discard": True}),
    ("expect_error", False),
]
