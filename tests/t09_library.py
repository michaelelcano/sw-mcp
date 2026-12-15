# Phase 1 of docs/DESIGN.md: the modeling library (lib/*.cs) inside sw_exec. Library failures reported at the script's line (P27), sketch
# axes on the three base planes (A1), every Phase 1 entity and relation (A2, A3) with a refused Fix and a conflicting relation, every
# dimension kind with an over-defining and a wrong-size one (A4), no dialog, the read-back matching the builder's report (A6, D1), an
# under-defined sketch refused and rolled back (A5), parameters (B1), a failed script's equations put back (4.9 a), the two-hole plate
# with every dimension bound (B3, C1, the Phase 1 checkpoint part), and a Sk.Begin script refused without the in-process host.
# Needs the host registered (addin\register-host.ps1). Works on new, unsaved parts only and closes them without saving.

LIB_FAIL = 'print("start");\nprint(Par.Get("nope"));'

AXES = r"""
string[] planes = { "Front Plane", "Top Plane", "Right Plane" };
foreach (string pl in planes)
{
    SkSketch s = Sk.Begin(pl, "axes " + pl.Split(' ')[0].ToLowerInvariant());
    SkCircle c = s.Circle(10, 5, 4);
    s.DistH(s.Origin, c.Center, "cx", 10); s.DistV(s.Origin, c.Center, "cy", 5); s.Dia(c, "d", 4);
    double[] m = s.ToModel(10, 5);
    s.Close();
    print(pl + " point (10, 5) is model (" + Ctx.N(m[0]) + ", " + Ctx.N(m[1]) + ", " + Ctx.N(m[2]) + ")");
}
"""

REL = r"""
SkSketch s = Sk.Begin("Front Plane", "rel test");
SkRect r = s.CornerRect(0, 0, 40, 20);
print("rect relations " + s.RelationCount());
s.Coincident(r.BL, s.Origin);
SkLine l1 = s.Line(50, 0, 70, 0); s.Collinear(l1, r.Bottom);
SkLine l2 = s.Line(50, 10, 70, 10); s.Parallel(l2, l1);
SkLine l3 = s.Line(80, 0, 80, 20); s.Perpendicular(l3, l1);
SkCircle c1 = s.Circle(20, 40, 10), c2 = s.Circle(21, 40, 6); s.Concentric(c1, c2);
SkCircle c3 = s.Circle(50, 40, 10); s.Equal(c1, c3);
SkCircle c4 = s.Circle(50.5, 40, 10); s.Coradial(c3, c4);
SkLine l4 = s.Line(10, 45, 30, 45); s.Tangent(l4, c1); s.Horizontal(l4);
s.Vertical(l1.Start, l2.Start);
s.Horizontal(r.TR, l3.End);
SkPoint m = l1.Mid;
SkLine cl = s.CLine(100, -10, 100, 30); s.Vertical(cl);
SkPoint pa = s.Point(90, 0), pb = s.Point(110, 0); s.Symmetric(pa, pb, cl);
SkLine la = s.Line(120, 0, 140, 20), lb = s.Line(120, 20, 140, 0); SkPoint px = s.Point(130, 10); s.AtIntersection(px, la, lb);
print("relations " + s.RelationCount());
try { s.Fix(px); } catch (__ScriptFail e) { print("fix: " + e.Message); }
try { s.Horizontal(l3); } catch (__ScriptFail e) { print("conflict: " + e.Message); }
print("relations after conflict " + s.RelationCount());
s.Report();
s.Close(allowUnderDefined: "relation test sketch");
"""

DIMS = r"""
SkSketch s = Sk.Begin("Top Plane", "dim test");
SkRect r = s.CenterRect(0, 0, 60, 40);
print("center rect relations " + s.RelationCount());
s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "w", 60);
s.Length(r.Left, "h", 40);
SkCircle c = s.Circle(15, 8, 6);
s.Dia(c, "hole_d", 6);
s.DistH(s.Origin, c.Center, "hx", 15);
s.DistV(s.Origin, c.Center, "hy", 8);
SkCircle c2 = s.Circle(-15, 8, 8);
s.Horizontal(c2.Center, c.Center);
s.Dist(c.Center, c2.Center, "pitch", 30);
s.Rad(c2, "r2", 4);
SkLine l = s.Line(-20, -10, -10, -5);
s.Length(l, "l_len", Math.Sqrt(125));
s.Angle(l, r.Bottom, "tilt", Math.Atan2(5, 10) * 180 / Math.PI);
s.DistH(s.Origin, l.Start, "lx", 20);
s.DistV(s.Origin, l.Start, "ly", 10);
try { s.Length(r.Top, "w2"); } catch (__ScriptFail e) { print("overdef: " + e.Message); }
SkCircle c3 = s.Circle(0, -12, 3);
try { s.Dia(c3, "c3_d", 4); } catch (__ScriptFail e) { print("size: " + e.Message); }
s.Dia(c3, "c3_d", 3);
s.Vertical(c3.Center, s.Origin);
s.DistV(s.Origin, c3.Center, "c3_y", 12);
s.Report();
s.Close();
"""

UNDER = r"""
SkSketch s = Sk.Begin("Front Plane", "loose");
SkCircle c = s.Circle(5, 5, 4);
s.Dia(c, "d", 4);
s.Close();
"""

PARAMS = r"""
Par.Set("base_w", 50, note: "test width");
Par.SetAngle("tilt_a", 30);
Par.SetCount("n_holes", 2);
Par.Expr("half_w", "\"base_w\" / 2");
print("half_w " + Ctx.N(Par.Get("half_w")) + ", tilt " + Ctx.N(Par.Get("tilt_a")) + ", n " + Ctx.N(Par.Get("n_holes")));
print("eval " + Ctx.N(Par.Eval("\"base_w\" * 3")));
try { Par.Set("Bad Name", 1); } catch (__ScriptFail e) { print("name: " + e.Message); }
try { Par.Set("sin", 1); } catch (__ScriptFail e) { print("reserved: " + e.Message); }
"""

# Changes a parameter, adds one, binds a new sketch's dimension, then fails: the equation table must come back as it was (4.9 a).
EQ_FAIL = r"""
Par.Set("base_w", 70);
Par.Set("extra_v", 5);
SkSketch s = Sk.Begin("Right Plane", "eq sketch");
SkCircle c = s.Circle(0, 50, 70);
s.Vertical(c.Center, s.Origin);
s.DistV(s.Origin, c.Center, "cy", 50);
s.Dia(c, "dia", 70).Bind("base_w");
s.Close();
print("equations now " + doc.GetEquationMgr().GetCount());
Fail("stop after binding, on purpose");
"""

# The Phase 1 checkpoint part: a 120 x 80 x 6 plate with two 10 mm holes 20 mm in from the short edges, every dimension bound to a
# global variable. Volume 120 * 80 * 6 - 2 * pi * 25 * 6 = 56657.52 mm3.
PLATE = r"""
Par.Set("plate_w", 120, note: "plate width, along X");
Par.Set("plate_d", 80, note: "plate depth, along Z");
Par.Set("plate_t", 6, note: "plate thickness, along Y");
Par.Set("hole_d", 10, note: "hole diameter");
Par.Set("hole_inset", 20, note: "hole centre from the short edge");

SkSketch s = Sk.Begin("Top Plane", "Base profile").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 120, 80);
s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "width", 120).Bind("plate_w");
s.Length(r.Left, "depth", 80).Bind("plate_d");
s.Close();
Ft.Extrude("Plate", "Base profile", Ft.Blind("plate_t"));

SkSketch h = Sk.Begin("Top Plane", "Hole profile").For(Sk.Use.Cut);
SkCircle a = h.Circle(-40, 0, 10), b = h.Circle(40, 0, 10);
SkLine axis = h.CLine(a.Center, b.Center);
h.Horizontal(axis);
h.Midpoint(h.Origin, axis);
h.Equal(a, b);
h.Dia(a, "dia", 10).Bind("hole_d");
h.DistH(a.Center, b.Center, "pitch", 80).Bind("\"plate_w\" - 2 * \"hole_inset\"");
h.Close();
Ft.Cut("Holes", "Hole profile", Ft.ThroughAllBoth());
"""

WIDER = 'Par.Set("plate_w", 140);\ndoc.EditRebuild3();'
BACK = 'Par.Set("plate_w", 120);\ndoc.EditRebuild3();'
BEGIN_ONLY = 'SkSketch s = Sk.Begin("Front Plane", "never");'

STEPS = [
    ("sw_session", {"action": "load_host"}),
    ("expect_error", False),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("capture", ("docA", r"New part from [^:]+: (.+?) \(part")),
    # P27: a library failure is a Fail, reported at the script's own line
    ("sw_exec", {"code": LIB_FAIL}),
    ("expect_error", True),
    ("expect", "SCRIPT FAILED: Fail: there is no parameter 'nope' at line 2: print(Par.Get(\"nope\"));"),
    ("expect_not", "inside helper"),
    # A1: axes on the three base planes (PROBES P12)
    ("sw_exec", {"code": AXES}),
    ("expect_error", False),
    ("expect", "Sketch 'axes front' begun on Front Plane: sketch x = model +X, sketch y = model +Y, normal = model +Z; mm."),
    ("expect", "Sketch 'axes top' begun on Top Plane: sketch x = model +X, sketch y = model -Z, normal = model +Y; mm."),
    ("expect", "Sketch 'axes right' begun on Right Plane: sketch x = model -Z, sketch y = model +Y, normal = model +X; mm."),
    ("expect", "Front Plane point (10, 5) is model (10, 5, 0)"),
    ("expect", "Top Plane point (10, 5) is model (10, 0, -5)"),
    ("expect", "Right Plane point (10, 5) is model (0, 5, -10)"),
    ("expect", "Sketch 'axes front': fully defined, 1 segments, 0 relations, 3 dimensions (cx 10 mm, cy 5 mm, d 4 mm)."),
    ("expect", "Sketch 'axes right': fully defined"),
    # A2, A3: entities and every Phase 1 relation; Fix refused; a redundant relation refused and taken out again
    ("sw_exec", {"code": REL}),
    ("expect_error", False),
    ("expect", "rect relations 4"),
    ("expect", "relations 19"),
    ("expect", "is refused (R2)"),
    ("expect", "over-defines the sketch"),
    ("expect", "relations after conflict 19"),
    ("expect", "[free]"),
    ("expect", "(WAIVED: relation test sketch)"),
    # A4: each dimension kind, by name; an over-defining one and a wrong-size one refused; no dialog
    ("sw_exec", {"code": DIMS}),
    ("expect_error", False),
    ("expect", "center rect relations 6"),
    ("expect", "overdef: dimension w2 (length of L"),
    ("expect", "would over-define the sketch"),
    ("expect", "size: dimension c3_d measures 3 but 4 was expected"),
    ("expect", "Sketch 'dim test': fully defined"),
    ("expect", "13 dimensions (w 60 mm, h 40 mm, hole_d 6 mm, hx 15 mm, hy 8 mm, pitch 30 mm, r2 4 mm, l_len 11.1803 mm, tilt 26.5651 deg, lx 20 mm, ly 10 mm, c3_d 3 mm, c3_y 12 mm)"),
    ("capture", ("report", r"(Sketch 'dim test' \(2D.*(?:\n  .*)*?\n  dimensions:(?:\n    .*)+)")),
    ("sw_dialog", {}),
    ("expect", "No standard dialogs are open."),
    ("sw_inspect", {"sections": ["dimensions"], "feature": "dim test"}),
    ("expect", "tilt@dim test"),
    ("expect", "c3_y@dim test"),
    # D1: the read-back out of process is the builder's own report
    ("sw_inspect", {"sections": ["sketch"], "feature": "dim test"}),
    ("expect", "{report}"),
    ("expect", "FULLY DEFINED"),
    ("expect", "diameter of C"),
    ("expect_not", "NOT TIED"),
    ("expect", "w@dim test = 60 mm, length of L0.1"),
    # A5, A8: an under-defined sketch is refused with what is free and rolled back
    ("sw_exec", {"code": UNDER}),
    ("expect_error", True),
    ("expect", "is UNDER DEFINED (R1): 2 degrees of freedom are free (position 2): C"),
    ("expect", "Missing in 'loose': 2 degrees of freedom free (position 2)"),
    ("expect", "is tied to nothing: it slides horizontally"),
    ("expect", "is 5 mm right of the origin"),
    ("expect", "Close(allowUnderDefined: \"reason\") at line 5: s.Close();"),
    ("expect", "ROLLED BACK"),
    # B1
    ("sw_exec", {"code": PARAMS}),
    ("expect_error", False),
    ("expect", "half_w 25, tilt 30, n 2"),
    ("expect", "eval 150"),
    ("expect", "name: parameter name 'Bad Name' is not allowed"),
    ("expect", "reserved: parameter name 'sin' is a SOLIDWORKS equation function"),
    # 4.9 a: a failed script's parameter changes and links are taken back with its features
    ("sw_exec", {"code": EQ_FAIL}),
    ("expect_error", True),
    ("expect", "Fail: stop after binding, on purpose"),
    ("expect", "EQUATIONS RESTORED"),
    ("expect", "ROLLED BACK"),
    ("expect_not", "Equations: "),
    ("sw_inspect", {"sections": ["equations"]}),
    ("expect", "Equations and global variables: 4"),
    ("expect", "test width  -> 50"),
    ("expect_not", "extra_v"),
    ("expect_not", "eq sketch"),
    ("sw_session", {"action": "close", "name": "{docA}", "discard": True}),
    ("expect_error", False),

    # The Phase 1 plate: every dimension bound, the model follows a parameter
    ("sw_session", {"action": "new", "kind": "part"}),
    ("capture", ("docB", r"New part from [^:]+: (.+?) \(part")),
    ("sw_exec", {"code": PLATE}),
    ("expect_error", False),
    ("expect", "Sketch 'Base profile': fully defined"),
    ("expect", "(width = \"plate_w\", depth = \"plate_d\")"),
    ("expect", "Feature 'Plate' [Extrusion] from 'Base profile': blind 6 mm along model +Y, depth@Plate = \"plate_t\""),
    ("expect", "Sketch 'Hole profile': fully defined"),
    ("expect", "Feature 'Holes' [ICE] from 'Hole profile': through all, both directions; volume 57600 -> 56657.5222 mm3."),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "volume 56657.52 mm3"),
    ("expect", "(all fully defined)"),
    ("expect", "rebuild problems: none"),
    ("sw_inspect", {"sections": ["sketch"], "feature": "Hole profile"}),
    ("expect", "used by Holes [ICE]"),
    ("expect", "midpoint origin L"),
    ("expect", "pitch@Hole profile = 80 mm, horizontal distance P"),
    ("expect", "plate_w"),
    ("sw_exec", {"code": WIDER}),
    ("expect_error", False),
    ("expect", "volume 56657.52 -> 66257.52 mm3"),
    ("sw_exec", {"code": BACK}),
    ("expect", "volume 66257.52 -> 56657.52 mm3"),
    # Without the host: refused before anything runs; forced out of process, the library refuses by itself
    ("sw_session", {"action": "unload_host"}),
    ("expect_error", False),
    ("sw_exec", {"code": BEGIN_ONLY}),
    ("expect_error", True),
    ("expect", "REFUSED"),
    ("expect", "Sk.Begin"),
    ("sw_exec", {"code": BEGIN_ONLY, "allow_out_of_process_sketch": True}),
    ("expect_error", True),
    ("expect", "Sk.Begin runs only inside SOLIDWORKS"),
    ("expect", "Measured change: none"),
    ("sw_session", {"action": "load_host"}),
    ("expect_error", False),
    ("sw_session", {"action": "close", "name": "{docB}", "discard": True}),
    ("expect_error", False),
]
