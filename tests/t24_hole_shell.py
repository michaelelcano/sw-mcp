# t24 (DESIGN Phase 4: C8 Hole Wizard, C9 Shell, and the T4 fixes). Scratch parts in <work_dir>\tests, created by this test and closed
# at the end without saving.
# - Ft.Hole: four counterbored M3 holes with a rim chamfer on the corners of a construction frame, every size given as a parameter;
#   changing cbore_d and rim_c moves the holes' sizes; the frame is drawn with s.CLine(end, s.Point(...)), which left the new point
#   detached before the T4 fix (SkMore.JoinPoint), so the sketch closing fully defined is that fix's check.
# - health: Hole Wizard's own sketches are INFO wizard only (no R2, R14 or R7).
# - Ft.Shell: a 40 x 30 x 20 box, top face open, 2 mm walls inside: 24000 - 36 x 26 x 18 = 7152 mm3.
import ntpath

from host import work

PLATE = ntpath.join(work("tests"), "t24_plate.SLDPRT")
BOX = ntpath.join(work("tests"), "t24_box.SLDPRT")

BUILD = r"""
Par.Set("plate_w", 40, note: "plate width, along X");
Par.Set("plate_d", 30, note: "plate depth, along Z");
Par.Set("plate_t", 8, note: "plate thickness, along Y");
Par.Set("frame_w", 20, note: "hole frame width");
Par.Set("frame_d", 12, note: "hole frame depth");
Par.Set("screw_d", 3.4, note: "M3 clearance");
Par.Set("cbore_d", 6.2, note: "M3 counterbore diameter");
Par.Set("cbore_h", 3.2, note: "M3 counterbore depth");
Par.Set("rim_c", 0.5, note: "chamfer on the counterbore rims");
SkSketch s = Sk.Begin("Top Plane", "Plate sketch").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 40, 30); s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "plate_w", 40).Bind("plate_w"); s.Length(r.Left, "plate_d", 30).Bind("plate_d");
s.Close();
Ft.Extrude("Plate", "Plate sketch", Ft.Blind("plate_t"));

SkSketch h = Sk.Begin(Pick.Faces(0, 1, 0)[0], "Hole positions");
SkLine b = h.CLine(-10, -6, 10, -6);
SkLine rt = h.CLine(b.End, h.Point(10, 6));
SkLine t = h.CLine(rt.End, h.Point(-10, 6));
SkLine lf = h.CLine(t.End, b.Start);
h.Horizontal(b); h.Horizontal(t); h.Vertical(lf); h.Vertical(rt);
SkLine d1 = h.CLine(b.Start, rt.End), d2 = h.CLine(b.End, t.End);
SkPoint c = h.Point(0, 0); h.Coincident(c, d1); h.Coincident(c, d2); h.Coincident(c, h.Origin);
SkPoint[] pts = { h.Point(-10, -6), h.Point(10, -6), h.Point(10, 6), h.Point(-10, 6) };
h.Coincident(pts[0], b); h.Coincident(pts[0], lf); h.Coincident(pts[1], b); h.Coincident(pts[1], rt);
h.Coincident(pts[2], t); h.Coincident(pts[2], rt); h.Coincident(pts[3], t); h.Coincident(pts[3], lf);
h.Length(b, "frame_w", 20).Bind("frame_w"); h.Length(lf, "frame_d", 12).Bind("frame_d");
h.Close();
Ft.Hole("M3 counterbores", pts, Ft.Cbore("M3", "screw_d", "cbore_d", "cbore_h", "rim_c"));
"""

FACES = r"""
IFeature hw = (IFeature)((IPartDoc)doc).FeatureByName("M3 counterbores");
int cones = 0; List<string> cyl = new List<string>();
foreach (object o in (object[])hw.GetFaces()) { ISurface su = (ISurface)((IFace2)o).GetSurface(); if (su.IsCone()) cones++; else if (su.IsCylinder()) cyl.Add(Math.Round(((double[])su.CylinderParams)[6] * 2000, 3).ToString()); }
cyl.Sort(); print("T24 faces: cylinders " + string.Join(" ", cyl.Distinct().ToArray()) + " (" + cyl.Count + "), cones " + cones);
"""

SHELL = r"""
Par.Set("box_w", 40); Par.Set("box_d", 30); Par.Set("box_h", 20); Par.Set("wall", 2, note: "shell wall");
SkSketch s = Sk.Begin("Top Plane", "Box sketch").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 40, 30); s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "box_w", 40).Bind("box_w"); s.Length(r.Left, "box_d", 30).Bind("box_d");
s.Close();
Ft.Extrude("Box", "Box sketch", Ft.Blind("box_h"));
Ft.Shell("Hollow", Pick.Face(0, 1, 0), "wall");
"""

STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PLATE, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": BUILD, "render": False}),
    ("expect_error", False),
    ("expect", "Sketch 'Hole positions': fully defined"),
    ("expect_re", r"Feature 'M3 counterbores' \[HoleWzd\]: 4 counterbored M3 holes at 4 points, clearance 3\.4, counterbore 6\.2 x 3\.2, rim chamfer 0\.5 x 45 deg, through all; linked: Thru Hole Dia\. = \"screw_d\", C'Bore Dia\. = \"cbore_d\", C'Bore Depth = \"cbore_h\", rim chamfer diameter = "),
    ("sw_exec", {"code": FACES, "render": False, "checkpoint": False}),
    ("expect", "T24 faces: cylinders 3.4 6.2 (8), cones 4"),
    ("sw_parameters", {"action": "set", "name": "cbore_d", "value": 6.5, "render": False}),
    ("expect_error", False),
    ("sw_parameters", {"action": "set", "name": "rim_c", "value": 0.3, "render": False}),
    ("expect_error", False),
    ("sw_exec", {"code": FACES, "render": False, "checkpoint": False}),
    ("expect", "T24 faces: cylinders 3.4 6.5 (8), cones 4"),
    ("sw_check", {"action": "health"}),
    ("expect", "INFO wizard sketch"),
    ("expect_not", "ERROR R2"),
    ("expect_re", r"HEALTH: clean"),
    ("sw_session", {"action": "close", "name": PLATE, "discard": True}),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": BOX, "overwrite": True}),
    ("sw_exec", {"code": SHELL, "render": False}),
    ("expect_error", False),
    ("expect_re", r"Feature 'Hollow' \[Shell\]: walls 2 mm inside, 1 open face, thickness@Hollow = \"wall\"; volume 24000 -> 7152 mm3\."),
    ("sw_parameters", {"action": "set", "name": "wall", "value": 3, "render": False}),
    ("expect_error", False),
    ("expect_re", r"volume 7152(\.0+)? -> 10\d\d\d"),
    ("sw_session", {"action": "close", "name": BOX, "discard": True}),
]
