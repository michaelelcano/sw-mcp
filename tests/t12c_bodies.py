# Phase 2 of docs/DESIGN.md: C7 Bodies (lib/Bodies.cs), G1 temporary use of a STEP and E5 sw_check compare (src/CheckCompare.cs), on a
# scratch block 40 (X) x 20 (Y) x 30 (Z) centred on the origin in X and Z (volume 24000 mm3). Reads; temporary bodies (TBox, Op, Pieces,
# RotZ, Xf, with the 4x4 convention checked by a rotation about X) that leave the part unchanged; library refusals; the block exported
# to STEP and compared with itself (identity), moved +5 X (3000 mm3 each way), turned 180 deg about Y (a match) and 90 deg about Y
# (6000 mm3 each way in two pieces); bad compare arguments refused before anything is done; a STEP filter that matches nothing refused
# with the imported document closed and the part active again; the STEP copy added as a body, joined (Combine add) and notched (Combine
# subtract); the changed part compared again (one-sided difference, then a tolerance that makes it a match); the same comparison as a
# library call from sw_exec.
# Needs the in-process host (sw_session load_host): every Bodies call that imports, makes bodies or selects runs only inside SOLIDWORKS.
# Scratch part and STEP in <work_dir>\tests, created by this test; the part is closed at the end without saving.
import os

from host import work  # work_dir from tests/host.py; the folder is made on Windows only
OUT = work("tests")
BLOCK = os.path.join(OUT, "t12c_block.SLDPRT")
STEP = os.path.join(OUT, "t12c_block.step")

# sw_check picks the check with this argument (src/Check.cs). timeout_s is accepted by every tool.
CHECK_ARG = "action"


def compare(**kw):
    d = {CHECK_ARG: "compare", "path": STEP, "timeout_s": 300}
    d.update(kw)
    return ("sw_check", d)


BUILD = r"""
SkSketch s = Sk.Begin("Top Plane", "Block profile").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 40, 30);
s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "block_w", 40);
s.Length(r.Left, "block_d", 30);
s.Close();
Ft.Extrude("Block", "Block profile", Ft.Blind(20));
"""

READS = r"""
Bodies.Report("block");
IBody2 only = Bodies.Only("reads");
print("volume " + Ctx.N(Bodies.Volume(only)) + ", box " + Bodies.BoxText(only));
double[] bx = Bodies.Box(only);
print("box numbers " + bx.Length + ", height " + Ctx.N(bx[4] - bx[1]));
print("total " + Ctx.N(Bodies.Total()) + ", document-level " + Ctx.N(Bodies.PartVolMax()));
print("largest is the only body: " + (Bodies.Largest().Name == only.Name));
print("all " + Bodies.All().Count);
"""

TEMP = r"""
IBody2 p = Bodies.TBox(0, 10, 0, 20, 0, 30);
print("tbox " + Ctx.N(Bodies.Volume(p)) + " " + Bodies.BoxText(p));
IBody2 a = Bodies.TBox(0, 10, 0, 10, 0, 10), c = Bodies.TBox(15, 5, 10, 0, 10, 0);
print("second box given high to low " + Bodies.BoxText(c));
IBody2 u = Bodies.Op(a, c, Bodies.OpAdd, "union"), d = Bodies.Op(a, c, Bodies.OpCut, "cut"), k = Bodies.Op(a, c, Bodies.OpIntersect, "common");
print("union " + Ctx.N(Bodies.Volume(u)) + " " + Bodies.BoxText(u));
print("cut " + Ctx.N(Bodies.Volume(d)) + " " + Bodies.BoxText(d));
print("common " + Ctx.N(Bodies.Volume(k)) + " " + Bodies.BoxText(k));
print("inputs kept " + Ctx.N(Bodies.Volume(a)) + " " + Ctx.N(Bodies.Volume(c)));
IBody2 bar = Bodies.TBox(0, 30, 0, 10, 0, 10), slab = Bodies.TBox(10, 20, -1, 11, -1, 11);
int err;
List<IBody2> two = Bodies.Pieces(bar, slab, Bodies.OpCut, out err);
print("split " + two.Count + " pieces, " + Ctx.N(two.Sum(x => Bodies.Volume(x))) + " mm3");
string why = "";
try { Bodies.Op(bar, slab, Bodies.OpCut, "split cut"); } catch (Exception e) { why = e.Message; }
print("op: " + why);
IBody2 r1 = Bodies.Apply(Bodies.TBox(0, 10, 0, 2, 0, 1), Bodies.RotZ(0, 0, 90, 0, 0, 0));
print("rotz 90 " + Bodies.BoxText(r1));
IBody2 r2 = Bodies.Apply(Bodies.TBox(0, 10, 0, 2, 0, 1), Bodies.RotZ(5, 1, 180, 100, 0, 0));
print("rotz 180 about (5, 1) then +100 X " + Bodies.BoxText(r2));
IBody2 t1 = Bodies.Apply(Bodies.TBox(0, 10, 0, 2, 0, 1), Bodies.Xf(new double[] { 1, 0, 0, 5, 0, 1, 0, -3, 0, 0, 1, 2, 0, 0, 0, 1 }));
print("xf move " + Bodies.BoxText(t1));
IBody2 t2 = Bodies.Apply(Bodies.TBox(0, 10, 0, 2, 0, 1), Bodies.Xf(new double[] { 1, 0, 0, 0, 0, 0, -1, 0, 0, 1, 0, 0, 0, 0, 0, 1 }));
print("xf +90 about X " + Bodies.BoxText(t2));
print("text " + Bodies.MatrixText(new double[] { 1, 0, 0, 5, 0, 1, 0, -3, 0, 0, 1, 2, 0, 0, 0, 1 }) + " / " + Bodies.MatrixText(null));
string t3 = "", t4 = "";
try { Bodies.Xf(new double[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 5, 0, 0, 1 }); } catch (Exception e) { t3 = e.Message; }
try { Bodies.Xf(new double[] { 2, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 }); } catch (Exception e) { t4 = e.Message; }
print("transposed: " + t3);
print("scaled: " + t4);
"""

REFUSE_OTHER = 'Bodies.Other(Bodies.Only("refuse"));'
REFUSE_NAME = 'Bodies.AddBody("Combine1", Bodies.TBox(0, 1, 0, 1, 0, 1));'

STEP_NO_MATCH = r"""
int n0 = ((object[])app.GetDocuments()).Length;
string why = "";
try { Bodies.StepBodies(@"STEP_PATH", "no such body"); } catch (Exception e) { why = e.Message; }
print("refused: " + why);
print("active " + ((IModelDoc2)app.ActiveDoc).GetTitle() + ", same number of documents: " + (((object[])app.GetDocuments()).Length == n0));
""".replace("STEP_PATH", STEP)

BUILD_FROM_STEP = r"""
List<IBody2> refs = Bodies.StepBodies(@"STEP_PATH", null);
print("kept " + refs.Count + ", " + Ctx.N(Bodies.Volume(refs[0])) + " mm3, box " + Bodies.BoxText(refs[0]));
Bodies.Apply(refs[0], Bodies.Xf(new double[] { 1, 0, 0, 0, 0, 1, 0, 20, 0, 0, 1, 0, 0, 0, 0, 1 }));
Bodies.AddBody("Ref copy", refs[0]);
Bodies.Report("after add");
IBody2 low = Bodies.All().First(x => Bodies.Box(x)[1] < 1);
Bodies.Combine("Stacked", Bodies.OpAdd, low, Bodies.Other(low));
Bodies.Report("after combine");
Bodies.AddBody("Cutter", Bodies.TBox(-5, 5, 30, 40, -15, 15));
IBody2 cutter = Bodies.All().First(x => Bodies.Box(x)[0] > -10);
Bodies.Combine("Notch", Bodies.OpCut, Bodies.Other(cutter), cutter);
Bodies.Report("after notch");
""".replace("STEP_PATH", STEP)

LIBRARY_COMPARE = r"""
BodyCompare c = Bodies.Compare(@"STEP_PATH", new double[] { 1, 0, 0, 0, 0, 1, 0, 20, 0, 0, 1, 0, 0, 0, 0, 1 });
print("library: " + c.Verdict + ", part minus STEP " + Ctx.N(c.PartMinusRef) + " in " + c.PartMinusRefPieces + ", STEP minus part " + Ctx.N(c.RefMinusPart) + ", common " + Ctx.N(c.Common));
""".replace("STEP_PATH", STEP)

BOX = "box [-20, 0, -15, 20, 20, 15]"
UNCHANGED = "The part was not changed: Measured change: none"

STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": BLOCK, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": BUILD}),
    ("expect_error", False),
    ("expect", "volume 0 -> 24000 mm3"),

    # 1. reads
    ("sw_exec", {"code": READS}),
    ("expect_error", False),
    ("expect", "block: 1 solid body, total 24000 mm3"),
    ("expect", ": 24000 mm3, 6 faces, " + BOX),
    ("expect", "volume 24000, " + BOX),
    ("expect", "box numbers 6, height 20"),
    ("expect", "total 24000, document-level 24000"),
    ("expect", "largest is the only body: True"),
    ("expect", "all 1"),
    ("expect", "Measured change: none"),

    # 2. temporary bodies: booleans on copies, a split, RotZ and Xf (column vectors, translation in mm); the part is not touched
    ("sw_exec", {"code": TEMP}),
    ("expect_error", False),
    ("expect", "tbox 6000 [0, 0, 0, 10, 20, 30]"),
    ("expect", "second box given high to low [5, 0, 0, 15, 10, 10]"),
    ("expect", "union 1500 [0, 0, 0, 15, 10, 10]"),
    ("expect", "cut 500 [0, 0, 0, 5, 10, 10]"),
    ("expect", "common 500 [5, 0, 0, 10, 10, 10]"),
    ("expect", "inputs kept 1000 1000"),
    ("expect", "split 2 pieces, 2000 mm3"),
    ("expect", "op: split cut: Operations2(subtract) gave 2 bodies; use Bodies.Pieces to take several"),
    ("expect", "rotz 90 [-2, 0, 0, 0, 10, 1]"),
    ("expect", "rotz 180 about (5, 1) then +100 X [100, 0, 0, 110, 2, 1]"),
    ("expect", "xf move [5, -3, 2, 15, -1, 3]"),
    ("expect", "xf +90 about X [0, -1, 0, 10, 0, 2]"),
    ("expect", "text [1, 0, 0, 5; 0, 1, 0, -3; 0, 0, 1, 2; 0, 0, 0, 1] / identity"),
    ("expect", "transposed: the transform's last row must be 0, 0, 0, 1, not 5, 0, 0, 1: the translation is in the last row"),
    ("expect", "scaled: the transform's rotation"),
    ("expect", "no scaling or mirroring"),
    ("expect", "Measured change: none"),

    # 3. library refusals
    ("sw_exec", {"code": REFUSE_OTHER}),
    ("expect_error", True),
    ("expect", "there is no solid body other than"),
    ("sw_exec", {"code": REFUSE_NAME}),
    ("expect_error", True),
    ("expect", "'Combine1' is a SOLIDWORKS default name"),

    # 4. export the block, compare it with its own STEP
    ("sw_export", {"path": STEP, "overwrite": True}),
    ("expect_error", False),
    compare(),
    ("expect_error", False),
    ("expect", "transform (4x4, row by row, mm, applied to the STEP bodies): identity; tolerance 0.01 mm3 each way."),
    ("expect", "STEP t12c_block.step: part, 1 solid body ("),
    ("expect", "kept 1; the imported document was closed again."),
    ("expect", "transform applied to the STEP bodies (4x4, row by row, mm): identity"),
    ("expect", "part: 24000 mm3, 6 faces, " + BOX),
    ("expect", "STEP: 24000 mm3, 6 faces, " + BOX),
    ("expect", "part minus STEP: 0 pieces, 0 mm3"),
    ("expect", "STEP minus part: 0 pieces, 0 mm3"),
    ("expect", "common: 24000 mm3 (100% of the part)"),
    ("expect", "COMPARE: MATCH (part minus STEP 0 mm3, STEP minus part 0 mm3; tolerance 0.01 mm3 each way)"),
    ("expect", UNCHANGED),
    ("expect_not", "WARNING"),

    # 5. the STEP moved +5 X: a 5 mm slab each way
    compare(transform=[1, 0, 0, 5, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]),
    ("expect_error", False),
    ("expect", "transform applied to the STEP bodies (4x4, row by row, mm): [1, 0, 0, 5; 0, 1, 0, 0; 0, 0, 1, 0; 0, 0, 0, 1]"),
    ("expect", "STEP: 24000 mm3, 6 faces, box [-15, 0, -15, 25, 20, 15] after the transform"),
    ("expect", "part minus STEP: 1 piece, 3000 mm3: [-20, 0, -15, -15, 20, 15] 3000 mm3"),
    ("expect", "STEP minus part: 1 piece, 3000 mm3: [20, 0, -15, 25, 20, 15] 3000 mm3"),
    ("expect", "common: 21000 mm3 (87.5% of the part)"),
    ("expect", "COMPARE: DIFFERENT (part minus STEP 3000 mm3, STEP minus part 3000 mm3; tolerance 0.01 mm3 each way)"),
    ("expect", UNCHANGED),

    # 6. 180 deg about Y maps the centred block onto itself; 90 deg about Y does not (two 5 mm slabs each way)
    compare(transform=[-1, 0, 0, 0, 0, 1, 0, 0, 0, 0, -1, 0, 0, 0, 0, 1]),
    ("expect_error", False),
    ("expect", "[-1, 0, 0, 0; 0, 1, 0, 0; 0, 0, -1, 0; 0, 0, 0, 1]"),
    ("expect", "COMPARE: MATCH"),
    compare(transform=[[0, 0, 1, 0], [0, 1, 0, 0], [-1, 0, 0, 0], [0, 0, 0, 1]]),  # 4 rows of 4 are accepted too
    ("expect_error", False),
    ("expect", "STEP: 24000 mm3, 6 faces, box [-15, 0, -20, 15, 20, 20] after the transform"),
    ("expect", "part minus STEP: 2 pieces, 6000 mm3"),
    ("expect", "STEP minus part: 2 pieces, 6000 mm3"),
    ("expect", "common: 18000 mm3 (75% of the part)"),
    ("expect", "COMPARE: DIFFERENT"),

    # 7. bad arguments: refused before SOLIDWORKS is touched
    compare(transform=[1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0]),
    ("expect_error", True),
    ("expect", "a transform is 16 numbers"),
    ("expect", "Nothing was done."),
    compare(transform=[1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 5, 0, 0, 1]),
    ("expect_error", True),
    ("expect", "the translation is in the last row"),
    compare(transform=[2, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]),
    ("expect_error", True),
    ("expect", "no scaling or mirroring"),
    compare(transform=[-1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]),
    ("expect_error", True),
    ("expect", "a mirror"),
    compare(transform=[1, 0, 0, "x", 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]),
    ("expect_error", True),
    ("expect", "transform number 4 ('x') is not a number"),
    compare(tolerance=-1),
    ("expect_error", True),
    ("expect", "tolerance must be a volume in mm3, 0 or more"),
    compare(path=BLOCK),
    ("expect_error", True),
    ("expect", "sw_check compare reads STEP files only"),
    compare(path=os.path.join(OUT, "t12c_missing.step")),
    ("expect_error", True),
    ("expect", "STEP file not found"),
    ("sw_check", {CHECK_ARG: "compare"}),
    ("expect_error", True),
    ("expect", "sw_check compare needs path"),

    # 8. G1: a filter that matches nothing is refused; the imported document is closed and the part is active again
    # (body is an optional compare argument beyond path, transform and tolerance; see the E5 report)
    compare(body="no such body"),
    ("expect_error", True),
    ("expect", "COMPARE FAILED (no verdict)"),
    ("expect", "no body in t12c_block.step matches 'no such body'; its bodies: "),
    ("expect", UNCHANGED),
    ("expect_not", "documents left open"),
    ("sw_exec", {"code": STEP_NO_MATCH}),
    ("expect_error", False),
    ("expect", "refused: no body in t12c_block.step matches 'no such body'; its bodies: "),
    ("expect", "active t12c_block"),
    ("expect", "same number of documents: True"),
    ("expect", "Measured change: none"),

    # 9. the STEP copy into the part: added 20 mm up, joined, notched at the top
    ("sw_exec", {"code": BUILD_FROM_STEP}),
    ("expect_error", False),
    ("expect", "kept 1, 24000 mm3, " + BOX),
    ("expect", "Feature 'Ref copy' ["),
    ("expect", "]: a body of 24000 mm3, box [-20, 20, -15, 20, 40, 15]; solid bodies 1 -> 2, volume 24000 -> 48000 mm3."),
    ("expect", "after add: 2 solid bodies, total 48000 mm3"),
    ("expect", "Feature 'Stacked' ["),
    ("expect", "; solid bodies 2 -> 1, volume 48000 -> 48000 mm3."),
    ("expect", "after combine: 1 solid body, total 48000 mm3"),
    ("expect", "box [-20, 0, -15, 20, 40, 15]"),
    ("expect", "]: a body of 3000 mm3, box [-5, 30, -15, 5, 40, 15]; solid bodies 1 -> 2, volume 48000 -> 51000 mm3."),
    ("expect", "Feature 'Notch' ["),
    ("expect", "; solid bodies 2 -> 1, volume 51000 -> 45000 mm3."),
    ("expect", "after notch: 1 solid body, total 45000 mm3"),
    ("expect", "volume 24000 -> 45000 mm3"),

    # 10. the changed part against the STEP: the top half is extra, nothing is missing; a tolerance above it makes a match
    compare(),
    ("expect_error", False),
    ("expect", "part: 45000 mm3, "),
    ("expect", "part minus STEP: 1 piece, 21000 mm3: [-20, 20, -15, 20, 40, 15] 21000 mm3"),
    ("expect", "STEP minus part: 0 pieces, 0 mm3"),
    ("expect", "common: 24000 mm3 (53.3333% of the part)"),
    ("expect", "COMPARE: DIFFERENT (part minus STEP 21000 mm3, STEP minus part 0 mm3; tolerance 0.01 mm3 each way)"),
    ("expect", UNCHANGED),
    compare(tolerance=25000),
    ("expect_error", False),
    ("expect", "COMPARE: MATCH (part minus STEP 21000 mm3, STEP minus part 0 mm3; tolerance 25000 mm3 each way)"),

    # 11. the same comparison as a library call, the STEP moved 20 mm up: the notch is what the part lacks
    ("sw_exec", {"code": LIBRARY_COMPARE}),
    ("expect_error", False),
    ("expect", "transform applied to the STEP bodies (4x4, row by row, mm): [1, 0, 0, 0; 0, 1, 0, 20; 0, 0, 1, 0; 0, 0, 0, 1]"),
    ("expect", "STEP minus part: 1 piece, 3000 mm3: [-5, 30, -15, 5, 40, 15] 3000 mm3"),
    ("expect", "library: DIFFERENT, part minus STEP 24000 in 1, STEP minus part 3000, common 21000"),
    ("expect", "Measured change: none"),

    ("sw_session", {"action": "close", "name": BLOCK, "discard": True}),
    ("expect_error", False),
    ("sw_status", {}),
    ("expect_not", "t12c_"),
    ("expect_not", "__swmcp_ref"),
]
