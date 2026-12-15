# Phase 2 of docs/DESIGN.md, A8 and the intent rules: s.Missing() lists exactly what is still free in an under-defined sketch and leaves the
# sketch as it was; Close() fails with that list; a waiver stores it; nothing dimensions a sketch automatically (R17, the Exec guard); the
# intent notes R7, R19, R20, R22, R23 fire, and Sk.StrictIntent turns them into a failure. Unsaved scratch part, closed at the end.

ARC = r"""
SkSketch a = Sk.Begin("Front Plane", "Arc path");
SkPath p = a.Path(60, 0).LineTo(80, 0).TangentTo(90, 10).LineTo(90, 30).ArcTo(80, 30, 70, 30).LineTo(60, 30).Close();
string before = a.RelationCount() + " relations, " + SkRead.StatusName(a.S.GetConstrainedStatus());
SkFree f = a.Missing();
string after = a.RelationCount() + " relations, " + SkRead.StatusName(a.S.GetConstrainedStatus());
if (before != after) Fail("Missing changed the sketch: " + before + " -> " + after);
print("restore ok: " + after);
print("count " + f.Count + " exact " + f.Exact + " groups " + f.Groups() + (f.Seconds < 45 ? " in time" : " SLOW " + Ctx.N(f.Seconds) + " s"));
SkArc t = p.Arcs[0], c = p.Arcs[1]; SkLine l0 = p.Lines[0], l1 = p.Lines[1], l3 = p.Lines[3];
// the facts that are always true: the corner round and the cap blend into the right side, the cap is a half round
a.Tangent(t, l1); a.Tangent(l1, c); a.Horizontal(c.Start, c.End);
SkFree g = a.Missing();
print("after three relations: " + g.Count + " (" + g.Groups() + ")");
// the datum and the sizes: bottom edge on the origin's X axis, located from the origin; overall width and height; one round size
a.Horizontal(a.Origin, l0.Start); a.DistH(a.Origin, l0.Start, "path_x", 60);
a.Dist(l3, l1, "path_w", 30); a.Length(l3, "path_h", 30);
a.Rad(t, "round_r", 10); a.Equal(t, c);
a.Missing();
a.Close();
"""

ARM = r"""
SkSketch r = Sk.Begin("Top Plane", "Arm");
SkLine arm = r.Line(0, 0, 30, 40); r.Coincident(arm.Start, r.Origin); r.Length(arm, "arm_len", 50);
r.Missing();
r.Close(allowUnderDefined: "the arm angle is set in the assembly");
"""

LOOSE = r"""
SkSketch m = Sk.Begin("Right Plane", "Loose slot");
SkSlot sl = m.Slot(-20, 0, 20, 0, 8);
m.Length(sl.Axis, "slot_len_cc", 40); m.Dist(sl.Side1, sl.Side2, "slot_w", 8);
m.Close();
"""

LOOSE_OK = LOOSE.replace("m.Close();", "m.Midpoint(m.Origin, sl.Axis);\nm.Close();")

NOTES = r"""
Par.Set("hole_pitch", 20);
SkSketch n = Sk.Begin("Front Plane", "Plate notes");
SkRect r = n.CornerRect(-30, -20, 30, 20);
n.DistH(n.Origin, r.BL, "plate_left", 30); n.DistV(n.Origin, r.BL, "plate_low", 20);
n.Length(r.Bottom, "w", 60); n.Length(r.Left, "plate_ang", 40);
SkCircle h1 = n.Circle(-10, 0, 6.6667), h2 = n.Circle(10, 0, 6.6667);
n.Dia(h1, "hole_d"); n.Equal(h1, h2);
n.Horizontal(n.Origin, h1.Center); n.Horizontal(h1.Center, h2.Center);
n.DistH(n.Origin, h1.Center, "hole_x", 10); n.DistH(h1.Center, h2.Center, "pitch_x", 20);
n.Close();
"""

STRICT = "Sk.StrictIntent = true;\n" + NOTES.replace("Plate notes", "Plate strict")

FLATS = r"""
SkSketch q = Sk.Begin("Top Plane", "Slot flats");
SkSlot sl = q.Slot(-20, 0, 20, 0, 8);
q.Midpoint(q.Origin, sl.Axis); q.DistH(sl.Side1.Start, sl.Side1.End, "slot_flat", 40); q.Dist(sl.Side1, sl.Side2, "slot_w", 8);
q.Close();
"""

AUTO_NAME = r"""
SkSketch z = Sk.Begin("Top Plane", "Auto name");
SkCircle c = z.Circle(0, 0, 10); z.Coincident(c.Center, z.Origin); z.Dia(c, "auto_1");
z.Close();
"""

STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("capture", ("doc", r"New part from [^:]+: (.+?) \(part")),

    # M1: the arc path lists exactly its 9 degrees of freedom, puts the sketch back, and closes once intent calls state them
    ("sw_exec", {"code": ARC}),
    ("expect_error", False),
    ("expect", "Missing in 'Arc path': 9 degrees of freedom free (position 2, shape 3, size 4). Found by trial dimensions and relations, all removed again"),
    ("expect", "1. [position] the group "),
    ("expect", "is tied to nothing: it slides horizontally ("),
    ("expect", "(60, 0) is 60 mm right of the origin)"),
    ("expect", "is level with the origin)"),
    ("expect", "length is free (20 mm now)"),
    ("expect", "radius is free (10 mm now)"),
    ("expect", "(90, 10) slides along the arc; nothing says where it stops"),
    ("expect", "(80, 30) swings about its end P"),
    ("expect", "(70, 30) slides along the arc"),
    ("expect", "intent? "),
    ("expect", "never dimension to the tangent point"),
    ("expect", "restore ok: "),
    ("expect", "count 9 exact True groups position 2, shape 3, size 4 in time"),
    ("expect", "after three relations: 6 (position 2, size 4)"),
    ("expect", "Missing in 'Arc path': nothing; it is fully defined."),
    ("expect", "Sketch 'Arc path': fully defined, 6 segments"),
    ("expect", "4 dimensions (path_x 60 mm, path_w 30 mm, path_h 30 mm, round_r 10 mm)"),
    ("expect", "is a sketch fillet (10 mm, tangent to L"),
    ("expect_not", "auto_"),

    # a line pinned at one end: its direction is the one free decision; a waiver stores it
    ("sw_exec", {"code": ARM}),
    ("expect_error", False),
    ("expect", "Missing in 'Arm': 1 degree of freedom free (shape 1)"),
    ("expect", "direction is free: it turns about P"),
    ("expect", "s.Angle("),
    ("expect", "(WAIVED: the arm angle is set in the assembly)"),
    ("expect", "SKETCH NOTE: waived with 1 degree(s) of freedom free: "),

    # Close() refuses an under-defined sketch with the list; the slot is centred on both origin axes, and the hint says so
    ("sw_exec", {"code": LOOSE}),
    ("expect_error", True),
    ("expect", "is UNDER DEFINED (R1): 2 degrees of freedom are free (position 2): "),
    ("expect", "Missing in 'Loose slot': 2 degrees of freedom free (position 2)"),
    ("expect", "centred on the origin's vertical axis"),
    ("expect", "centred on the origin's horizontal axis"),
    ("expect", "s.Midpoint(s.Origin"),
    ("expect", "ROLLED BACK"),
    ("sw_exec", {"code": LOOSE_OK}),
    ("expect_error", False),
    ("expect", "Sketch 'Loose slot': fully defined"),
    ("expect_not", "SKETCH NOTE"),

    # intent notes on a fully defined sketch
    ("sw_exec", {"code": NOTES}),
    ("expect_error", False),
    ("expect", "Sketch 'Plate notes': fully defined"),
    ("expect", "'Plate notes' is centred on the origin's vertical axis, but plate_left (30 mm) locates it from the origin to one side"),
    ("expect", "'Plate notes' is centred on the origin's horizontal axis, but plate_low (20 mm)"),
    ("expect", "SKETCH NOTE: w does not say what it controls"),
    ("expect", "plate_ang is a length (40 mm); a name ending in _ang reads as an angle (R22)"),
    ("expect", "hole_d = 6.6667 mm has more than 3 decimals and no parameter"),
    ("expect", "pitch_x (20 mm) equals parameter 'hole_pitch' but is not bound to it"),
    ("sw_exec", {"code": STRICT}),
    ("expect_error", True),
    ("expect", "sketch 'Plate strict' has "),
    ("expect", "intent note(s) and Sk.StrictIntent is on"),
    ("expect", "ROLLED BACK"),

    # R19: a size measured between tangent points
    ("sw_exec", {"code": FLATS}),
    ("expect_error", False),
    ("expect", "Sketch 'Slot flats': fully defined"),
    ("expect", "slot_flat measures to P"),
    ("expect", "(a tangent point): it moves when the radius changes"),
    ("expect_not", "sketch fillet"),

    # R17: no automatic dimensioning, by call or by name
    ("sw_exec", {"code": "doc.SketchManager.FullyDefineSketch(true, true, 0, true, 1, null, 1, null, 0, 0);"}),
    ("expect_error", True),
    ("expect", "REFUSED: the script asks SOLIDWORKS to dimension a sketch automatically ("),
    ("expect", "Nothing was run."),
    ("sw_exec", {"code": "SkSketch s = Sk.Begin(\"Top Plane\", \"x\");\ns.AutoDefine();\ns.Close();"}),
    ("expect_error", True),
    ("expect", "REFUSED: the script asks SOLIDWORKS to dimension a sketch automatically ("),
    ("sw_exec", {"code": AUTO_NAME}),
    ("expect_error", True),
    ("expect", "dimension name 'auto_1' is reserved for automatic dimensions, which a part never contains (R17)"),

    ("sw_session", {"action": "close", "name": "{doc}", "discard": True}),
    ("expect_error", False),
]
