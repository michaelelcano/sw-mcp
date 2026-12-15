# T8 (docs/DESIGN.md section 8, Phase 8): one base cabinet from cab_w, cab_h, cab_d and ply_t, built the way the library builds
# cabinets (sw_guide cabinets): a master part with a body per panel (two sides, top, bottom, back, one shelf, one door), 32 mm line
# boring on both sides (a front and a rear row each, Ft.LineBore), and the door on two hinge cups (Ft.HingeCup).
# Pass when:
#  1. changing cab_h re-flows every panel and the hole count (720 -> 900: each row goes from 21 to 26 holes, 84 -> 104 in all, and
#     every body's box is the one the parameters give);
#  2. the cut list matches the bodies (each row's L x W x T is its body's box, the sides and the top / bottom pair up);
#  3. every panel DXF matches its panel 1:1, with its holes on depth layers (sw_export per_body: seven files, every check passed);
#  4. the assembly rebuilds with every component following (Cab.Assemble, one door mate, cab_h back to 720, Cab.Follows).
# Scratch files in <work_dir>\tests and <work_dir>\tests\T8_cabinet, made by this test and closed at the end. Needs the in-process
# host and the wiring of sw_inspect's cutlist section (src/Tools.cs).
import ntpath

from host import work

OUT = work("tests")
ASMDIR = work("tests", "T8_cabinet")
MASTER = ntpath.join(OUT, "T8_cabinet.SLDPRT")
ASM = ntpath.join(ASMDIR, "T8_base.SLDASM")
CSV = ntpath.join(OUT, "T8_cutlist.csv")
DXF = ntpath.join(OUT, "T8_panel.dxf")
PANELS = ["Side left", "Side right", "Bottom", "Top", "Back", "Shelf", "Door"]

W, D, PLY, BACK, TOE, REVEAL = 600, 560, 18, 6, 100, 2


def boxes(h):
    """Each panel's box [x0, y0, z0, x1, y1, z1] in mm at cabinet height h, as the brief's parameters give it."""
    shelf = TOE + (h - TOE) / 2
    return {
        "Side left": [0, 0, 0, PLY, h, D],
        "Side right": [W - PLY, 0, 0, W, h, D],
        "Bottom": [PLY, TOE, BACK, W - PLY, TOE + PLY, D],
        "Top": [PLY, h - PLY, BACK, W - PLY, h, D],
        "Back": [PLY, TOE, 0, W - PLY, h, BACK],
        "Shelf": [PLY, shelf, BACK, W - PLY, shelf + PLY, D - 20],
        "Door": [REVEAL, TOE + REVEAL, D + 2, W - REVEAL, h - REVEAL, D + 2 + PLY],
    }


def num(v):
    return ("%.4f" % v).rstrip("0").rstrip(".")


def box_text(b):
    return "[" + ", ".join(num(v) for v in b) + "]"


def row(h):
    return int((h - 37 - 37) / 32) + 1


BUILD = r"""
Cab.Start(w: 600, h: 720, d: 560, ply: 18);
Par.Set("shelf_setback", 20, note: "shelf front behind the carcass front");
Par.Set("door_gap", 2, note: "door back face in front of the carcass front");
Par.Expr("shelf_y", "\"toe_h\" + (\"cab_h\" - \"toe_h\") / 2", note: "shelf underside above the floor");
string inner = "\"cab_w\" - 2 * \"ply_t\"", deep = "\"cab_d\" - \"back_t\"";
Cab.Panel("Side left", "X", 0, 0, 0, "ply_t", "cab_h", "cab_d", material: "birch plywood", band: "front");
Cab.Panel("Side right", "X", "\"cab_w\" - \"ply_t\"", 0, 0, "ply_t", "cab_h", "cab_d", material: "birch plywood", band: "front");
Cab.Panel("Bottom", "Y", "ply_t", "toe_h", "back_t", inner, "ply_t", deep, material: "birch plywood", band: "front");
Cab.Panel("Top", "Y", "ply_t", "\"cab_h\" - \"ply_t\"", "back_t", inner, "ply_t", deep, material: "birch plywood", band: "front");
Cab.Panel("Back", "Z", "ply_t", "toe_h", 0, inner, "\"cab_h\" - \"toe_h\"", "back_t", material: "hardboard", grain: "none");
Cab.Panel("Shelf", "Y", "ply_t", "shelf_y", "back_t", inner, "ply_t", "\"cab_d\" - \"back_t\" - \"shelf_setback\"", material: "birch plywood", band: "front");
Cab.Panel("Door", "Z", "reveal", "\"toe_h\" + \"reveal\"", "\"cab_d\" + \"door_gap\"", "\"cab_w\" - 2 * \"reveal\"", "\"cab_h\" - \"toe_h\" - 2 * \"reveal\"", "ply_t",
    material: "birch plywood", lengthAxis: "Y", band: "left, right, top, bottom");
Ft.LineBore("Left front bores", Cab.Face("Side left", "right"), Cab.Edge("Side left", "right", "front"));
Ft.LineBore("Left rear bores", Cab.Face("Side left", "right"), Cab.Edge("Side left", "right", "back"));
Ft.LineBore("Right front bores", Cab.Face("Side right", "left"), Cab.Edge("Side right", "left", "front"));
Ft.LineBore("Right rear bores", Cab.Face("Side right", "left"), Cab.Edge("Side right", "left", "back"));
Ft.HingeCup("Door hinge cups", Cab.Face("Door", "back"), Cab.Edge("Door", "back", "left"));
"""

READ = r"""
foreach (string p in new string[] { "Side left", "Side right", "Bottom", "Top", "Back", "Shelf", "Door" }) print(p + ": " + Bodies.BoxText(Cab.Body(p)));
Expect.Holes(5, __HOLES__); Expect.Holes(35, 2); Expect.Bodies(7); Expect.FullyDefined();
"""

ASSEMBLE = r"""
Cab.Assemble(@"__ASMDIR__", "T8_base", new string[] { "Door" }, true);
"""

MATE = r"""
Asm.Coincident("Door height", Asm.Comp("{door}").Plane("Top Plane"), "Top Plane");
Asm.Close(allowFree: "the door swings on its hinges");
"""


def read(h):
    return READ.replace("__HOLES__", str(4 * row(h)))


def box_steps(h):
    b = boxes(h)
    return [("expect", p + ": " + box_text(b[p])) for p in PANELS] + [("expect", "EXPECT ok: %d holes of 5 mm" % (4 * row(h))),
                                                                     ("expect", "EXPECT ok: 2 holes of 35 mm"),
                                                                     ("expect", "EXPECT ok: 7 visible solid bodies"),
                                                                     ("expect", "EXPECT ok: 12 sketches fully defined")]


def lwt(b):
    """A box's sizes, largest first: the cut list's L x W x T for a panel whose length is its longest side."""
    return " x ".join(num(v) for v in sorted([b[3] - b[0], b[4] - b[1], b[5] - b[2]], reverse=True))


B720 = boxes(720)

STEPS = [
    ("sw_session", {"action": "load_host"}),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": MASTER, "overwrite": True}),
    ("stop_on_error", True),
    ("sw_exec", {"code": BUILD, "render": False, "timeout_s": 420}),
    ("expect", "Cabinet parameters set (17): cab_w 600, cab_h 720, cab_d 560, ply_t 18,"),
    ("expect", "Line bore 'Left front bores': 21 holes dia 5 x 13 mm deep on a 32 mm pitch along model +Y"),
    ("expect", "Hinge cups 'Door hinge cups': 2 cups dia 35 x 13 mm deep"),
    ("sw_session", {"action": "save"}),
    ("sw_exec", {"code": read(720), "render": False}),
] + box_steps(720) + [

    # ---------------------------------------------------------------- 1. cab_h re-flows every panel and the hole count
    ("sw_parameters", {"action": "set", "name": "cab_h", "value": 900}),
    ("sw_exec", {"code": read(900), "render": False}),
] + box_steps(900) + [
    ("sw_parameters", {"action": "set", "name": "cab_h", "value": 720}),
    ("sw_exec", {"code": read(720), "render": False}),
] + box_steps(720) + [
    ("sw_session", {"action": "save"}),
    ("stop_on_error", False),

    # ---------------------------------------------------------------- 2. the cut list matches the bodies
    ("sw_inspect", {"sections": ["cutlist"]}),
    ("expect", "Cut list of T8_cabinet.SLDPRT: 7 panels in 5 rows"),
    ("expect_re", r"2 x Side (left, Side right|right, Side left): " + lwt(B720["Side left"]) + r" mm, birch plywood, grain L \(L along Y\), banded front \(L 720\); "
                  r"42 holes: 42 x dia 5 x 13 deep \(face\)"),
    ("expect_re", r"2 x (Bottom, Top|Top, Bottom): " + lwt(B720["Top"]) + r" mm, birch plywood, grain L \(L along X\), banded front \(L 564\); no holes"),
    ("expect", "1 x Back: " + lwt(B720["Back"]) + " mm, hardboard, no grain (L along Y), no banding; no holes"),
    ("expect", "1 x Shelf: " + lwt(B720["Shelf"]) + " mm, birch plywood, grain L (L along X), banded front (L 564); no holes"),
    ("expect", "1 x Door: " + lwt(B720["Door"]) + " mm, birch plywood, grain L (L along Y), banded left (L 616), right (L 616), top (W 596), bottom (W 596); "
               "2 holes: 2 x dia 35 x 13 deep (face)"),
    ("sw_export", {"path": CSV, "table": "cutlist", "overwrite": True}),
    ("expect_error", False),
    ("expect", "Cut list: 5 rows for 7 panels of T8_cabinet.SLDPRT"),

    # ---------------------------------------------------------------- 3. every panel DXF 1:1, holes on depth layers
    ("sw_export", {"path": DXF, "dxf_mode": "face", "per_body": True, "overwrite": True}),
    ("expect_error", False),
    ("expect", "7 of 7 files written, every check passed."),
] + [("expect", "Exported " + ntpath.join(OUT, "T8_panel-" + p + ".dxf")) for p in PANELS] + [
    ("expect", "MATCH 1:1 with the model (body 'Side left' 720 x 560 mm)"),
    ("expect", "MATCH 1:1 with the model (body 'Side right' 720 x 560 mm)"),
    ("expect", "MATCH 1:1 with the model (body 'Bottom' 564 x 554 mm)"),
    ("expect", "MATCH 1:1 with the model (body 'Top' 564 x 554 mm)"),
    ("expect", "MATCH 1:1 with the model (body 'Back' 620 x 564 mm)"),
    ("expect", "MATCH 1:1 with the model (body 'Shelf' 564 x 534 mm)"),
    ("expect", "MATCH 1:1 with the model (body 'Door' 616 x 596 mm)"),
    ("expect_re", r"DRILL_5_D13 42 circles\.[\s\S]*DRILL_5_D13 42 circles\."),
    ("expect", "DRILL_35_D13 2 circles."),
    ("expect", "Hole check: 42 of 42 openings of the face are circles at their places, 1:1."),
    ("expect", "Hole check: 2 of 2 openings of the face are circles at their places, 1:1."),
    ("expect_not", "MISMATCH"),
    ("expect_not", "HOLE CHECK FAILED"),
    ("note", "T8: a 'TEXT IN THE DXF' line on each file is the seat's licence watermark, reported and left in the file."),

    # ---------------------------------------------------------------- 4. the assembly follows the master
    ("sw_exec", {"code": ASSEMBLE.replace("__ASMDIR__", ASMDIR), "render": False, "timeout_s": 300}),
    ("expect_error", False),
    ("expect", "7 parts saved from the bodies of T8_cabinet.SLDPRT by feature 'Save panels'"),
    ("capture", ("door", r"floating for a mate: (.+?) \(for example")),
    ("sw_exec", {"code": MATE, "render": False}),
    ("expect_error", False),
    ("expect", "Mate 'Door height': coincident, "),
    ("expect", "(free accepted: the door swings on its hinges), no mate is in error."),
    ("sw_session", {"action": "save"}),
    ("sw_session", {"action": "activate", "name": "T8_cabinet.SLDPRT"}),
    ("sw_session", {"action": "save"}),
    ("sw_parameters", {"action": "set", "name": "cab_h", "value": 900}),
    ("expect_error", False),
    ("sw_session", {"action": "save"}),
    ("sw_session", {"action": "activate", "name": "T8_base.SLDASM"}),
    ("sw_exec", {"code": "Cab.Follows(@\"" + MASTER + "\");", "render": False, "timeout_s": 300}),
    ("expect_error", False),
    ("expect", "Assembly T8_base.SLDASM follows T8_cabinet.SLDPRT: after a rebuild, 7 of 7 components match their panel bodies in volume and box"),
    ("sw_check", {"action": "health"}),
    ("expect", "Waived: free accepted: the door swings on its hinges"),

    ("sw_session", {"action": "close", "name": ASM, "discard": True}),
    ("sw_session", {"action": "close", "name": MASTER, "discard": True}),
]
