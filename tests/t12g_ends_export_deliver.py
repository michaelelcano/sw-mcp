# Phase 2 of docs/DESIGN.md: C1's other end conditions, F3 the print coordinate system, G3 deliver.
# Part 1, end conditions on one block with exact volumes: a blind cut from a sketch on a reference plane at the part's top (the
# plane's own dimension used to be taken for the cut's depth), a second direction (end2), up to next (refused the wrong way, then
# reverse), up to a plane, up to a vertex, a start offset, a draft, offset from a face, and the end2 refusals; read back with sw_inspect.
# Part 2, the bracket from t12 started with Part.Start: STL, STEP (re-imported) and 3MF written in 'Print' by default, model
# coordinates on request, the refusals; then delivered to projects\_sw-mcp-tests on the engineering share (host.SHARE), reopened from
# there and saved. With no share configured (share_root), deliver is checked to refuse instead, and the delivery cases print SKIP.
# Scratch parts in <work_dir>\tests, created by this test and closed at the end. Needs the new sw_export
# coordinate_system and sw_session deliver schema in src/Tools.cs (unknown arguments are refused).
import math
import os
import re

from host import work  # work_dir from tests/host.py; the folder is made on Windows only
OUT = work("tests")
ENDS = os.path.join(OUT, "t12g_ends.SLDPRT")
BRACKET = os.path.join(OUT, "t12g_bracket.SLDPRT")
STL = os.path.join(OUT, "t12g_bracket.stl")
STL_MODEL = os.path.join(OUT, "t12g_bracket_model.stl")
STEP = os.path.join(OUT, "t12g_bracket.step")
MF3 = os.path.join(OUT, "t12g_bracket.3mf")
import host  # noqa: E402  (the share root and its Mac path, tests/host.py)
DELIVERED = host.SHARE + r"projects\_sw-mcp-tests\t12g_bracket.SLDPRT"   # used only when host.HAS_SHARE
DELIVERED_MAC_NOTE = host.mac_note("projects/_sw-mcp-tests/t12g_bracket.SLDPRT")


def n(v):
    """Ctx.N: at most 4 decimals, no trailing zeros."""
    s = "%.4f" % round(v, 4)
    s = s.rstrip("0").rstrip(".")
    return "0" if s in ("-0", "") else s


# The volume after each feature (mm3), exact for these shapes.
V_BASE = 60 * 40 * 10                                   # 60 x 40 base, 10 thick: y 0..10, x -30..30, z -20..20
V_TOP = V_BASE - 6 * 6 * 2                              # 6 x 6 pocket 2 deep from the plane at the top: x 8..14, z -16..-10
V_POST = V_TOP + math.pi * 5 ** 2 * 20                # post d10 at x -20 from y -5 to 25: 30 long, 10 of it inside the base
V_UPNEXT = V_POST - math.pi * 4 ** 2 * 10               # d8 hole at x 20 from the bottom up to the top face
V_POCKET = V_UPNEXT - 12 * 8 * 6                        # 12 x 8 pocket from the bottom up to the plane at y 6: x -6..6, z 8..16
V_VERTEX = V_POCKET - math.pi * 3 ** 2 * 4              # d6 from the top face at (22, 10, 12) down to the vertex (6, 6, 16): y 10..6
V_LIFT = V_VERTEX + 10 * 10 * 5                         # 10 x 10 block from y 10 (10 off the Top Plane) to y 15
B_TOP = 8 - 2 * 5 * math.tan(math.radians(5))           # the draft boss's top side: 8 mm square, 5 high, 5 deg inward
V_DRAFT = V_LIFT + 5.0 / 3 * (8 * 8 + 8 * B_TOP + B_TOP * B_TOP)
V_OFF_SHORT = V_DRAFT - math.pi * 3 ** 2 * 7            # d6 at z -12 from the bottom to 3 mm short of the top face (y 7)
V_OFF_PAST = V_DRAFT - math.pi * 3 ** 2 * 10            # or through it, if the offset is taken on the face's far side

BASE = r"""
Par.Set("base_t", 10, note: "base plate thickness, along Y");
Par.Set("post_up", 25, note: "post height above the Top Plane"); Par.Set("post_down", 5, note: "post below the Top Plane");
Par.Set("floor_h", 6, note: "pocket ceiling height"); Par.Set("lift", 10, note: "lifted block start above the Top Plane");
Par.Set("off_d", 3, note: "offset hole end short of the top face");

SkSketch b = Sk.Begin("Top Plane", "Base profile").For(Sk.Use.Boss);
SkRect r = b.CenterRect(0, 0, 60, 40);
b.Coincident(r.Center, b.Origin);
b.Length(r.Bottom, "base_w", 60); b.Length(r.Left, "base_d", 40);
b.Close();
Ft.Extrude("Base", "Base profile", Ft.Blind("base_t"));

// The coordinator's case (2026-12-11): a cut sketched on a reference plane at the part's top, blind, not reversed.
Ft.OffsetPlane("Top face plane", "Top Plane", "base_t");
SkSketch t = Sk.Begin("Top face plane", "Top cut profile").For(Sk.Use.Cut);
double[] p0 = t.FromModel(8, 10, -10), p1 = t.FromModel(14, 10, -16);
SkRect q = t.CornerRect(p0[0], p0[1], p1[0], p1[1]);
t.Length(q.Bottom, "top_cut_w", 6); t.Length(q.Left, "top_cut_d", 6);
t.DistH(t.Origin, q.BL, "top_cut_x"); t.DistV(t.Origin, q.BL, "top_cut_z");
t.Close();
try { Ft.Cut("Top cut up", "Top cut profile", Ft.Blind(2), reverse: true); } catch (__ScriptFail e) { print("refused: " + e.Message); }
print("after the refusal: " + (Feat("Top cut up") == null ? "no feature 'Top cut up'" : "'Top cut up' IS IN THE TREE"));
Ft.Cut("Top cut", "Top cut profile", Ft.Blind(2));
"""

ENDS_1 = r"""
// end2: up 25 along the Top Plane's normal, down 5 the other way.
SkSketch p = Sk.Begin("Top Plane", "Post profile").For(Sk.Use.Boss);
double[] pc = p.FromModel(-20, 0, 0);
SkCircle c = p.Circle(pc[0], pc[1], 10);
p.Dia(c, "post_d", 10); p.DistH(p.Origin, c.Center, "post_x", 20); p.Horizontal(p.Origin, c.Center);
p.Close();
Ft.Extrude("Post", "Post profile", Ft.Blind("post_up"), end2: Ft.Blind("post_down"));

// Up to next from the bottom face: the default (down) has nothing ahead and is refused; reverse runs up through the base.
SkSketch h = Sk.Begin("Top Plane", "Through hole profile").For(Sk.Use.Cut);
double[] hc = h.FromModel(20, 0, 0);
SkCircle hh = h.Circle(hc[0], hc[1], 8);
h.Dia(hh, "hole_d", 8); h.DistH(h.Origin, hh.Center, "hole_x", 20); h.Horizontal(h.Origin, hh.Center);
h.Close();
try { Ft.Cut("Wrong way", "Through hole profile", Ft.UpToNext()); } catch (__ScriptFail e) { print("refused: " + e.Message); }
Ft.Cut("Up next hole", "Through hole profile", Ft.UpToNext(), reverse: true);

// Up to a plane, from the bottom.
Ft.OffsetPlane("Pocket floor", "Top Plane", "floor_h");
SkSketch k = Sk.Begin("Top Plane", "Pocket profile").For(Sk.Use.Cut);
double[] kc = k.FromModel(0, 0, 12);
SkRect kr = k.CenterRect(kc[0], kc[1], 12, 8);
k.Length(kr.Bottom, "pocket_w", 12); k.Length(kr.Left, "pocket_d", 8);
k.Vertical(k.Origin, kr.Center); k.DistV(k.Origin, kr.Center, "pocket_z", 12);
k.Close();
Ft.Cut("Pocket", "Pocket profile", Ft.UpToFace("Pocket floor"), reverse: true);

// Up to a vertex of the pocket's ceiling, from the top face down.
SkSketch v = Sk.Begin(Pick.FaceAt(22, 10, 12), "Vertex pocket profile").For(Sk.Use.Cut);
double[] vc = v.FromModel(22, 10, 12);
SkCircle vv = v.Circle(vc[0], vc[1], 6);
v.Dia(vv, "vp_d", 6); v.DistH(v.Origin, vv.Center, "vp_h"); v.DistV(v.Origin, vv.Center, "vp_v");
v.Close();
Ft.Cut("Vertex pocket", "Vertex pocket profile", Ft.UpToVertex(Pick.Vertex(6, 6, 16)));
"""

ENDS_2 = r"""
// A start offset: sketched on the Top Plane, starting 10 above it (on the top face), 5 high.
SkSketch s = Sk.Begin("Top Plane", "Lifted profile").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 10, 10);
s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "lifted_w", 10); s.Length(r.Left, "lifted_d", 10);
s.Close();
Ft.Extrude("Lifted block", "Lifted profile", Ft.Blind(5), start: Ft.StartOffset("lift"));
print("lifted block top: " + Pick.Describe(Pick.FaceAt(0, 15, 0)));

// A draft: an 8 mm square on the lifted block's top, 5 high, 5 deg inward.
SkSketch d = Sk.Begin(Pick.FaceAt(0, 15, 0), "Draft profile").For(Sk.Use.Boss);
SkRect dr = d.CenterRect(0, 0, 8, 8);
d.Coincident(dr.Center, d.Origin);
d.Length(dr.Bottom, "draft_w", 8); d.Length(dr.Left, "draft_d", 8);
d.Close();
Ft.Extrude("Draft boss", "Draft profile", Ft.Blind(5), draft: 5);
"""

ENDS_3 = r"""
// Offset from a face: from the bottom up to 3 mm short of the base's top face.
SkSketch o = Sk.Begin("Top Plane", "Offset hole profile").For(Sk.Use.Cut);
double[] oc = o.FromModel(0, 0, -12);
SkCircle c = o.Circle(oc[0], oc[1], 6);
o.Dia(c, "oh_d", 6); o.Vertical(o.Origin, c.Center); o.DistV(o.Origin, c.Center, "oh_z", 12);
o.Close();
Ft.Cut("Offset hole", "Offset hole profile", Ft.OffsetFromFace(Pick.FaceAt(0, 10, -18), "off_d"), reverse: true);

// end2 refusals: nothing is selected or made.
try { Ft.Extrude("Bad mid", "Offset hole profile", Ft.MidPlane(5), end2: Ft.Blind(2)); } catch (__ScriptFail e) { print("refused: " + e.Message); }
try { Ft.Cut("Bad both", "Offset hole profile", Ft.Blind(2), end2: Ft.ThroughAllBoth()); } catch (__ScriptFail e) { print("refused: " + e.Message); }
try { Ft.Extrude("Bad start", "Offset hole profile", Ft.Blind(2), start: Ft.StartOffset(0)); } catch (__ScriptFail e) { print("refused: " + e.Message); }
"""

BRACKET_BUILD = r"""
Par.Set("leg_a", 60, note: "base leg length, along X");
Par.Set("leg_b", 40, note: "upright height, along Y: up on the print bed");
Par.Set("width", 50, note: "bracket width, along Z");
Par.Set("thick", 4, note: "plate thickness");
Part.Start();
SkSketch p = Sk.Begin("Front Plane", "L profile").For(Sk.Use.Boss);
SkPath l = p.Polyline(true, 0, 0, 60, 0, 60, 4, 4, 4, 4, 40, 0, 40);
p.Coincident(l.First, p.Origin);
p.Length(l.Lines[0], "leg_a", 60).Bind("leg_a");
p.Length(l.Lines[1], "base_t", 4).Bind("thick");
p.Length(l.Lines[4], "upright_t", 4).Bind("thick");
p.Length(l.Lines[5], "leg_b", 40).Bind("leg_b");
p.Close();
Ft.Extrude("Bracket", "L profile", Ft.MidPlane("width"));
Part.Start();
try { Part.Start("x"); } catch (__ScriptFail e) { print("refused: " + e.Message); }
"""

PRINT_AXES = "X = model +X, Y = model -Z, Z = model +Y"
# The bracket in Print: X 0..60, Y -25..25, Z 0..40 (model x 0..60, y 0..40, z -25..25); volume centroid (19.5, 0, 9.5).
PRINT_BOX = "X 0..60, Y -25..25, Z 0..40"

STEPS = [
    # leftovers from an earlier run that stopped part way, if any (not checked: usually none is open)
    ("sw_session", {"action": "close", "name": "t12g_ends", "discard": True}),
    ("sw_session", {"action": "close", "name": "t12g_bracket", "discard": True}),
    # ---------------------------------------------------------------- end conditions
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": ENDS, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": BASE}),
    ("expect_error", False),
    ("expect", "Feature 'Base' [Extrusion] from 'Base profile': blind 10 mm along model +Y, depth@Base = \"base_t\"; volume 0 -> %s mm3." % n(V_BASE)),
    ("expect", "Plane 'Top face plane': 10 mm from 'Top Plane', offset@Top face plane = \"base_t\"; plane through (0, 10, 0), normal model +Y."),
    ("expect", "Sketch 'Top cut profile': fully defined"),
    ("capture", ("top_cut_up", r"refused: (cut 'Top cut up' was not created from 'Top cut profile' \(blind\): FeatureCut4 returns nothing when no material lies ahead: "
                               r"it runs from the sketch plane along model \+Y \(reverse: false runs the other way\)"
                               r"|cut 'Top cut up' removed no material: it runs from the sketch plane along model \+Y\. Pass reverse: false to cut the other way, or move the sketch \(the feature was deleted; its sketch is kept\))")),
    ("expect", "after the refusal: no feature 'Top cut up'"),
    ("expect", "Feature 'Top cut' [ICE] from 'Top cut profile': blind 2 mm along model -Y, depth@Top cut; volume %s -> %s mm3." % (n(V_BASE), n(V_TOP))),
    ("sw_session", {"action": "save"}),
    ("expect_error", False),

    ("sw_exec", {"code": ENDS_1}),
    ("expect_error", False),
    ("expect", "Feature 'Post' [ICE] from 'Post profile': blind 25 mm along model +Y, direction 2: blind 5 mm along model -Y, "
               "depth@Post = \"post_up\", depth2@Post = \"post_down\"; volume %s -> %s mm3." % (n(V_TOP), n(V_POST))),
    ("expect", "refused: cut 'Wrong way' was not created from 'Through hole profile' (up to next): up to next needs material ahead: it runs from the sketch plane along model -Y; pass reverse: true to run the other way"),
    ("expect", "Feature 'Up next hole' [ICE] from 'Through hole profile': up to next along model +Y; volume %s -> %s mm3." % (n(V_POST), n(V_UPNEXT))),
    ("expect", "Plane 'Pocket floor': 6 mm from 'Top Plane', offset@Pocket floor = \"floor_h\"; plane through (0, 6, 0), normal model +Y."),
    ("expect", "Feature 'Pocket' [ICE] from 'Pocket profile': up to 'Pocket floor' along model +Y; volume %s -> %s mm3." % (n(V_UPNEXT), n(V_POCKET))),
    ("expect", "Sketch 'Vertex pocket profile': fully defined"),
    ("expect", "Feature 'Vertex pocket' [ICE] from 'Vertex pocket profile': up to the vertex (6, 6, 16) along model -Y; volume %s -> %s mm3." % (n(V_POCKET), n(V_VERTEX))),
    ("sw_session", {"action": "save"}),
    ("expect_error", False),

    ("sw_exec", {"code": ENDS_2}),
    ("expect_error", False),
    ("expect", "Feature 'Lifted block' [ICE] from 'Lifted profile': blind 5 mm along model +Y, starting 10 mm from the sketch plane along model +Y, "
               "depth@Lifted block, start@Lifted block = \"lift\"; volume %s -> %s mm3." % (n(V_VERTEX), n(V_LIFT))),
    ("expect", "lifted block top: planar face, normal model +Y"),
    ("expect", "Feature 'Draft boss' [ICE] from 'Draft profile': blind 5 mm along model +Y, draft 5 deg inward, depth@Draft boss, draft@Draft boss; volume %s -> %s mm3." % (n(V_LIFT), n(V_DRAFT))),
    ("expect_not", "Note: the draft came out"),
    ("sw_session", {"action": "save"}),
    ("expect_error", False),

    ("sw_exec", {"code": ENDS_3}),
    ("expect_error", False),
    # Which side of the face the offset is taken on is what this step finds out: 3 mm back towards the sketch (63 pi removed) or
    # past the face (90 pi removed). The plan expects the first.
    ("capture", ("offset_hole", r"(Feature 'Offset hole' \[ICE\] from 'Offset hole profile': offset 3 mm from the planar face, normal model \+Y, [^;]*along model \+Y, "
                                r"depth@Offset hole = \"off_d\"; volume " + re.escape(n(V_DRAFT)) + r" -> (" + re.escape(n(V_OFF_SHORT)) + "|" + re.escape(n(V_OFF_PAST)) + r") mm3\.)")),
    ("expect", "volume %s -> %s mm3." % (n(V_DRAFT), n(V_OFF_SHORT))),
    ("expect", "refused: end2 (a second direction) does not go with mid plane, which already runs both ways"),
    ("expect", "refused: end2 cannot be through all, both directions: it ends the second direction"),
    ("expect", "refused: the start offset is 0: leave start out to start on the sketch plane"),
    ("sw_session", {"action": "save"}),
    ("expect_error", False),

    ("sw_inspect", {"sections": ["features"]}),
    ("expect", "  Top cut [ICE] sketch 'Top cut profile' on Top face plane; blind; depth@Top cut = 2 mm"),
    ("expect", "  Post [ICE] sketch 'Post profile' on Top Plane; blind, direction 2 blind; "),
    ("expect", "depth@Post = 25 mm = \"post_up\""),
    ("expect", "depth2@Post = 5 mm = \"post_down\""),
    ("expect", "  Up next hole [ICE] sketch 'Through hole profile' on Top Plane; up to next, reversed"),
    # lib/FtEdit.cs EndName has no names for 3 and 4 yet (see the report): either text passes.
    ("capture", ("pocket_read", r"(  Pocket \[ICE\] sketch 'Pocket profile' on Top Plane; (up to surface|end condition 4), reversed)")),
    ("capture", ("vertex_read", r"(  Vertex pocket \[ICE\] sketch 'Vertex pocket profile' on a face of [^;]+; (up to vertex|end condition 3))")),
    ("expect", "  Lifted block [ICE] sketch 'Lifted profile' on Top Plane; blind; "),
    ("expect", "start@Lifted block = 10 mm = \"lift\""),
    ("expect", "  Draft boss [ICE] sketch 'Draft profile' on a face of Lifted block; blind, draft 5 deg; "),
    ("expect", "draft@Draft boss = 5 deg"),
    ("expect", "  Offset hole [ICE] sketch 'Offset hole profile' on Top Plane; offset from surface, reversed"),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "rebuild problems: none"),
    ("sw_session", {"action": "close", "name": ENDS, "discard": True}),
    ("expect_error", False),

    # ---------------------------------------------------------------- Print coordinate system and exports
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": BRACKET, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": BRACKET_BUILD}),
    ("expect_error", False),
    ("expect", "Coordinate system 'Print' at the origin: " + PRINT_AXES + " (up = model +Y), from "),
    ("expect", "Feature 'Bracket' [Extrusion] from 'L profile': mid plane 50 mm on both sides of the sketch plane, depth@Bracket = \"width\"; volume 0 -> 19200 mm3."),
    ("expect", "Coordinate system 'Print' is already there: " + PRINT_AXES + "."),
    ("expect", "refused: up must be \"y\""),
    ("sw_session", {"action": "save"}),
    ("expect_error", False),

    ("sw_export", {"path": STL, "overwrite": True}),
    ("expect_error", False),
    ("expect", "Coordinate system: Print (" + PRINT_AXES + ", origin (0, 0, 0) mm), the default for .stl when the document has one"),
    ("expect", "STL frame check (Print"),
    ("expect", "mm along X, Y, Z, the bodies 60 x 50 x 40: MATCH"),
    ("expect", "of the box along X, Y, Z, the bodies 0.325, 0.5, 0.2375: MATCH (symmetric along Y"),
    ("expect_not", "could not be put back"),

    ("sw_export", {"path": STEP, "overwrite": True, "verify_reimport": True}),
    ("expect_error", False),
    ("expect", "Coordinate system: Print (" + PRINT_AXES + ", origin (0, 0, 0) mm), the default for .step"),
    ("expect", "STEP vertices: " + PRINT_BOX + " mm ("),
    ("expect", "; the bodies in Print: " + PRINT_BOX + ": MATCH."),
    ("expect", "Re-import: volume 19200 mm3 against 19200 in the model, 1 solid bodies: MATCH."),
    ("expect", "Re-import box: " + PRINT_BOX + " mm; the bodies in Print: " + PRINT_BOX + ": MATCH."),

    ("sw_export", {"path": MF3, "overwrite": True}),
    ("expect_error", False),
    ("expect", "Coordinate system: Print (" + PRINT_AXES + ", origin (0, 0, 0) mm), the default for .3mf"),

    ("sw_export", {"path": STL_MODEL, "overwrite": True, "coordinate_system": "none"}),
    ("expect_error", False),
    ("expect", "Coordinate system: model; document export option 16 set for this export and put back after it."),
    ("expect", "STL frame check (model axes"),
    ("expect", "mm along X, Y, Z, the bodies 60 x 40 x 50: MATCH"),
    ("expect", "the bodies 0.325, 0.2375, 0.5: MATCH (symmetric along Z"),

    ("sw_export", {"path": os.path.join(OUT, "t12g_nope.stl"), "overwrite": True, "coordinate_system": "Nope"}),
    ("expect_error", True),
    ("expect", "The document has no coordinate system named 'Nope'. It has: Print."),
    ("sw_export", {"path": os.path.join(OUT, "t12g_nope.dxf"), "coordinate_system": "Print"}),
    ("expect_error", True),
    ("expect", "coordinate_system is for step, stl, 3mf, x_t and igs files, not .dxf."),
]

# ---------------------------------------------------------------- deliver
if host.need_share("t12g deliver, reopen and save from the share"):
    STEPS += [
        ("sw_session", {"action": "deliver", "path": os.path.join(OUT, "t12g_elsewhere.SLDPRT")}),
        ("expect_error", True),
        ("expect", "deliver writes only to the engineering share " + host.share_with_mac()),
        ("sw_session", {"action": "deliver", "path": DELIVERED, "overwrite": True}),
        ("expect_error", False),
        ("expect", "Delivered t12g_bracket"),
        ("expect", "to " + DELIVERED + " ("),
        ("expect", "File to open: " + DELIVERED + DELIVERED_MAC_NOTE + "."),
        ("expect", " was closed; the delivered file is open as "),
        ("expect_not", "READ-ONLY"),
        ("sw_session", {"action": "list"}),
        ("expect", ") " + DELIVERED + "\n"),
        ("expect_not", BRACKET),
        ("sw_session", {"action": "deliver", "path": DELIVERED, "overwrite": True}),
        ("expect_error", True),
        ("expect", " is already " + DELIVERED + ". Nothing was copied."),
        ("sw_session", {"action": "close", "name": DELIVERED, "discard": True}),
        ("expect_error", False),
        # The guard: the delivered file is the server's, so it opens for editing and saves.
        ("sw_session", {"action": "open", "path": DELIVERED}),
        ("expect_error", False),
        ("expect", "Opened"),
        ("expect_not", "read-only"),
        ("sw_session", {"action": "save"}),
        ("expect_not", "was not created by this server"),
        ("expect", "Saved " + DELIVERED),
        ("sw_session", {"action": "close", "name": DELIVERED, "discard": True}),
        ("expect_error", False),
    ]
else:
    # No share: deliver refuses before anything is saved or copied, and the work copy stays the open document.
    STEPS += [
        ("sw_session", {"action": "deliver", "path": os.path.join(OUT, "t12g_elsewhere.SLDPRT")}),
        ("expect_error", True),
        ("expect", "deliver" + host.NO_SHARE),
        ("sw_session", {"action": "list"}),
        ("expect", BRACKET),
        ("sw_session", {"action": "close", "name": BRACKET, "discard": True}),
        ("expect_error", False),
    ]
