# Library fixes of 2026-12-12 (the user's report), on two scratch parts: a plate 60 (X) x 10 (Y) x 40 (Z) on the Top Plane, centred on
# the origin (volume 24000 mm3), and a second part that takes parameters from the first through an equation file.
#  - issue 1: path.Points[i] is a point, path[i] a segment; DistH to a segment that is not across sketch x is refused with the way out;
#  - issue 2: a circle's centre made coincident with a CenterRect's centre leaves the sketch fully defined (merge checked by id);
#  - issue 3: Horizontal on a slot's axis, which Slot already made horizontal, says so instead of a bare "added nothing";
#  - issue 4: a cut whose circle is tangent to a wall of the part fails and names the touch (zero thickness);
#  - issue 5: a sketch or feature name already in the part is refused with who has it;
#  - issue 6: binding a dimension, and binding it again after Unbind, reports no "reference (driven)" change;
#  - issue 7: Angle measures the corner between the lines as drawn; supplement: true measures the other angle, and the mismatch says so;
#  - issue 10: a size drawn 0.0001 mm off its expect is accepted and set exact at Close (SET), FromModel takes 0.0001 mm off the
#    plane and refuses 0.01 mm, a wrong size prints enough decimals, Par.Bind takes a rounding difference;
#  - issue 12: a pick by a point that a later cut took away names the nearest face and the way out; a pick by name survives the cut;
#    EdgesBetween on an edge split by the cut says the pieces are one line;
#  - issue 19: Par.Share writes the equation file, Par.Link (or, when SOLIDWORKS does not keep a link, the note and the copy) takes
#    the values into the second part, which then refuses a change to a linked variable, a change in the owner reaches it (Par.Refresh,
#    or Par.Import when not linked), Par.Unlink ends the link and keeps the values, and sw_parameters share / refresh with refusals.
# Needs the in-process host (sw_session load_host). Scratch parts and the equation file t25_shared.equations.txt in <work_dir>\tests,
# created by this test; the parts are closed without saving at the end, and the equation file is replaced on the next run.
import ntpath

from host import work  # work_dir from tests/host.py; the folder is made on Windows only

OUT = work("tests")
PART_A = ntpath.join(OUT, "t25_a.SLDPRT")
PART_B = ntpath.join(OUT, "t25_b.SLDPRT")
EQ = ntpath.join(OUT, "t25_shared.equations.txt")

BASE = r"""
Par.Set("plate_w", 60, note: "plate width, along X");
Par.Set("plate_d", 40, note: "plate depth, along Z");
SkSketch s = Sk.Begin("Top Plane", "Plate sketch").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 60, 40);
s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "plate_w", 60);
s.Length(r.Left, "plate_d", 40);
s.Close();
Ft.Extrude("Plate", "Plate sketch", Ft.Blind(10));
"""

# issue 6: a link is not a reference dimension, before or after an Unbind
BIND = r"""
Par.Bind("plate_w@Plate sketch", "plate_w");
Par.Bind("plate_d@Plate sketch", "plate_d");
print("bound");
"""
REBIND = r"""
Par.Unbind("plate_w@Plate sketch");
Par.Bind("plate_w@Plate sketch", "plate_w");
print("rebound plate_w");
"""

# issue 5: names that the part already has, as a feature and as a sketch
NAMES = r"""
try { Sk.Begin("Top Plane", "Plate"); } catch (__ScriptFail e) { print("sketch name: " + e.Message); }
try { Ft.Extrude("Plate sketch", "Plate sketch", Ft.Blind(5)); } catch (__ScriptFail e) { print("feature name: " + e.Message); }
"""

# issue 1: a corner of a path is path.Points[i]; path[i] is a segment
PATH = r"""
SkSketch s = Sk.Begin("Front Plane", "Step profile").For(Sk.Use.Boss);
SkPath p = s.Path(0, 0).LineTo(40, 0).LineTo(40, 10).LineTo(20, 10).LineTo(20, 25).LineTo(0, 25).Close();
s.Coincident(p.First, s.Origin);
print("step path: " + p.Segs.Count + " segments, " + p.Points.Length + " points; point 3 at (" + Ctx.N(p.Points[3].X) + ", " + Ctx.N(p.Points[3].Y) + ")");
try { s.DistH(s.Origin, p[2], "step_x", 20); } catch (__ScriptFail e) { print("segment: " + e.Message); }
s.DistH(s.Origin, p.Points[3], "step_x", 20);
s.Length(p.Lines[0], "base_w", 40);
s.Length(p.Lines[1], "step_h", 10);
s.Length(p.Lines[5], "total_h", 25);
s.Close();
"""

# issue 2: a circle's centre on a CenterRect's centre, the rectangle placed off the origin
CENTRE = r"""
SkSketch s = Sk.Begin("Front Plane", "Boss plate").For(Sk.Use.Boss);
SkRect r = s.CenterRect(130, 20, 60, 40);
s.Horizontal(s.Origin, r.BL);
s.DistH(s.Origin, r.BL, "boss_x", 100);
s.Length(r.Bottom, "boss_w", 60);
s.Length(r.Left, "boss_h", 40);
SkCircle c = s.Circle(130, 20, 12);
s.Coincident(c.Center, r.Center);
s.Dia(c, "bore_d", 12);
s.Close();
"""

# issue 3: Slot makes the axis of a slot along sketch x horizontal itself
SLOT = r"""
SkSketch s = Sk.Begin("Front Plane", "Slot test");
SkSlot k = s.Slot(0, 60, 30, 60, 8);
try { s.Horizontal(k.Axis); } catch (__ScriptFail e) { print("again: " + e.Message); }
s.Vertical(s.Origin, k.P1);
s.DistV(s.Origin, k.P1, "slot_y", 60);
s.Length(k.Axis, "slot_len", 30);
s.Dist(k.Side1, k.Side2, "slot_w", 8);
s.Close();
"""

# issue 7: two lines meeting at 120 degrees as drawn; 60 is the other angle between them
ANGLE = r"""
SkSketch s = Sk.Begin("Front Plane", "Angle test");
double ax = 40 * Math.Cos(120 * Math.PI / 180), ay = 40 * Math.Sin(120 * Math.PI / 180);
SkPath p = s.Polyline(false, 40, -60, 0, -60, ax, -60 + ay);
SkLine b0 = p.Lines[0], b1 = p.Lines[1];
s.Vertical(s.Origin, p.Points[1]);
s.DistV(s.Origin, p.Points[1], "arm_y", 60);
s.Length(b0, "base_len", 40);
s.Length(b1, "arm_len", 40);
try { s.Angle(b0, b1, "arm_a", 60); } catch (__ScriptFail e) { print("other angle: " + e.Message); }
s.Angle(b0, b1, "arm_a", 60, supplement: true);
s.Close();
"""

# issue 10: sizes off by rounding only, and one off by more
TOL = r"""
SkSketch s = Sk.Begin("Top Plane", "Tol sketch");
SkRect r = s.CornerRect(0, 0, 15.0001, 10);
s.Coincident(r.BL, s.Origin);
try { s.Length(r.Bottom, "tab_w", 15.01); } catch (__ScriptFail e) { print("size: " + e.Message); }
s.Length(r.Bottom, "tab_w", 15);
s.Length(r.Left, "tab_h", 10);
double[] q = s.FromModel(10, 0.0001, -5);
print("from model " + Ctx.N(q[0]) + ", " + Ctx.N(q[1]));
try { s.FromModel(10, 0.01, -5); } catch (__ScriptFail e) { print("off plane: " + e.Message); }
s.Close();
Par.Set("tab_p", 15.0002, note: "tab width, a rounding difference");
Par.Bind("tab_w@Tol sketch", "tab_p");
"""

# issue 4: a hole whose circle is tangent to the plate's +X wall (circle 10 at x = 25, wall at x = 30)
TOUCH = r"""
IFace2 top = Pick.FaceAt(0, 10, 0);
SkSketch s = Sk.Begin(top, "Wall hole profile").For(Sk.Use.Cut);
double[] c = s.FromModel(25, 10, 0);
SkCircle h = s.Circle(c[0], c[1], 10);
s.Horizontal(s.Origin, h.Center);
s.DistH(s.Origin, h.Center, "wall_hole_x");
s.Dia(h, "wall_hole_d", 10);
s.Close();
Ft.Cut("Wall hole", "Wall hole profile", Ft.ThroughAll());
"""

# issue 12: a notch 10 wide, 3 deep across the middle of the front top edge (z = 20) takes the point (0, 10, 17) away and splits
# the edge between the top and the front face in two
PICKS = r"""
IFace2 top = Pick.FaceAt(20, 10, 0);
Pick.Name(top, "t25_top");
SkSketch s = Sk.Begin(top, "Notch profile").For(Sk.Use.Cut);
double[] a = s.FromModel(-5, 10, 15), b = s.FromModel(5, 10, 25);
SkRect r = s.CornerRect(a[0], a[1], b[0], b[1]);
s.Length(r.Bottom, "notch_w", 10);
s.Length(r.Left, "notch_l", 10);
s.DistH(s.Origin, r.BL, "notch_x");
s.DistV(s.Origin, r.TL, "notch_z");
s.Close();
Ft.Cut("Notch", "Notch profile", Ft.Blind(3));
print("named after the cut: " + Pick.Describe(Pick.Named("t25_top")));
try { Pick.FaceAt(0, 10, 17); } catch (__ScriptFail e) { print("gone: " + e.Message); }
IFace2 top2 = Pick.FaceAt(20, 10, 0), front = Pick.FaceAt(20, 5, 20);
try { Pick.EdgesBetween(top2, front, 1); } catch (__ScriptFail e) { print("pieces: " + e.Message); }
print("top-front edges: " + Pick.EdgesBetween(top2, front, 2).Count);
"""

# issue 19: the owner part writes the equation file
SHARE = r"""
string eq = @"__EQ__";
if (File.Exists(eq)) File.Delete(eq);
Par.Set("shared_w", 50, note: "shared width, along X");
Par.SetCount("shared_n", 3, note: "shared count of ribs");
Par.Expr("shared_half", "\"shared_w\" / 2", note: "half the shared width");
try { Par.Share(eq, "shared_half"); } catch (__ScriptFail e) { print("alone: " + e.Message); }
Par.Share(eq, "shared_w", "shared_n", "shared_half");
print("file:\n" + File.ReadAllText(eq).Trim());
""".replace("__EQ__", EQ)

# the second part links the file (its values come in from the file); when SOLIDWORKS does not keep the link (a NOTE) the values are
# copied in, and when Link refuses they are imported here; a linked variable refuses a change made in this part (PROBES P75b)
LINK = r"""
string eq = @"__EQ__";
try { Par.Link(eq); } catch (__ScriptFail e) { print("link refused: " + e.Message); Par.Import(eq); }
if (Par.LinkedFile() != null) { try { Par.Set("shared_w", 70); } catch (__ScriptFail e) { print("set linked: " + e.Message); } }
print("B: shared_w " + Ctx.N(Par.Get("shared_w")) + ", shared_n " + Ctx.N(Par.Get("shared_n")) + ", shared_half " + Ctx.N(Par.Get("shared_half")) + ", linked to " + (Par.LinkedFile() ?? "nothing"));
""".replace("__EQ__", EQ)

SHARE2 = r"""
string eq = @"__EQ__";
Par.Set("shared_w", 56);
Par.Share(eq, "shared_w");
""".replace("__EQ__", EQ)

REFRESH = r"""
string eq = @"__EQ__";
if (Par.LinkedFile() != null) { Par.Refresh(); Par.Unlink(); } else Par.Import(eq, "shared_w");
print("B after: shared_w " + Ctx.N(Par.Get("shared_w")) + ", shared_half " + Ctx.N(Par.Get("shared_half")) + ", linked to " + (Par.LinkedFile() ?? "nothing"));
""".replace("__EQ__", EQ)

STEPS = [
    ("sw_session", {"action": "load_host"}),
    ("expect_error", False),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART_A, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": BASE, "render": False}),
    ("expect_error", False),
    ("expect", "Feature 'Plate' [Extrusion] from 'Plate sketch'"),
    ("expect", "volume 0 -> 24000 mm3"),

    # issue 6
    ("sw_exec", {"code": BIND, "render": False}),
    ("expect_error", False),
    ("expect", "bound"),
    ("expect_not", "now a driven"),
    ("expect_not", "now a reference"),
    ("sw_exec", {"code": REBIND, "render": False}),
    ("expect_error", False),
    ("expect", "rebound plate_w"),
    ("expect_not", "now a reference"),

    # issue 5
    ("sw_exec", {"code": NAMES, "render": False}),
    ("expect_error", False),
    ("expect", "sketch name: the name 'Plate' is taken: the feature 'Plate' [Extrusion] already has it, and SOLIDWORKS needs a different "
               "name for every sketch and feature in a part."),
    ("expect", "feature name: the name 'Plate sketch' is taken: the sketch 'Plate sketch' already has it"),
    ("expect", "a sketch and the feature made from it are told apart as, for example, 'Plate sketch profile' and 'Plate sketch'"),

    # issue 1
    ("sw_exec", {"code": PATH, "render": False}),
    ("expect_error", False),
    ("expect", "step path: 6 segments, 6 points; point 3 at (20, 10)"),
    ("expect_re", r"segment: dimension step_x: DistH measures along sketch x, and \S+ is a line that is not vertical, so the horizontal "
                  r"distance to it has no single value\. Pass a point instead: "),
    ("expect", "(path[i] is the path's i-th segment, not a point)."),
    ("expect", "Sketch 'Step profile': fully defined"),

    # issue 2
    ("sw_exec", {"code": CENTRE, "render": False}),
    ("expect_error", False),
    ("expect", "Sketch 'Boss plate': fully defined"),
    ("expect_not", "UNDER DEFINED"),

    # issue 3
    ("sw_exec", {"code": SLOT, "render": False}),
    ("expect_error", False),
    ("expect_re", r"again: horizontal \S+: SOLIDWORKS added no relation \(sgHORIZONTAL2D\)\. The sketch already has this horizontal "
                  r"relation on \S+: the library adds it itself in some calls \(Slot gives the axis of a slot drawn along sketch x or y"),
    ("expect", "Leave this call out"),
    ("expect", "Sketch 'Slot test': fully defined"),

    # issue 7
    ("sw_exec", {"code": ANGLE, "render": False}),
    ("expect_error", False),
    ("expect", "other angle: dimension arm_a measures 120 but 60 was expected: Angle measures between the rays from where the two lines "
               "meet towards the middle of each line, 120 deg here, and 60 deg is the other angle between them (180 - 120). Pass "
               "supplement: true to dimension that one"),
    ("expect", "Sketch 'Angle test': fully defined"),
    ("expect", "arm_a 60 deg"),

    # issue 10
    ("sw_exec", {"code": TOL, "render": False}),
    ("expect_error", False),
    ("expect", "size: dimension tab_w measures 15.0001 but 15.01 was expected: the geometry was drawn at the wrong size (0.0099 mm "
               "off; up to 0.0005 mm counts as rounding, Sk.LengthTol)"),
    ("expect", "from model 10, 5"),
    ("expect", "off plane: model point (10, 0.01, -5) is 0.01 mm off the plane of sketch 'Tol sketch' (more than the 0.0005 mm "
               "Sk.LengthTol allows)"),
    ("expect", "SET tab_w 15.0001 -> 15 mm: drawn off the expected size by rounding only (Sk.LengthTol)"),
    ("expect", "Sketch 'Tol sketch': fully defined"),
    ("expect", "the difference is rounding, and the link sets the exact value."),

    # issue 4: SOLIDWORKS does not build the cut; the failure names the touch, and the script is rolled back
    ("sw_exec", {"code": TOUCH, "render": False}),
    ("expect_error", True),
    ("expect", "In 'Wall hole profile' a curve touches another curve or a face of the part along a single line, where the feature "
               "would have zero thickness"),
    ("expect_re", r"circle \S+ \(.10, centre 25, -?0\) touches the planar face, normal model \+X"),
    ("expect", "ROLLED BACK"),

    # issue 12
    ("sw_exec", {"code": PICKS, "render": False}),
    ("expect_error", False),
    ("expect", "volume 24000 -> 23850 mm3"),
    ("expect", "named after the cut: planar face, normal model +Y"),
    ("expect_re", r"gone: no face passes through \(0, 10, 17\); the nearest is 2 mm away: the planar face"),
    ("expect", "A pick by a point finds what is there in the model as it is now"),
    ("expect", "pieces: edges between the planar face"),
    ("expect", "They are pieces of one straight line: a later feature (a cut, slot or hole across it) split the edge where it crosses "
               "it. Pass count: 2 to take every piece"),
    ("expect", "top-front edges: 2"),

    # issue 19
    ("sw_exec", {"code": SHARE, "render": False}),
    ("expect_error", False),
    ("expect", "alone: shared_half = "),
    ("expect", "uses \"shared_w\", which is neither shared here nor in t25_shared.equations.txt"),
    ("expect_re", r"Shared 3 parameters to .*t25_shared\.equations\.txt: shared_w = .+; the file holds 3\."),
    ("expect_re", r"\"shared_half\" = \"shared_w\" ?/ ?2 'half the shared width"),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART_B, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": LINK, "render": False}),
    ("expect_error", False),
    ("expect_re", r"Linked to .*t25_shared\.equations\.txt: shared_w = 50, shared_n = 3, shared_half = 25\.|"
                  r"NOTE: SOLIDWORKS did not keep the link|link refused: linking to "),
    ("expect_re", r"set linked: 'shared_w' comes from the linked equation file .*t25_shared\.equations\.txt|"
                  r"NOTE: SOLIDWORKS did not keep the link|link refused: linking to "),
    ("expect", "B: shared_w 50, shared_n 3, shared_half 25, linked to "),
    ("sw_session", {"action": "activate", "name": "t25_a.SLDPRT"}),
    ("expect_error", False),
    ("sw_exec", {"code": SHARE2, "render": False}),
    ("expect_error", False),
    ("expect_re", r"Shared 1 parameter to .*t25_shared\.equations\.txt: shared_w = .+; the file holds 3\."),
    ("sw_session", {"action": "activate", "name": "t25_b.SLDPRT"}),
    ("expect_error", False),
    ("sw_exec", {"code": REFRESH, "render": False}),
    ("expect_error", False),
    ("expect", "B after: shared_w 56, shared_half 28, linked to nothing"),
    ("sw_parameters", {"action": "refresh", "render": False}),
    ("expect_error", True),
    ("expect", "this part is not linked to an equation file (Par.Link links one; Par.Import copies values without a link). "
               "Nothing was changed."),
    ("sw_parameters", {"action": "share", "render": False}),
    ("expect_error", True),
    ("expect", "path is required: the full path of the equation file (.txt) in the project folder"),
    ("sw_parameters", {"action": "share", "path": EQ, "names": ["shared_n"], "render": False}),
    ("expect_error", False),
    ("expect_re", r"Shared 1 parameter to .*t25_shared\.equations\.txt: shared_n = 3; the file holds 3\."),

    ("sw_session", {"action": "close", "name": PART_B, "discard": True}),
    ("sw_session", {"action": "close", "name": PART_A, "discard": True}),
]
