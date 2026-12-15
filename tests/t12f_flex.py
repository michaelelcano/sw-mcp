# Phase 2 of docs/DESIGN.md, E3 sw_check flex, on t11's parameter plate (its build script copied here): bad arguments refused before
# anything changes; named parameters and a range where every case rebuilds cleanly; a range that pushes the holes off the plate (as
# t11's REVERTED step does) reported as a failing case with the part put back (volume, rebuild problems and the whole equation table as
# at the start); every plain parameter with the default ranges, the expression and the unused parameter skipped and listed; max_cases
# cutting a run short; and a refusal of a file this server did not create (a scratch copy of t01's plate in %TEMP%, as t06 does; skipped
# when t01 has not saved its plate).
# Scratch part in <work_dir>\tests, created by this test and closed at the end.
import os, shutil

from host import work  # work_dir from tests/host.py; the folder is made on Windows only
OUT = work("tests")
PLATE = os.path.join(OUT, "t12f_plate.SLDPRT")

# sw_check picks the check with this argument (src/Check.cs); flex itself takes parameters, ranges and max_cases. timeout_s is accepted
# by every tool; 300 s keeps a slow run from going pending whatever sw_check's default is (flex stops starting cases at 70 % of it).
CHECK_ARG = "action"


def flex(**kw):
    d = {CHECK_ARG: "flex", "timeout_s": 300}
    d.update(kw)
    return ("sw_check", d)


# t11's plate, unchanged: 120 x 80 x 6, two holes 10 mm at hole_pitch = plate_w - 2 * hole_inset, two rows, top chamfer.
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

# A stand-in for a user's file: a copy of t01's plate where this server never wrote (t06 does the same).
import ntpath  # noqa: E402
import host  # noqa: E402  (paths from tests/host.py; the copy is made on Windows only)
SRC = ntpath.join(host.WORK, "t01_plate.SLDPRT")
GUARD_DIR = ntpath.join(host.TEMP, "sw-mcp-guard")
USER = ntpath.join(GUARD_DIR, "t12f_user.SLDPRT")
USER_STEPS = []
try:
    if not host.WINDOWS:
        raise OSError("not on Windows")
    os.makedirs(GUARD_DIR, exist_ok=True)
    shutil.copyfile(SRC, USER)
    USER_STEPS = [
        ("sw_session", {"action": "open", "path": USER}),
        ("expect_error", False),
        flex(),
        ("expect_error", True),
        # CheckFlex says "REFUSED: sw_check flex sets parameters and rebuilds, so it runs only on parts this server created; ...
        # Nothing was changed."; sw_check may refuse first with Session.UserFileRefusal ("REFUSED: sw_check flex would change ...").
        ("expect", "REFUSED"),
        ("expect", "sw_check flex"),
        ("expect_not", "FLEX:"),
        ("sw_session", {"action": "close", "name": "t12f_user"}),
        ("expect_error", False),
    ]
except OSError as e:
    print("t12f: user-file refusal steps skipped (%s)" % e)

START_VOLUME = "volume 55516.38 mm3"
PUT_BACK = "Put back: equations as at the start; volume 55516.38 mm3, the same as at the start"

STEPS = USER_STEPS + [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PLATE, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": BUILD}),
    ("expect_error", False),
    ("sw_parameters", {"action": "bind", "dimension": "angle@Top chamfer", "name": "edge_a"}),
    ("expect_error", False),
    ("expect", START_VOLUME),
    ("sw_session", {"action": "save"}),
    ("expect_error", False),
    # the equation table at the start, compared after every flex
    ("sw_inspect", {"sections": ["equations"]}),
    ("capture", ("eqs", r"(Equations and global variables: \d+[\s\S]*)")),

    # 1. bad arguments: refused, nothing changed
    flex(parameters=["no_such"]),
    ("expect_error", True),
    ("expect", "No parameter named 'no_such' in"),
    ("expect", "Nothing was changed."),
    flex(ranges={"row_n": [1.5, 3]}),
    ("expect_error", True),
    ("expect", "ranges: row_n is a count, so both ends must be whole numbers of at least 1, not 1.5"),
    flex(ranges={"plate_w": [100]}),
    ("expect_error", True),
    ("expect", "ranges: the value for plate_w must be [low, high]"),

    # 2. every case rebuilds cleanly: four named parameters, plate_w over a given range, the rest on the defaults
    flex(parameters=["plate_w", "plate_t", "hole_d", "edge_a"], ranges={"plate_w": [100, 150]}),
    ("expect_error", False),
    ("expect", "FLEX: 8 of 8 cases rebuild cleanly."),
    ("expect", "ok    plate_w 120 -> 100 mm: volume 45936.38 mm3 (-9580); faces 14"),
    ("expect", "ok    plate_w 120 -> 150 mm: volume 69886.38 mm3 (+14370); faces 14"),
    ("expect", "ok    plate_t 6 -> 4.8 mm"),
    ("expect", "ok    plate_t 6 -> 7.5 mm"),
    ("expect", "ok    hole_d 10 -> 8 mm"),
    ("expect", "ok    hole_d 10 -> 12.5 mm"),
    ("expect", "ok    edge_a 45 -> 40.5 deg"),
    ("expect", "ok    edge_a 45 -> 49.5 deg"),
    ("expect_not", "FAIL"),
    ("expect_not", "Not run"),
    ("expect", PUT_BACK),
    ("sw_inspect", {"sections": ["equations"]}),
    ("expect", "{eqs}"),

    # 3. a range that breaks the cut: hole_inset -10 puts the holes outside the plate (CutNotIntersectModel, t11)
    flex(parameters=["hole_inset"], ranges={"hole_inset": [-10, 25]}),
    ("expect_error", False),
    ("expect", "FLEX: 1 of 2 cases rebuild cleanly."),
    ("expect", "FAIL  hole_inset 20 -> -10 mm: "),
    ("expect", "rebuild error Holes: CutNotIntersectModel"),
    ("expect", "ok    hole_inset 20 -> 25 mm"),
    ("expect", PUT_BACK),
    ("expect", "rebuild problems none."),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", START_VOLUME),
    ("expect", "rebuild problems: none"),
    ("sw_inspect", {"sections": ["equations"]}),
    ("expect", "{eqs}"),
    ("sw_parameters", {}),
    ("expect", "hole_inset = 20 mm (length)"),
    ("expect", "hole_pitch = \"plate_w\" - 2 * \"hole_inset\" -> 80 mm (length)"),

    # 4. the defaults: every plain parameter that drives something (8 of them, 2 cases each); the expression and the unused one listed
    flex(),
    ("expect_error", False),
    ("expect", "of 16 cases rebuild cleanly"),
    ("expect", "plate_w 120 -> 96 mm"),
    ("expect", "plate_d 80 -> 64 mm"),
    ("expect", "plate_d 80 -> 100 mm"),
    ("expect", "hole_inset 20 -> 16 mm"),
    ("expect", "row_n 2 -> 1:"),
    ("expect", "row_n 2 -> 3:"),
    ("expect", "edge_c 1 -> 0.8 mm"),
    ("expect", "edge_c 1 -> 1.25 mm"),
    ("expect", "Skipped: hole_pitch (an expression of other parameters, \"plate_w\" - 2 * \"hole_inset\", so it follows them); spare (drives nothing)."),
    ("expect_not", "Not run"),
    ("expect", PUT_BACK),
    ("sw_inspect", {"sections": ["equations"]}),
    ("expect", "{eqs}"),

    # 5. max_cases: the first two cases run, the rest are listed
    flex(parameters=["plate_w", "plate_d"], max_cases=2),
    ("expect_error", False),
    ("expect", "FLEX: 2 of 2 cases rebuild cleanly; 2 more not run (listed below)."),
    ("expect", "Not run (max_cases 2): plate_d 80 -> 64 mm, plate_d 80 -> 100 mm."),
    ("expect", PUT_BACK),

    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", START_VOLUME),
    ("expect", "rebuild problems: none"),
    ("sw_session", {"action": "close", "name": PLATE, "discard": True}),
    ("expect_error", False),
    ("sw_status", {}),
    ("expect_not", "t12f_"),
    ("expect_not", "CommandInProgress was found ON"),
]
