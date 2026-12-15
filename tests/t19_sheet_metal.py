# t19 sheet metal (DESIGN Phase 5, FR4: N1 to N4, R26, R27 and P42's inch parameters). Written against the DRAFT lib/FtSheet.cs before
# P39 to P42 ran: fix the expectations from their results, not the other way round. Scratch parts in <work_dir>\tests, created by this
# test and closed at the end without saving.
# - N1: a 200 x 120 plate from a closed CenterRect and a U channel from an open Path, both carrying sm_t (written in inches, M13),
#   sm_r ("sm_t", a placeholder) and sm_k (0.44, a placeholder); sw_parameters set sm_t 0.1875in, then Sm.Sync (DESIGN's hook in
#   sw_parameters set is not wired: src/Params.cs), rebuilds both at 4.7625 mm.
# - N2: two edge flanges (50 mm up on the +X edge, 40 mm down on the -X edge, material inside, from the outer virtual sharp) and one
#   30 degree sketched bend on a line located from the origin (bend1_x); a radius with no reason is refused (R27); Ft.EditFlange
#   (DESIGN's Ft.Edit, not dispatched yet: lib/FtEdit.cs) changes one flange angle and puts it back.
# - N3: the flat DXF has its bend lines on BEND_UP / BEND_DOWN, CUT holds the rest, and the extents equal the flat worked by hand to
#   0.01 mm: BA = A*pi/180*(r + K*t), OSSB = (r + t)*tan(A/2), BD = 2*OSSB - BA; flat = 200 + 50 + 40 - 2*BD90 (the sketched bend
#   bends flat material, so it does not change the flat): 267.9267 x 120 at t = r = 6.35, 273.445 x 120 at t = r = 4.7625. Then in
#   inches after the thickness change.
# - N4: Sm.Bends lists 3 bends with angle, direction, radius, K, BA, BD, bend-line length and the distances to the outer edges, and
#   folds the part again; the CSV parses.
# - R26: an 8 mm hole 11 mm from the sketched bend's line is noted twice (2.5 t + r = 22.225, and under 1.5 t = 9.525: drill it).
# N5 (brake and plasma check) is optional and not drafted: no lines for it here.
# health clean needs Rules.cs to know sheet metal (R26/R27 in health, the Flat-Pattern's own sketches skipped, R14's sheet-metal
# default names); until then that step fails on purpose.
import math
import ntpath
import re

import host
from host import work, PROJECTS

PLATE = ntpath.join(work("tests"), "t19_plate.SLDPRT")
CHANNEL = ntpath.join(work("tests"), "t19_channel.SLDPRT")
CSV = ntpath.join(work("tests"), "t19_plate_bends.csv")
DXF = ntpath.join(work("tests"), "t19_plate.dxf")
DXF_IN = ntpath.join(work("tests"), "t19_plate_in.dxf")
TOOL_DXF = ntpath.join(work("tests"), "t19_plate_tool.dxf")
TOOL_CSV = ntpath.join(work("tests"), "t19_plate_tool_bends.csv")
# Sm.BendsCsv and Sm.FlatDxf write over a file only when created.txt lists it (audit 2026-12-14, B7); a copy left by a run from
# before that check is not listed, so this test's own script outputs are removed first (Windows only, as host makes folders).
if host.WINDOWS:
    import os
    for _old in (CSV, DXF, DXF_IN):
        if os.path.exists(_old):
            os.remove(_old)
DELIVERED = PROJECTS + r"projects\_sw-mcp-tests\t19\t19_plate.SLDPRT"
PLASMA_DIR = PROJECTS + r"projects\_sw-mcp-tests\t19\plasma"

K = 0.44
T1 = 0.25 * 25.4      # 6.35
T2 = 0.1875 * 25.4    # 4.7625


def ba(a, t, r=None):
    r = t if r is None else r
    return a * math.pi / 180 * (r + K * t)


def bd(a, t, r=None):
    r = t if r is None else r
    return 2 * (r + t) * math.tan(math.radians(a) / 2) - ba(a, t, r)


def flat(t):
    return 200 + 50 + 40 - 2 * bd(90, t)


def n4(v):
    """The text Ctx.N prints: rounded to 4 decimals, trailing zeros dropped."""
    s = ("%.4f" % round(v, 4)).rstrip("0").rstrip(".")
    return "0" if s in ("", "-0") else s


def near(v, tol=0.01):
    """A regex for any Ctx.N text within tol of v (steps of 0.0001)."""
    k = int(round(tol / 0.0001))
    alts = sorted({n4(v + i * 0.0001) for i in range(-k, k + 1)}, key=len, reverse=True)
    return "(?:" + "|".join(re.escape(a) for a in alts) + ")(?![0-9])"


def pair(a, b, tol=0.01):
    return "(?:%s x %s|%s x %s)" % (near(a, tol), near(b, tol), near(b, tol), near(a, tol))


def edges(a, b):
    return "(?:%s mm and %s|%s mm and %s) mm" % (near(a), near(b), near(b), near(a))


# The flat at t = r = 6.35, measured along X from the bend centres: the base's flat face runs to +-(100 - (r + t)) = +-87.3, each
# 90 degree bend adds BA, the flanges add their length less OSSB.
L1, L2 = 50 - (T1 + T1) + ba(90, T1) / 2, 40 - (T1 + T1) + ba(90, T1) / 2      # right flange and left lip: bend line to the free end
F1 = flat(T1)
RIGHT_EDGES = (L1, F1 - L1)
LEFT_EDGES = (L2, F1 - L2)
LEFT_END = -(100 - 2 * T1) - ba(90, T1) - (40 - 2 * T1)                           # the flat's -X end, the base's flat face kept
BEND1_EDGES = (-60 - LEFT_END, F1 - (-60 - LEFT_END))
KEEP = 2.5 * T1 + T1
PLASMA = 1.5 * T1

MEMBERS = r"""
// The Y (mm) of the largest planar face facing +Y (sign 1) or -Y (sign -1): the sheet's top or bottom face, flanges or not.
static double TopY(int sign)
{
  IFace2 best = null; double ba = 0;
  foreach (IFace2 f in Pick.Faces(0, sign, 0)) { double a = f.GetArea(); if (a > ba) { ba = a; best = f; } }
  if (best == null) Fail("no planar face facing " + (sign > 0 ? "+Y" : "-Y"));
  return ((double[])((ISurface)best.GetSurface()).PlaneParams)[4] * 1000;
}
static string[] SplitCsv(string line)
{
  List<string> r = new List<string>(); StringBuilder b = new StringBuilder(); bool q = false;
  for (int i = 0; i < line.Length; i++)
  {
    char c = line[i];
    if (q) { if (c == '"') { if (i + 1 < line.Length && line[i + 1] == '"') { b.Append('"'); i++; } else q = false; } else b.Append(c); }
    else if (c == '"') q = true; else if (c == ',') { r.Add(b.ToString()); b.Length = 0; } else b.Append(c);
  }
  r.Add(b.ToString()); return r.ToArray();
}
"""

PARAMS = r"""
Sm.SetIn("sm_t", 0.25, "plate thickness, 1/4 in (M13)");
Par.Expr("sm_r", "\"sm_t\"", "placeholder: inside bend radius = sm_t until the die is chosen (M10, M11)");
Par.Expr("sm_k", "0.44", "placeholder: K-factor for mild steel until a test bend sets it (M10)");
Par.Set("plate_w", 200, note: "plate width, along X");
Par.Set("plate_d", 120, note: "plate depth, along Z");
Par.Set("flange_h", 50, note: "+X flange height, from the outer virtual sharp");
Par.Set("lip_h", 40, note: "-X lip height, from the outer virtual sharp");
Par.Set("hole_d", 20, note: "centre hole");
Par.Set("pin_d", 8, note: "pin hole, close to the bend on purpose (R26)");
Par.Set("pin_x", 45, note: "pin hole from the origin, toward -X");
Par.Set("pin_z", 30, note: "pin hole from the origin, toward +Z");
Par.Set("bend1_x", 60, note: "sketched bend line from the origin, toward -X");
Par.SetAngle("bend1_a", 30, note: "sketched bend angle");
"""

PLATE_BUILD = r"""
SkSketch s = Sk.Begin("Top Plane", "Plate profile").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 200, 120); s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "plate_w", 200).Bind("plate_w"); s.Length(r.Left, "plate_d", 120).Bind("plate_d");
s.Close();
Ft.BaseFlange("Plate", "Plate profile");
"""

FLANGES = r"""
Ft.EdgeFlange("Right flange", Pick.EdgeAt(100, TopY(1), 0), "flange_h");
Ft.EdgeFlange("Left lip", Pick.EdgeAt(-100, TopY(-1), 0), "lip_h");
"""

REFUSED_RADIUS = r"""
Ft.EdgeFlange("Odd flange", Pick.EdgeAt(0, TopY(1), 60), 30, radius: 3);
"""

HOLES = r"""
double yTop = TopY(1);
SkSketch h = Sk.Begin(Pick.FaceAt(0, yTop, 30), "Hole sketch").For(Sk.Use.Cut);
SkCircle big = h.Circle(0, 0, 20); h.Coincident(big.Center, h.Origin); h.Dia(big, "hole_d", 20).Bind("hole_d");
double[] q = h.FromModel(-45, yTop, 30);
SkCircle pin = h.Circle(q[0], q[1], 8); h.Dia(pin, "pin_d", 8).Bind("pin_d");
if (Math.Abs(Math.Abs(q[0]) - 45) < 1e-6) { h.DistH(h.Origin, pin.Center, "pin_x", 45).Bind("pin_x"); h.DistV(h.Origin, pin.Center, "pin_z", 30).Bind("pin_z"); }
else { h.DistV(h.Origin, pin.Center, "pin_x", 45).Bind("pin_x"); h.DistH(h.Origin, pin.Center, "pin_z", 30).Bind("pin_z"); }
h.Close();
Ft.Cut("Holes", "Hole sketch", Ft.ThroughAllBoth());
"""

BEND = r"""
double yTop = TopY(1);
SkSketch b = Sk.Begin(Pick.FaceAt(0, yTop, 30), "Bend 1 line");
double[] p = b.FromModel(-60, yTop, -40), q = b.FromModel(-60, yTop, 40);
SkLine l = b.Line(p[0], p[1], q[0], q[1]);
if (l.IsVertical) { b.Vertical(l); b.DistH(b.Origin, l.Start, "bend1_x", 60).Bind("bend1_x"); b.DistV(b.Origin, l.Start, "bend1_z0", 40); }
else { b.Horizontal(l); b.DistV(b.Origin, l.Start, "bend1_x", 60).Bind("bend1_x"); b.DistH(b.Origin, l.Start, "bend1_z0", 40); }
b.Length(l, "bend1_len", 80);
b.Close();
Ft.SketchedBend("Bend 1", Pick.FaceAt(0, yTop, 30), "Bend 1 line", "bend1_a", fixedFace: new double[] { 0, yTop, 30 });
"""

BENDS = r"""
SmFlat f = Sm.Bends();
Func<string, SmBend> by = n => f.Bends.FirstOrDefault(x => x.Feature == n);
SmBend rf = by("Right flange"), ll = by("Left lip");
bool ud = rf != null && ll != null && (rf.Direction == "up" || rf.Direction == "down") && (ll.Direction == "up" || ll.Direction == "down");
print("T19 bends: " + string.Join("; ", f.Bends.Select(x => "'" + x.Feature + "' " + Ctx.N(x.Angle) + " " + x.Direction + " r " + Ctx.N(x.Radius)).ToArray()) +
  "; edge flanges opposite: " + (ud && rf.Direction != ll.Direction));
"""

CSV_CODE = r"""
string path = @"CSV_PATH";
Sm.BendsCsv(path);
string[] rows = File.ReadAllLines(path); List<string> bad = new List<string>(), angles = new List<string>();
for (int i = 1; i < rows.Length; i++) { string[] c = SplitCsv(rows[i]); if (c.Length != 12) bad.Add("row " + i + " has " + c.Length + " fields"); else angles.Add(c[2] + " " + c[3]); }
print("T19 CSV: header " + SplitCsv(rows[0]).Length + " columns, " + (rows.Length - 1) + " rows, " + (bad.Count == 0 ? "every row 12 fields" : string.Join("; ", bad.ToArray())) +
  "; angles " + string.Join(", ", angles.OrderBy(a => a, StringComparer.Ordinal).ToArray()));
""".replace("CSV_PATH", CSV)

CHANNEL_BUILD = r"""
Sm.SetIn("sm_t", 0.25, "channel thickness, 1/4 in (M13)");
Par.Expr("sm_r", "\"sm_t\"", "placeholder: inside bend radius = sm_t until the die is chosen (M10, M11)");
Par.Expr("sm_k", "0.44", "placeholder: K-factor for mild steel until a test bend sets it (M10)");
Par.Set("chan_w", 100, note: "channel width at the sketch line");
Par.Set("chan_h", 60, note: "leg height at the sketch line");
Par.Set("chan_len", 150, note: "channel length, mid plane");
SkSketch s = Sk.Begin("Front Plane", "Channel profile").For(Sk.Use.Any);   // Sk.Use.Flange once Sk.cs has it (DESIGN N1)
SkPath u = s.Path(-50, 60).LineTo(-50, 0).LineTo(50, 0).LineTo(50, 60);
SkLine left = u.Lines[0], bottom = u.Lines[1], right = u.Lines[2];
s.Equal(left, right); s.Midpoint(s.Origin, bottom);
s.Length(bottom, "chan_w", 100).Bind("chan_w"); s.Length(left, "chan_h", 60).Bind("chan_h");
s.Close();
Ft.BaseFlange("Channel", "Channel profile", depth: Ft.MidPlane("chan_len"));
"""

PLACEHOLDERS = r"thickness 6\.35 mm = sm_t, bend radius 6\.35 mm = sm_r \(placeholder\), K 0\.44 = sm_k \(placeholder\)"


def bend_line(name, angle, t, edge_pair, direction=r"(?:up|down)"):
    return (r"Bend \d+ '%s'[^\n]*: %s deg %s, inside r %s mm \(placeholder\), K 0\.44 \(placeholder\): BA %s mm, BD %s mm; "
            r"bend line %s mm; to the outer edges %s" % (re.escape(name), n4(angle), direction, re.escape(n4(t)), re.escape(n4(ba(angle, t))),
                                                         re.escape(n4(bd(angle, t))), near(120), edges(*edge_pair)))


STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PLATE, "overwrite": True}),
    ("expect_error", False),
    # N1 and P42: the thickness written in inches, read in mm
    ("sw_exec", {"code": PARAMS, "render": False}),
    ("expect_error", False),
    ("expect", "Parameter sm_t = 0.25in (6.35 mm) 'plate thickness, 1/4 in (M13)."),
    ("sw_exec", {"code": PLATE_BUILD, "members": MEMBERS, "render": False}),
    ("expect_error", False),
    ("expect", "Sketch 'Plate profile': fully defined"),
    ("expect_re", r"Base flange 'Plate' \[\w+\] from 'Plate profile' \(closed: a plate\): " + PLACEHOLDERS + r"; in 'Sheet metal'"),
    # N2: two edge flanges, a refused radius, a sketched bend, an angle edited and put back
    ("sw_exec", {"code": FLANGES, "members": MEMBERS, "render": False}),
    ("expect_error", False),
    ("expect_re", r"Edge flange 'Right flange' \[\w+\] on [^\n]*: 90 deg( \([^)]*\))?, length 50 mm \(flange_len@Right flange profile = \(.flange_h.\) - .sm_t.\) from the outer virtual sharp, "
                  r"material inside, "),
    ("expect_re", r"Edge flange 'Left lip' \[\w+\] on [^\n]*: 90 deg( \([^)]*\))?, length 40 mm \(flange_len@Left lip profile = \(.lip_h.\) - .sm_t.\) from the outer virtual sharp, "
                  r"material inside, "),
    ("sw_exec", {"code": REFUSED_RADIUS, "members": MEMBERS, "render": False}),
    ("expect_error", True),
    ("expect", "a bend radius of its own needs a reason (R27)"),
    ("sw_exec", {"code": HOLES, "members": MEMBERS, "render": False}),
    ("expect_error", False),
    ("expect", "Sketch 'Hole sketch': fully defined"),
    ("sw_exec", {"code": BEND, "members": MEMBERS, "render": False}),
    ("expect_error", False),
    ("expect", "Sketch 'Bend 1 line': fully defined"),
    ("expect_re", r"Sketched bend 'Bend 1' \[\w+\] on line 'Bend 1 line': 30 deg \([^)]*bend1_a[^)]*\), bend centreline, fixed side at \(0, [\d.]+, 30\), "),
    ("sw_exec", {"code": 'Ft.EditFlange("Left lip", angle: 75);', "render": False}),
    ("expect_error", False),
    ("expect_re", r"Edited 'Left lip' \[\w+\]: angle@[^;\n]* 90 -> 75 deg; volume "),
    ("sw_exec", {"code": 'Ft.EditFlange("Left lip", angle: 90);', "render": False}),
    ("expect_error", False),
    ("expect_re", r"Edited 'Left lip' \[\w+\]: angle@[^;\n]* 75 -> 90 deg; volume "),
    # R26 and R27
    ("sw_exec", {"code": "Sm.Check();", "render": False, "checkpoint": False}),
    ("expect_error", False),
    ("expect_re", r"R27 ok: 'Sheet metal' " + PLACEHOLDERS),
    ("expect_not", "R27 ERROR"),
    ("expect_re", r"R26 NOTE: hole 8 mm at \([^)]*\) in the flat is %s mm from bend line \d+; keep holes at least 2\.5 t \+ r = %s mm away"
                  % (near(11), re.escape(n4(KEEP)))),
    ("expect_re", r"R26 NOTE: hole 8 mm at \([^)]*\) in the flat is under 1\.5 t = %s mm: drill it, do not plasma-cut it\." % re.escape(n4(PLASMA))),
    ("expect_re", r"SHEET METAL CHECK: 0 errors, 2 notes \(3 bends, 2 holes and cut-outs; Flat %s mm, thickness 6\.35 mm, 3 bends\)\."
                  % pair(F1, 120)),
    # N4: the bend list, folded again afterwards, and its CSV
    ("sw_exec", {"code": BENDS, "render": False, "checkpoint": False}),
    ("expect_error", False),
    ("expect_re", bend_line("Right flange", 90, T1, RIGHT_EDGES)),
    ("expect_re", bend_line("Left lip", 90, T1, LEFT_EDGES)),
    ("expect_re", bend_line("Bend 1", 30, T1, BEND1_EDGES)),
    ("expect_re", r"Flat %s mm, thickness 6\.35 mm, 3 bends; folded again \('Flat pattern' suppressed\)\." % pair(F1, 120)),
    ("expect", "edge flanges opposite: True"),
    ("expect_not", "BEND NOTE"),
    ("sw_exec", {"code": CSV_CODE, "members": MEMBERS, "render": False, "checkpoint": False}),
    ("expect_error", False),
    ("expect_re", r"T19 CSV: header 12 columns, 3 rows, every row 12 fields; angles 30 (up|down), 90 (up|down), 90 (up|down)"),
    # N3: the flat DXF, layers rewritten, extents against the hand-worked flat
    ("sw_exec", {"code": 'Sm.FlatDxf(@"%s");' % DXF, "render": False, "checkpoint": False}),
    ("expect_error", False),
    ("expect_re", r"Flat DXF [^\n]*t19_plate\.dxf \(mm\): [^\n]*BEND_UP [12]"),
    ("expect_re", r"Flat DXF [^\n]*BEND_DOWN [12]"),
    ("expect_re", r"Flat DXF [^\n]*CUT \d+"),
    ("expect_re", r"3 bend lines \((1 up, 2 down|2 up, 1 down)\) for 3 bends"),
    ("expect_re", r"extents %s mm = the flat %s mm" % (pair(F1, 120), pair(F1, 120))),
    # N3 and N4 through the tools: sw_export flat_pattern (bend lines on by default), sw_export .csv table bends, sw_inspect bends
    ("sw_export", {"path": TOOL_DXF, "dxf_mode": "flat_pattern", "overwrite": True}),
    ("expect_error", False),
    ("expect_re", r"3 bend lines \((1 up, 2 down|2 up, 1 down)\) for 3 bends"),
    ("expect_re", r"Exported [^\n]*t19_plate_tool\.dxf"),
    ("sw_export", {"path": TOOL_CSV, "table": "bends", "overwrite": True}),
    ("expect_error", False),
    ("expect_re", r"Bend list written to [^\n]*: 3 rows"),
    # R14 knows the sheet-metal default names
    ("sw_exec", {"code": 'Feat("Bend 1").Name = "Sketched Bend1";', "render": False, "checkpoint": False}),
    ("expect_error", False),
    ("sw_check", {"action": "health"}),
    ("expect_re", r"Sketched Bend1[^\n]*SOLIDWORKS default name"),
    ("sw_exec", {"code": 'Feat("Sketched Bend1").Name = "Bend 1";', "render": False, "checkpoint": False}),
    ("expect_error", False),
    # N5: the brake check; tooling unknown without a die, t19's test die (V 2 in, 25 t over 48 in), then a die small enough to go over
    ("sw_check", {"action": "bends"}),
    ("expect_error", False),
    ("expect", "BRAKE: tooling unknown: pass die_v"),
    ("sw_check", {"action": "bends", "die_v": 2, "rating_t": 25, "rating_len": 48}),
    ("expect_error", False),
    ("expect", "17.9688 t/ft by the rule of thumb 575 t^2 / V"),
    ("expect_re", r"Bend \d+ 'Left lip': 90 deg (up|down), bend line 120 mm \(4\.7244 in\): 7\.0743 t of 25 t"),
    ("expect", "BRAKE: 0 of 3 bends over the brake"),
    ("sw_check", {"action": "bends", "die_v": 0.5, "rating_t": 25, "rating_len": 48}),
    ("expect_error", True),
    ("expect_re", r"Bend \d+ 'Right flange': 90 deg (up|down), bend line 120 mm \(4\.7244 in\): 28\.2972 t, OVER THE 25 t RATING"),
    ("expect", "BRAKE: 3 of 3 bends over the brake"),
    ("sw_guide", {"topic": "sheet-metal"}),
    ("expect", "sw_guide sheet-metal: plate parts for the plasma table and the press brake"),
    ("sw_inspect", {"sections": ["bends"]}),
    ("expect_error", False),
    ("expect_re", bend_line("Left lip", 90, T1, LEFT_EDGES)),
    ("expect_re", r"3 bends; folded again"),
    # N1 and M13: the thickness changed in inches through the tool, synced into the sheet-metal data
    ("sw_parameters", {"action": "set", "name": "sm_t", "value": "0.1875in", "render": False}),
    ("expect_error", False),
    ("sw_exec", {"code": "Sm.Sync(); Sm.Bends();", "render": False}),
    ("expect_error", False),
    ("expect_re", r"Sheet metal synced: thickness 4\.7625 mm = sm_t, bend radius 4\.7625 mm = sm_r"),
    ("expect_re", r"Flat %s mm, thickness 4\.7625 mm, 3 bends; folded again" % pair(flat(T2), 120)),
    ("sw_exec", {"code": 'Sm.FlatDxf(@"%s", "in");' % DXF_IN, "render": False, "checkpoint": False}),
    ("expect_error", False),
    ("expect_re", r"Flat DXF [^\n]*t19_plate_in\.dxf \(in\): [^\n]*extents %s in = the flat %s in"
                  % (pair(flat(T2) / 25.4, 120 / 25.4, 0.0004), pair(flat(T2) / 25.4, 120 / 25.4, 0.0004))),
    ("sw_check", {"action": "health"}),
    ("expect_re", r"HEALTH: clean"),
    # 4.13 (M15): delivered, then bare file names go to the project folder's plasma\
    ("sw_export", {"path": "t19_plate.dxf"}),
    ("expect_error", True),
    ("expect", "Deliver it first (sw_session deliver), or give a full path"),
    ("sw_session", {"action": "deliver", "path": DELIVERED, "overwrite": True}),
    ("expect_error", False),
    ("expect", "Delivered t19_plate"),
    ("sw_export", {"path": "t19_plate.dxf", "units": "in", "overwrite": True}),
    ("expect_error", False),
    ("expect", "Exported " + PLASMA_DIR + "\\t19_plate.dxf ("),
    ("expect_re", r"3 bend lines \((1 up, 2 down|2 up, 1 down)\) for 3 bends"),
    ("sw_export", {"path": "t19_plate_bends.csv", "table": "bends", "overwrite": True}),
    ("expect_error", False),
    ("expect", "Exported " + PLASMA_DIR + "\\t19_plate_bends.csv"),
    ("sw_session", {"action": "close", "name": DELIVERED, "discard": True}),
    ("expect_error", False),
    # N1: an open profile makes a formed channel; the same parameters, the same thickness change
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": CHANNEL, "overwrite": True}),
    ("sw_exec", {"code": CHANNEL_BUILD, "render": False}),
    ("expect_error", False),
    ("expect", "Sketch 'Channel profile': fully defined"),
    ("expect_re", r"Base flange 'Channel' \[\w+\] from 'Channel profile' \(open: a formed section, mid plane depth 150 mm \([^)]*chan_len[^)]*\)\): "
                  + PLACEHOLDERS),
    ("sw_exec", {"code": "Sm.Bends();", "render": False, "checkpoint": False}),
    ("expect_re", r"thickness 6\.35 mm, 2 bends; folded again"),
    ("sw_parameters", {"action": "set", "name": "sm_t", "value": "0.1875in", "render": False}),
    ("expect_error", False),
    ("sw_exec", {"code": "Sm.Sync(); Sm.Bends();", "render": False}),
    ("expect_error", False),
    ("expect_re", r"Sheet metal synced: thickness 4\.7625 mm = sm_t, bend radius 4\.7625 mm = sm_r"),
    ("expect_re", r"thickness 4\.7625 mm, 2 bends; folded again"),
    ("sw_check", {"action": "health"}),
    ("expect_re", r"HEALTH: clean"),
    ("sw_session", {"action": "close", "name": CHANNEL, "discard": True}),
]
