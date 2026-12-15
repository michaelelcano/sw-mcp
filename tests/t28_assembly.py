# Phase 10, assemblies through the library (docs/DESIGN.md X1 to X6, M25, M26, R28; lib/Asm.cs, lib/AsmRead.cs), on two scratch parts
# as in probe P70: a 60 x 40 x 6 plate with a 6.2 hole at its centre (the hole wall named "Hole wall" with Pick.Name) and a 6 x 20
# pin (its side named "Pin side"), saved to <work_dir>\tests, and an assembly t28_asm.SLDASM beside them:
#  - Asm.Insert: the first component is fixed at the origin (M25), the second floats where it was put; a taken name is refused;
#  - mates to datums: two coincident plane pairs, then a Close that fails naming what is still free (it slides along Y) and the
#    plane that would hold it, then a distance "Pin lift" bound to the assembly parameter lift; Asm.Close passes;
#  - a conflicting coincident Top/Top is deleted again, naming the mate it fights ('Pin lift');
#  - Par.Set lift 3 and sw_parameters set lift 4 each move the pin, read back by AsmRead.Lines through sw_inspect (the pin's y
#    origin is +-lift; its sign is SOLIDWORKS' choice, so the expectations allow either);
#  - Asm.Shared writes lift to t28.equations.txt from the assembly, Asm.LinkAll links both parts and leaves the assembly (the owner);
#  - a third component with no mates fails Close ("it moves freely"); a concentric mate to the named hole wall leaves it sliding
#    along Y and turning about Y (Concentric is UNCONFIRMED, probe P78, so either outcome is accepted); Close(allowFree) records the
#    waiver and sw_check health reports it as NOTE A1.
# Needs the in-process host (sw_session load_host). Everything is closed with discard at the end; the part files and the equation
# file are scratch files this test makes again on each run. The equation file left by an earlier run is deleted first: Par.Share
# (so Asm.Shared) does not rewrite a file this server has no record of writing (review 2026-12-12), and a run before that rule did
# not record it.
import ntpath
import sys

from host import work  # work_dir from tests/host.py; the folder is made on Windows only

OUT = work("tests")
PLATE = ntpath.join(OUT, "t28_plate.SLDPRT")
PIN = ntpath.join(OUT, "t28_pin.SLDPRT")
ASM = ntpath.join(OUT, "t28_asm.SLDASM")
EQ = ntpath.join(OUT, "t28.equations.txt")

PLATE_BUILD = r"""
Par.Set("plate_w", 60); Par.Set("plate_d", 40); Par.Set("plate_t", 6); Par.Set("hole_d", 6.2);
SkSketch s = Sk.Begin("Top Plane", "Plate sketch").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 60, 40); s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "plate_w", 60).Bind("plate_w"); s.Length(r.Left, "plate_d", 40).Bind("plate_d");
SkCircle h = s.Circle(0, 0, 6.2); s.Coincident(h.Center, s.Origin); s.Dia(h, "hole_d", 6.2).Bind("hole_d");
s.Close();
Ft.Extrude("Plate", "Plate sketch", Ft.Blind("plate_t"));
Pick.Name(Pick.CylFaces("Plate", 1)[0], "Hole wall");
print("named: Hole wall");
"""

PIN_BUILD = r"""
Par.Set("pin_d", 6); Par.Set("pin_h", 20);
SkSketch s = Sk.Begin("Top Plane", "Pin sketch").For(Sk.Use.Boss);
SkCircle c = s.Circle(0, 0, 6); s.Coincident(c.Center, s.Origin); s.Dia(c, "pin_d", 6).Bind("pin_d");
s.Close();
Ft.Extrude("Pin", "Pin sketch", Ft.Blind("pin_h"));
Pick.Name(Pick.CylFaces("Pin", 1)[0], "Pin side");
print("named: Pin side");
"""

INSERT = r"""
Asm.Insert(@"__PLATE__", "Base plate");
Asm.Insert(@"__PIN__", "Pin", 0, 30, 0);
try { Asm.Insert(@"__PIN__", "Pin", 50, 0, 0); } catch (__ScriptFail e) { print("same name: " + e.Message); }
try { Asm.Coincident("Coincident1", Asm.Comp("Pin").Plane("Top Plane"), "Top Plane"); } catch (__ScriptFail e) { print("default name: " + e.Message); }
"""

MATES = r"""
AsmComp plate = Asm.Comp("Base plate"), pin = Asm.Comp("Pin");
Par.Set("lift", 2, note: "pin top plane above the plate's top plane");
Asm.Coincident("Pin on plate centre X", pin.Plane("Right Plane"), plate.Plane("Right Plane"));
Asm.Coincident("Pin on plate centre Z", pin.Plane("Front Plane"), plate.Plane("Front Plane"));
try { Asm.Close(); print("early close passed"); } catch (__ScriptFail e) { print("early close: " + e.Message); }
Asm.Distance("Pin lift", pin.Plane("Top Plane"), plate.Plane("Top Plane"), 2, "lift");
Asm.Close();
"""

CONFLICT = r"""
AsmComp plate = Asm.Comp("Base plate"), pin = Asm.Comp("Pin");
try { Asm.Coincident("Pin flush", pin.Plane("Top Plane"), plate.Plane("Top Plane")); print("conflict kept"); }
catch (__ScriptFail e) { print("conflict: " + e.Message); }
foreach (string l in AsmRead.Lines(doc)) print(l);
"""

LIFT3 = r"""
Par.Set("lift", 3);
doc.EditRebuild3();
foreach (string l in AsmRead.Lines(doc)) print(l);
"""

SHARE = r"""
Asm.Shared(@"__EQ__", "lift");
Asm.LinkAll(@"__EQ__");
"""

SPARE = r"""
Asm.Insert(@"__PIN__", "Spare pin", 40, 30, 0);
try { Asm.Close(); print("closed with a loose pin"); } catch (__ScriptFail e) { print("close: " + e.Message); }
"""

CONCENTRIC = r"""
AsmComp plate = Asm.Comp("Base plate"), spare = Asm.Comp("Spare pin");
try { Asm.Concentric("Spare pin in hole", spare.Face("Pin side"), plate.Face("Hole wall")); }
catch (__ScriptFail e) { print("concentric failed: " + e.Message); }
try { Asm.Close(); print("closed with a loose pin"); } catch (__ScriptFail e) { print("close: " + e.Message); }
"""

WAIVE = r"""
Asm.Close(allowFree: "the spare pin is left loose on purpose (t28)");
"""


def code(s):
    return s.replace("__PLATE__", PLATE).replace("__PIN__", PIN).replace("__EQ__", EQ)


STEPS = [
    ("run", {"argv": [sys.executable, "-c", "import os, sys; os.path.exists(sys.argv[1]) and os.remove(sys.argv[1])", EQ], "timeout_s": 30}),
    ("expect_error", False),
    ("sw_session", {"action": "load_host"}),

    # the two parts, as in P70, each with a named face
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_exec", {"code": PLATE_BUILD, "render": False}),
    ("expect", "named: Hole wall"),
    ("sw_session", {"action": "save_as", "path": PLATE, "overwrite": True}),
    ("sw_session", {"action": "close", "name": PLATE, "discard": True}),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_exec", {"code": PIN_BUILD, "render": False}),
    ("expect", "named: Pin side"),
    ("sw_session", {"action": "save_as", "path": PIN, "overwrite": True}),
    ("sw_session", {"action": "close", "name": PIN, "discard": True}),

    # X1: the assembly and its components (M25)
    ("sw_session", {"action": "new", "kind": "assembly"}),
    ("sw_session", {"action": "save_as", "path": ASM, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": code(INSERT), "render": False}),
    ("expect_error", False),
    ("expect", "Component 'Base plate': t28_plate.SLDPRT, the first in the assembly, so it is fixed at the origin with its planes on the assembly's (M25)."),
    ("expect", "Component 'Pin': t28_pin.SLDPRT at (0, 30, 0) mm, floating: mate it until it is fully placed (Asm.Close checks)."),
    ("expect", "same name: the name 'Pin' is taken: the component 'Pin' (t28_pin.SLDPRT) already has it"),
    ("expect", "default name: 'Coincident1' is a SOLIDWORKS default name; give the mate a purpose name"),

    # X2: mates to datums, the Close check, a parameter on the distance
    ("sw_exec", {"code": MATES, "render": False}),
    ("expect_error", False),
    ("expect", "Mate 'Pin on plate centre X': coincident, Pin Right Plane to Base plate Right Plane. Pin is not fully placed yet: it still slides along Y and Z and turns about X."),
    ("expect", "Mate 'Pin on plate centre Z': coincident, Pin Front Plane to Base plate Front Plane. Pin is not fully placed yet: it still slides along Y."),
    ("expect", "early close: assembly t28_asm.SLDASM is not finished (Asm.Close), 1 error: A1 component 'Pin': Pin has 2 mates (Pin on plate centre X, "
               "Pin on plate centre Z) and is not fully placed: it still slides along Y. Fix: add a Distance or Coincident from Pin's Top Plane (it faces Y) "
               "to a plane facing Y of a placed component or to the assembly's Top Plane"),
    ("expect", "Mate 'Pin lift': distance 2 mm = lift, Pin Top Plane to Base plate Top Plane. Pin is fully placed."),
    ("expect", "Assembly t28_asm.SLDASM: 2 components, 3 mates; every component is fully placed, no mate is in error."),

    # a conflicting mate is deleted again, naming the one it fights
    ("sw_exec", {"code": CONFLICT, "render": False}),
    ("expect_error", False),
    ("expect_re", r"conflict: mate 'Pin flush' (over-defines Pin|is in error): it fights mate [^(]*'Pin lift'[^(]* \(SOLIDWORKS (error|warning) \d+ on 'Pin flush'"),
    ("expect", "Asm.DeleteMate(\"Pin lift\")"),
    ("expect_not", "mate 'Pin flush': coincident"),
    ("expect", "mate 'Pin lift': distance 2 mm = lift, Pin Top Plane to Base plate Top Plane, ok"),

    # the parameter moves the pin: Par.Set in a script, then sw_parameters (X3 read-back through sw_inspect)
    ("sw_exec", {"code": LIFT3, "render": False}),
    ("expect_error", False),
    ("expect", "Base plate: t28_plate.SLDPRT, fixed, origin at (0, 0, 0) mm"),
    ("expect_re", r"Pin: t28_pin\.SLDPRT, floating, fully placed, origin at \(0, -?3, 0\) mm"),
    ("expect", "mate 'Pin lift': distance 3 mm = lift, Pin Top Plane to Base plate Top Plane, ok"),
    ("sw_parameters", {"action": "set", "name": "lift", "value": 4}),
    ("sw_inspect", {"sections": ["components"]}),
    ("expect_re", r"Pin: t28_pin\.SLDPRT, floating, fully placed, origin at \(0, -?4, 0\) mm"),

    # X5: the project equation file, owned by the assembly, linked into the parts
    ("sw_exec", {"code": code(SHARE), "render": False}),
    ("expect_error", False),
    ("expect", "Shared 1 parameter to "),
    ("expect", "linked Base plate, Pin; not linked because they own values of the file (they share, the others link): the assembly (lift)"),
    ("sw_inspect", {"sections": ["components"]}),
    ("expect", "t28.equations.txt: linked into Base plate, Pin; it holds lift = "),

    # A1 on a third component: no mates, then a concentric only, then a waiver
    ("sw_exec", {"code": code(SPARE), "render": False}),
    ("expect", "Component 'Spare pin': t28_pin.SLDPRT at (40, 30, 0) mm, floating"),
    ("expect", "1 error: A1 component 'Spare pin': Spare pin has no mates and is not fully placed: it moves freely."),
    ("sw_exec", {"code": CONCENTRIC, "render": False}),
    ("expect_re", r"Mate 'Spare pin in hole': concentric, Spare pin face 'Pin side' to Base plate face 'Hole wall'\.|concentric failed: "),
    ("expect_re", r"Spare pin has 1 mate \(Spare pin in hole\) and is not fully placed: it still slides along Y and turns about Y|"
                  r"Spare pin has no mates and is not fully placed: it moves freely"),
    ("sw_exec", {"code": WAIVE, "render": False}),
    ("expect", "every component is fully placed except Spare pin (free accepted: the spare pin is left loose on purpose (t28)), no mate is in error."),
    ("sw_check", {"action": "health"}),
    ("expect", "NOTE A1 component 'Spare pin'"),
    ("expect", "Waived: free accepted: the spare pin is left loose on purpose (t28)"),
    ("expect", "HEALTH: clean"),

    ("sw_session", {"action": "close", "name": ASM, "discard": True}),
]
