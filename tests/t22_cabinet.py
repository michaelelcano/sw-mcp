# Phase 8, cabinets (docs/DESIGN.md W1 to W5; lib/Cab.cs, lib/FtBore.cs, src/CutList.cs, src/Export.cs; probe P46), on one scratch
# master part t22_cab.SLDPRT in <work_dir>\tests: a 600 x 720 x 560 base cabinet of 18 mm panels with a 6 mm back.
#  - W1: Cab.Start sets the parameters, Cab.Panel makes seven bodies (two sides, bottom, top, back, shelf, door), each from its own
#    fully defined sketch on a base plane or on '<name> panel plane'; bad arguments are refused before anything is made;
#  - W2: Ft.LineBore front and rear rows on both sides (21 holes each at cab_h 720: int((720 - 37 - 37) / 32) + 1) and Ft.HingeCup on
#    the door (2 cups dia 35, centre 22.5 from the hinge edge); one dowel bore in the shelf's left edge by hand, for the holes file;
#  - W3: the cut list through sw_export table cutlist and sw_inspect cutlist: 7 panels in 5 rows (the sides and top / bottom pair up);
#  - W4: face DXFs by body: the side's outline on CUT with 42 circles on DRILL_5_D13, the door's cups on DRILL_35_D13, the shelf's
#    edge bore in t22_panel-Shelf.holes.csv; every one MATCH 1:1; F4: the named bodies in a STEP and one body per STL;
#  - cab_h 800 moves every panel and makes each row 23 holes;
#  - W5: Cab.Assemble saves the seven parts and t22_cabinet.SLDASM into <work_dir>\tests\t22_cabinet, the door left floating and
#    mated once (Door height); after cab_h goes back to 720 in the master, Cab.Follows finds every component following.
# Needs the in-process host. sw_inspect's cutlist section needs the wiring of src/Tools.cs (the builder's report). The STEP of named
# bodies rests on SaveAs3 writing the selection only, which no probe has confirmed: either outcome is accepted and printed.
# Everything is closed with discard at the end; the files are scratch files this test makes again on each run.
import ntpath
import sys

from host import work  # work_dir from tests/host.py; the folder is made on Windows only

OUT = work("tests")
ASMDIR = work("tests", "t22_cabinet")
MASTER = ntpath.join(OUT, "t22_cab.SLDPRT")
ASM = ntpath.join(ASMDIR, "t22_cabinet.SLDASM")
CSV = ntpath.join(OUT, "t22_cutlist.csv")
DXF = ntpath.join(OUT, "t22_panel.dxf")
DXF_SIDE = ntpath.join(OUT, "t22_panel-Side left.dxf")
DXF_SHELF = ntpath.join(OUT, "t22_panel-Shelf.dxf")
HOLES_SHELF = ntpath.join(OUT, "t22_panel-Shelf.holes.csv")
DXF_DOOR = ntpath.join(OUT, "t22_door.dxf")
STEP = ntpath.join(OUT, "t22_bodies.step")
STL = ntpath.join(OUT, "t22_body.stl")
STL_DOOR = ntpath.join(OUT, "t22_body-Door.stl")

BUILD = r"""
Cab.Start();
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
Expect.Bodies(7); Expect.FullyDefined();
"""

REFUSALS = r"""
try { Cab.Panel("Kick", "Q", 0, 0, 0, 10, 10, 10); } catch (__ScriptFail e) { print("bad thin: " + e.Message); }
try { Cab.Panel("Kick", "Z", 0, 0, "\"cab_d\" - \"cab_d\"", "cab_w", "toe_h", "ply_t"); } catch (__ScriptFail e) { print("zero start: " + e.Message); }
try { Cab.Panel("Kick", "Z", 0, 0, 0, "cab_w", "toe_h", "ply_t", band: "front"); } catch (__ScriptFail e) { print("bad band: " + e.Message); }
try { Cab.Panel("Door", "Z", 0, 0, 0, "cab_w", "toe_h", "ply_t"); } catch (__ScriptFail e) { print("taken: " + e.Message); }
try { Cab.Face("Kick", "left"); } catch (__ScriptFail e) { print("no panel: " + e.Message); }
try { Ft.LineBore("Short row", Cab.Face("Door", "back"), Cab.Edge("Door", "back", "left")); } catch (__ScriptFail e) { print("wrong length: " + e.Message); }
print("panels: " + string.Join(", ", Cab.Panels().OrderBy(x => x).ToArray()));
Expect.Bodies(7);
"""

BORES = r"""
Ft.LineBore("Left front bores", Cab.Face("Side left", "right"), Cab.Edge("Side left", "right", "front"));
Ft.LineBore("Left rear bores", Cab.Face("Side left", "right"), Cab.Edge("Side left", "right", "back"));
Ft.LineBore("Right front bores", Cab.Face("Side right", "left"), Cab.Edge("Side right", "left", "front"));
Ft.LineBore("Right rear bores", Cab.Face("Side right", "left"), Cab.Edge("Side right", "left", "back"));
Ft.HingeCup("Door hinge cups", Cab.Face("Door", "back"), Cab.Edge("Door", "back", "left"));
// one dowel bore in the shelf's left edge, by hand: a hole the shelf's face DXF cannot show
SkSketch s = Sk.Begin(Cab.Face("Shelf", "left"), "Shelf dowel sketch").For(Sk.Use.Cut);
bool into = s.Xf.Axis(2)[0] > 0;
double[] c = s.FromModel(18, 419, 300);
SkCircle h = s.Circle(c[0], c[1], 8);
s.Dist(h.Center, s.Ref(Cab.Edge("Shelf", "left", "front")), "from_front", 240);
s.Dist(h.Center, s.Ref(Cab.Edge("Shelf", "left", "bottom")), "from_underside", 9);
s.Dia(h, "dowel_d", 8);
s.Close();
Ft.Cut("Shelf dowel bore", "Shelf dowel sketch", Ft.Blind(30), into);
Expect.Holes(5, 84); Expect.Holes(35, 2); Expect.Holes(8, 1); Expect.Bodies(7); Expect.FullyDefined();
"""

BOXES = r"""
foreach (string p in new string[] { "Side left", "Side right", "Bottom", "Top", "Back", "Shelf", "Door" }) print(p + ": " + Bodies.BoxText(Cab.Body(p)));
Expect.Holes(5, __HOLES__); Expect.Holes(35, 2); Expect.Bodies(7); Expect.FullyDefined();
"""

ASSEMBLE = r"""
Cab.Assemble(@"__ASMDIR__", "t22_cabinet", new string[] { "Door" }, true);
"""

MATE = r"""
Asm.Coincident("Door height", Asm.Comp("{door}").Plane("Top Plane"), "Top Plane");
Asm.Close(allowFree: "the door swings on its hinges");
foreach (string l in AsmRead.Lines(doc)) print(l);
"""

FOLLOW = r"""
Cab.Follows(@"__MASTER__");
"""


def code(s, holes=0):
    return s.replace("__ASMDIR__", ASMDIR).replace("__MASTER__", MASTER).replace("__HOLES__", str(holes))


CAT = [sys.executable, "-c", "import sys; print(open(sys.argv[1], encoding='utf-8').read())"]
COUNT_IN = [sys.executable, "-c", "import sys; t = open(sys.argv[1], errors='replace').read(); print(sys.argv[2] + ': ' + str(t.count(sys.argv[2])))"]
COUNT = "count = int((\"cab_h\" - \"sys_first\" - \"sys_last\") / \"sys_pitch\") + 1"

STEPS = [
    ("sw_session", {"action": "load_host"}),

    # W1: the parameters and the seven panels
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_exec", {"code": BUILD, "render": False, "timeout_s": 300}),
    ("expect_error", False),
    ("expect", "Cabinet parameters set (17): cab_w 600, cab_h 720, cab_d 560, ply_t 18, back_t 6, toe_h 100, reveal 2;"),
    ("expect", "(a full-height row has 21 holes)"),
    ("expect", "Panel 'Side left': 18 x 720 x 560 mm (X x Y x Z) from (0, 0, 0), 18 thick along X on '"),
    ("expect", "; body 1 of the part; birch plywood, grain L, length along Y, banded front; linked to ply_t, cab_h, cab_d."),
    ("expect", "Panel 'Side right': 18 x 720 x 560 mm (X x Y x Z) from (582, 0, 0), 18 thick along X on 'Side right panel plane'"),
    ("expect", "Panel 'Top': 564 x 18 x 554 mm (X x Y x Z) from (18, 702, 6), 18 thick along Y on 'Top panel plane'; body 4 of the part"),
    ("expect", "Panel 'Back': 564 x 620 x 6 mm (X x Y x Z) from (18, 100, 0), 6 thick along Z on '"),
    ("expect", "hardboard, no grain, length along Y, no banding"),
    ("expect", "Panel 'Door': 596 x 616 x 18 mm (X x Y x Z) from (2, 102, 562), 18 thick along Z on 'Door panel plane'; body 7 of the part; "
               "birch plywood, grain L, length along Y, banded left, right, top, bottom"),
    ("expect", "EXPECT ok: 7 visible solid bodies"),
    ("expect", "EXPECT ok: 7 sketches fully defined"),
    ("sw_session", {"action": "save_as", "path": MASTER, "overwrite": True}),
    ("expect_error", False),

    # refused before anything is made
    ("sw_exec", {"code": REFUSALS, "render": False}),
    ("expect_error", False),
    ("expect", "bad thin: Cab.Panel 'Kick': thin is the axis of the sheet thickness, \"X\", \"Y\" or \"Z\", not 'Q'"),
    ("expect", "zero start: Cab.Panel 'Kick': the start along Z, \"cab_d\" - \"cab_d\", is 0 mm now, and SOLIDWORKS makes no 0 mm dimension. Pass the number 0"),
    ("expect", "bad band: Cab.Panel 'Kick': 'front' is a face of a panel Z thick, not an edge; its edges are left, right, bottom, top"),
    ("expect", "taken: "),
    ("expect", "no panel: there is no panel 'Kick'; the part's bodies are "),
    ("expect", "wrong length: Ft.LineBore 'Short row': length cab_h is 720 mm, and the front edge is 616 mm long."),
    ("expect", "panels: Back, Bottom, Door, Shelf, Side left, Side right, Top"),
    ("expect", "EXPECT ok: 7 visible solid bodies"),

    # W2: line bores and hinge cups
    ("sw_exec", {"code": BORES, "render": False, "timeout_s": 300}),
    ("expect_error", False),
    ("expect", "Line bore 'Left front bores': 21 holes dia 5 x 13 mm deep on a 32 mm pitch along model +Y, 37 mm from the front edge, "
               "the first 37 mm from the bottom edge, the last 43 mm from the far end; " + COUNT),
    ("expect", "Line bore 'Right rear bores': 21 holes dia 5 x 13 mm deep"),
    ("expect", "Hinge cups 'Door hinge cups': 2 cups dia 35 x 13 mm deep, centre 22.5 mm from the hinge edge (boring distance 5 + half the cup), "
               "100 mm from each end of the 616 mm edge; the door keeps 5 mm under the cup"),
    ("expect", "EXPECT ok: 84 holes of 5 mm"),
    ("expect", "EXPECT ok: 2 holes of 35 mm"),
    ("expect", "EXPECT ok: 1 hole of 8 mm"),
    ("expect", "EXPECT ok: 13 sketches fully defined"),
    ("sw_session", {"action": "save"}),
    ("expect_error", False),

    # W3: the cut list, as a CSV and as an inspect section
    ("sw_export", {"path": CSV, "table": "cutlist", "overwrite": True}),
    ("expect_error", False),
    ("expect", "Cut list: 5 rows for 7 panels of t22_cab.SLDPRT"),
    ("expect", "Cut list of t22_cab.SLDPRT: 7 panels in 5 rows"),
    ("expect_re", r"2 x Side (left, Side right|right, Side left): 720 x 560 x 18 mm, birch plywood, grain L \(L along Y\), banded front \(L 720\); "
                  r"42 holes: 42 x dia 5 x 13 deep \(face\)"),
    ("expect_re", r"2 x (Bottom, Top|Top, Bottom): 564 x 554 x 18 mm, birch plywood, grain L \(L along X\), banded front \(L 564\); no holes"),
    ("expect", "1 x Back: 620 x 564 x 6 mm, hardboard, no grain (L along Y), no banding; no holes"),
    ("expect", "1 x Shelf: 564 x 534 x 18 mm, birch plywood, grain L (L along X), banded front (L 564); 1 hole: 1 x dia 8 x 30 deep (edge)"),
    ("expect", "1 x Door: 616 x 596 x 18 mm, birch plywood, grain L (L along Y), banded left (L 616), right (L 616), top (W 596), bottom (W 596); "
               "2 holes: 2 x dia 35 x 13 deep (face)"),
    ("expect_re", r"Sheet area \(L x W, no kerf or waste\): .*birch plywood 18 mm 2\.1 m2.*; edge banding 5\.556 m\."),
    ("run", {"argv": CAT + [CSV], "timeout_s": 30}),
    ("expect", "qty,panels,length_mm,width_mm,thickness_mm,material,grain,length_axis,banding,banding_mm,holes,volume_mm3"),
    ("expect_re", r"(?m)^2,Side (left; Side right|right; Side left),720,560,18,birch plywood,L,Y,front \(L 720\),720,42,"),
    ("expect_re", r"(?m)^1,Back,620,564,6,hardboard,none,Y,,0,0,"),
    ("expect_re", r"(?m)^1,Door,616,596,18,birch plywood,L,Y,\"left \(L 616\), right \(L 616\), top \(W 596\), bottom \(W 596\)\",2424,2,"),
    ("sw_inspect", {"sections": ["cutlist"]}),
    ("expect", "Cut list of t22_cab.SLDPRT: 7 panels in 5 rows"),
    ("expect", "1 x Shelf: 564 x 534 x 18 mm"),

    # W4: panel DXFs by body
    ("sw_export", {"path": DXF, "dxf_mode": "face", "bodies": ["Side left", "Shelf"], "overwrite": True}),
    ("expect_error", False),
    ("expect", "2 of 2 files written, every check passed."),
    ("expect", "Exported " + DXF_SIDE),
    ("expect", "Mode: outline of body 'Side left', its planar face of "),
    ("expect_re", r"with normal \(1, -?0, -?0\); the body is 720 x 560 x 18 mm\."),
    ("expect", "MATCH 1:1 with the model (body 'Side left' 720 x 560 mm)"),
    ("expect_re", r"Layers: CUT \d+ entit(y|ies) \(the outline\); DRILL_5_D13 42 circles\."),
    ("expect", "Hole check: 42 of 42 openings of the face are circles at their places, 1:1."),
    ("expect", "Every hole of the body opens on this face: no .holes.csv."),
    ("expect", "Exported " + DXF_SHELF),
    ("expect", "MATCH 1:1 with the model (body 'Shelf' 564 x 534 mm)"),
    ("expect", "Hole check: the face has no hole openings and the DXF no circles."),
    ("expect", "Holes the face cannot show: 1 (edge bores, holes from the other face) listed in t22_panel-Shelf.holes.csv"),
    ("run", {"argv": CAT + [HOLES_SHELF], "timeout_s": 30}),
    ("expect", "panel,entry,x_mm,y_mm,z_mm,axis_x,axis_y,axis_z,dia_mm,depth_mm,through,along_l_mm,along_w_mm,below_face_mm"),
    ("expect", "Shelf,edge -L (model -X),18,419,300,1,0,0,8,30,no,0,294,9"),
    ("run", {"argv": COUNT_IN + [DXF_SIDE, "DRILL_5_D13"], "timeout_s": 30}),
    ("expect_re", r"DRILL_5_D13: 4[2-9]"),   # 42 circles, and the layer's own record when the file has a layer table
    ("sw_export", {"path": DXF_DOOR, "dxf_mode": "face", "bodies": ["Door"], "overwrite": True}),
    ("expect_error", False),
    ("expect", "Exported " + DXF_DOOR),
    ("expect", "MATCH 1:1 with the model (body 'Door' 616 x 596 mm)"),
    ("expect_re", r"Layers: CUT \d+ entit(y|ies) \(the outline\); DRILL_35_D13 2 circles\."),
    ("expect", "Hole check: 2 of 2 openings of the face are circles at their places, 1:1."),
    ("sw_export", {"path": DXF_DOOR, "dxf_mode": "face", "bodies": ["Kick"], "overwrite": True}),
    ("expect_error", True),
    ("expect", "The part has no body 'Kick'. Its bodies, each named by the feature that made it: "),
    ("sw_export", {"path": DXF_DOOR, "dxf_mode": "view", "bodies": ["Door"], "overwrite": True}),
    ("expect_error", True),
    ("expect", "bodies and per_body go with dxf_mode face"),

    # F4: the named bodies in a STEP (SaveAs3 with the bodies selected: not confirmed by a probe), one body per STL
    ("sw_export", {"path": STEP, "bodies": ["Door", "Shelf"], "overwrite": True}),
    ("expect_re", r"STEP check: 2 solid\(s\)|SOLID COUNT DIFFERS from the named bodies"),
    ("note", "F4: 'STEP check: 2 solid(s)' with MATCH means SaveAs3 wrote the selected bodies only; SOLID COUNT DIFFERS means it wrote "
             "the whole part and ExBodiesSolid (src/Export.cs) needs another way."),
    ("sw_export", {"path": STL, "bodies": ["Door"], "per_body": True, "overwrite": True}),
    ("expect", STL_DOOR),
    ("expect", "STL check: "),

    # cab_h 800: every panel moves and each row has 23 holes
    ("sw_parameters", {"action": "set", "name": "cab_h", "value": 800}),
    ("expect_error", False),
    ("sw_exec", {"code": code(BOXES, 92), "render": False}),
    ("expect_error", False),
    ("expect", "Side left: [0, 0, 0, 18, 800, 560]"),
    ("expect", "Side right: [582, 0, 0, 600, 800, 560]"),
    ("expect", "Bottom: [18, 100, 6, 582, 118, 560]"),
    ("expect", "Top: [18, 782, 6, 582, 800, 560]"),
    ("expect", "Back: [18, 100, 0, 582, 800, 6]"),
    ("expect", "Shelf: [18, 450, 6, 582, 468, 540]"),
    ("expect", "Door: [2, 102, 562, 598, 798, 580]"),
    ("expect", "EXPECT ok: 92 holes of 5 mm"),
    ("expect", "EXPECT ok: 13 sketches fully defined"),
    ("sw_session", {"action": "save"}),

    # W5: the parts and the assembly, the door mated once
    ("sw_exec", {"code": code(ASSEMBLE), "render": False, "timeout_s": 300}),
    ("expect_error", False),
    ("expect", "Assembly t22_cabinet.SLDASM in " + ASMDIR + ": 7 parts saved from the bodies of t22_cab.SLDPRT by feature 'Save panels'"),
    ("expect", "each with the waiver 'top-down: t22_cab.SLDPRT' (R5). 6 components are fixed where their bodies are; floating for a mate: "),
    ("expect_not", "NOT SAVED"),
    ("capture", ("door", r"floating for a mate: (.+?) \(for example")),
    ("sw_status", {}),
    ("expect", "t22_cabinet.SLDASM"),
    ("sw_exec", {"code": MATE, "render": False}),
    ("expect_error", False),
    ("expect", "Mate 'Door height': coincident, "),
    ("expect", "(free accepted: the door swings on its hinges), no mate is in error."),
    ("sw_check", {"action": "health"}),
    ("expect", "Waived: free accepted: the door swings on its hinges"),
    ("sw_session", {"action": "save"}),
    ("sw_session", {"action": "activate", "name": "t22_cab.SLDPRT"}),
    ("expect_error", False),
    ("sw_session", {"action": "save"}),
    ("sw_exec", {"code": "try { Cab.Assemble(@\"" + ASMDIR + "\", \"t22_again\"); } catch (__ScriptFail e) { print(\"again: \" + e.Message); }", "render": False}),
    ("expect", "again: Cab.Assemble: the master already saves its bodies with feature 'Save panels'."),

    # the master changes, every component follows
    ("sw_parameters", {"action": "set", "name": "cab_h", "value": 720}),
    ("expect_error", False),
    ("sw_exec", {"code": code(BOXES, 84), "render": False}),
    ("expect", "Top: [18, 702, 6, 582, 720, 560]"),
    ("expect", "EXPECT ok: 84 holes of 5 mm"),
    ("sw_session", {"action": "save"}),
    ("sw_session", {"action": "activate", "name": "t22_cabinet.SLDASM"}),
    ("expect_error", False),
    ("sw_exec", {"code": code(FOLLOW), "render": False, "timeout_s": 300}),
    ("expect_error", False),
    ("expect", "Assembly t22_cabinet.SLDASM follows t22_cab.SLDPRT: after a rebuild, 7 of 7 components match their panel bodies in volume and box"),
    ("sw_inspect", {"sections": ["components"]}),
    ("expect", "Door.SLDPRT, floating"),

    ("sw_session", {"action": "close", "name": ASM, "discard": True}),
    ("sw_session", {"action": "close", "name": MASTER, "discard": True}),
]
