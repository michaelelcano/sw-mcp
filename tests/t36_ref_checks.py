# Phase 12 MR6 and MR7 (2026-12-14): the reference health checks R30 to R33, the flex additions and sw_check suppress, on one scratch
# part: a block 100 (X) x 20 (Y) x 60 (Z) on the Top Plane (the core), a 10 x 10 x 10 lug at x = 30 on its top face with a knob on
# the lug's top face, both mirrored about the Right Plane, a 20 x 10 slot cut Blind 20 (the block's thickness) whose left edge is 10 mm
# from the Right Plane and whose width is slot_w (centred only while slot_w = 20), a 2 mm chamfer on the top front edge, a sketch
# 'Chamfer mark' tied to the chamfer's edge, a sketch 'Marks' whose point sits on the top back-right corner by two dimensions, and a
# post on the block's top (on the Right Plane) carrying a shelf drawn on the Top Plane that touches only the post.
#  - health: ERROR R30 (Chamfer mark is built on a chamfer), NOTE R31 (Knob's sketch is tied to the detail Lug), NOTE R32 (Marks'
#    point lies on a vertex with no relation), NOTE R33 (Slot's Blind depth equals the distance to the block's bottom face);
#  - suppress: Lug takes Knob with it (FAIL; its mirror copy is expected), Edge chamfer has the sketch Chamfer mark as a child (FAIL),
#    the part falls apart without Post (FAIL: Shelf hangs off it); Knob, Lug mirror, Slot and Shelf are clean; the part comes back;
#  - flex slot_w 16 and 24: the slot is no longer centred, so the part, which has a mirror, is no longer symmetric about the Right
#    Plane: both cases fail on it.
# Needs the in-process host (sw_session load_host). Scratch part t36.SLDPRT in <work_dir>\tests, closed without saving at the end.
import ntpath

from host import work

OUT = work("tests")
PART = ntpath.join(OUT, "t36.SLDPRT")

BUILD = r"""
Par.Set("block_w", 100); Par.Set("block_d", 60); Par.Set("slot_w", 20);
SkSketch s = Sk.Begin("Top Plane", "Block profile").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 100, 60); s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "block_w", 100).Bind("block_w"); s.Length(r.Left, "block_d", 60).Bind("block_d");
s.Close();
Ft.Extrude("Block", "Block profile", Ft.Blind(20));

SkSketch l = Sk.Begin(Pick.FaceAt(0, 20, 0), "Lug profile").For(Sk.Use.Boss);
double[] lc = l.FromModel(30, 20, 0);
SkRect lr = l.CenterRect(lc[0], lc[1], 10, 10); l.Horizontal(lr.Center, l.Origin);
l.Length(lr.Bottom, "lug_w", 10); l.Length(lr.Left, "lug_d", 10); l.Dist(lr.Center, l.Ref("Right Plane"), "lug_x", 30);
l.Close();
Ft.Extrude("Lug", "Lug profile", Ft.Blind(10));

SkSketch k = Sk.Begin(Pick.FaceAt(30, 30, 0), "Knob profile").For(Sk.Use.Boss);
double[] kc = k.FromModel(30, 30, 0);
SkCircle ci = k.Circle(kc[0], kc[1], 6); k.Horizontal(ci.Center, k.Origin); k.Dia(ci, "knob_d", 6); k.Dist(ci.Center, k.Ref("Right Plane"), "knob_x", 30);
k.Close();
Ft.Extrude("Knob", "Knob profile", Ft.Blind(5));
Ft.Mirror("Lug mirror", new string[] { "Lug", "Knob" }, "Right Plane");

SkSketch t = Sk.Begin(Pick.FaceAt(0, 20, 20), "Slot profile").For(Sk.Use.Cut);
double[] a = t.FromModel(-10, 20, 5), b = t.FromModel(10, 20, -5);
SkRect sr = t.CornerRect(a[0], a[1], b[0], b[1]);
t.Length(sr.Bottom, "slot_w", 20).Bind("slot_w"); t.Length(sr.Left, "slot_d", 10);
t.Dist(sr.BL, t.Ref("Right Plane"), "slot_left", 10); t.Dist(sr.BL, t.Ref("Front Plane"), "slot_z", 5);
t.Close();
Ft.Cut("Slot", "Slot profile", Ft.Blind(20));

SkSketch po = Sk.Begin(Pick.FaceAt(0, 20, -20), "Post profile").For(Sk.Use.Boss);
double[] pc = po.FromModel(0, 20, -20);
SkCircle pci = po.Circle(pc[0], pc[1], 6); po.Vertical(pci.Center, po.Origin); po.Dia(pci, "post_d", 6); po.Dist(pci.Center, po.Ref("Front Plane"), "post_z", 20);
po.Close();
Ft.Extrude("Post", "Post profile", Ft.Blind(10));

SkSketch sh = Sk.Begin("Top Plane", "Shelf profile").For(Sk.Use.Boss);
double[] hc = sh.FromModel(0, 0, -20);
SkRect hr = sh.CenterRect(hc[0], hc[1], 10, 10); sh.Vertical(hr.Center, sh.Origin);
sh.Length(hr.Bottom, "shelf_w", 10); sh.Length(hr.Left, "shelf_d", 10); sh.Dist(hr.Center, sh.Ref("Front Plane"), "shelf_z", 20);
sh.Close();
Ft.Extrude("Shelf", "Shelf profile", Ft.Blind(4), start: Ft.StartOffset(28));

Ft.Chamfer("Edge chamfer", Pick.EdgeAt(0, 20, 30), 2);

SkSketch m = Sk.Begin(Pick.FaceAt(0, 20, 20), "Chamfer mark").For(Sk.Use.Any);
double[] mp = m.FromModel(20, 20, 28); SkPoint p = m.Point(mp[0], mp[1]); m.Coincident(p, m.Ref(Pick.EdgeAt(0, 20, 28)));
m.Close(allowUnderDefined: "t36: a point tied to the chamfer's edge, free along it");

SkSketch v = Sk.Begin(Pick.FaceAt(0, 20, 20), "Marks").For(Sk.Use.Any);
double[] vp = v.FromModel(50, 20, -30); SkPoint q = v.Point(vp[0], vp[1]);
v.Dist(q, v.Ref("Right Plane"), "mark_x", 50); v.Dist(q, v.Ref("Front Plane"), "mark_z", 30);
v.Close();
"""

STEPS = [
    ("sw_session", {"action": "load_host"}),
    ("expect_error", False),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": BUILD, "render": False}),
    ("expect_error", False),

    ("sw_check", {"action": "health"}),
    ("expect_re", r"ERROR R30 sketch 'Chamfer mark'.*is built on a chamfer \('Edge chamfer' \[Chamfer\]\)"),
    ("expect_re", r"NOTE R31 sketch 'Knob profile'.*belongs to the detail feature 'Knob' and is tied to the detail feature 'Lug'"),
    ("expect_re", r"NOTE R32 sketch 'Marks'.*exactly on the model with no relation tying it \(.*a vertex at \(50, 20, -30\)"),
    ("expect_re", r"NOTE R33 feature 'Slot'.*Blind depth of 20 mm, exactly the distance from its sketch plane to a face of 'Block'"),
    ("expect_not", "R32 sketch 'Chamfer mark'"),
    ("expect_not", "R31 sketch 'Lug profile'"),
    ("expect_not", "R31 feature 'Knob'"),
    ("expect_not", "R32 sketch 'Block profile'"),
    ("expect_not", "R33 feature 'Post'"),     # its top is level with the lug's top: a detail's face, not the core's
    ("expect_not", "R32 sketch 'Shelf profile'"),

    ("sw_check", {"action": "suppress"}),
    ("expect_error", True),
    ("expect_re", r"FAIL Lug \[(ICE|Extrusion)\]: 'Knob' \[(ICE|Extrusion)\] went with it \(it depends on Lug\) \(its copy 'Lug mirror' went with it"),
    ("expect_not", "'Knob profile' [ProfileFeature] went with it"),
    ("expect_re", r"ok   Knob \[(ICE|Extrusion)\]"),
    ("expect_re", r"ok   Lug mirror \[MirrorPattern\]"),
    ("expect_re", r"ok   Slot \[(ICE|Cut)\]"),
    ("expect_re", r"FAIL Edge chamfer \[Chamfer\]: 'Chamfer mark' \[ProfileFeature\] is built on it \("),
    ("expect_re", r"FAIL Post \[(ICE|Extrusion)\]: without it the part falls apart into 2 solid bodies"),
    ("expect_re", r"ok   Shelf \[(ICE|Extrusion)\]"),
    ("expect", "SUPPRESS: 3 of 7 take other features with them or fail."),
    ("expect_not", "DID NOT COME BACK"),

    ("sw_check", {"action": "flex", "parameters": ["slot_w"], "ranges": {"slot_w": [16, 24]}}),
    ("expect_error", False),   # flex reports failing cases in its text; the call itself succeeds
    ("expect", "no longer symmetric about the Right Plane (x = 0)"),
    ("expect", "FLEX: 0 of 2 cases rebuild cleanly"),

    ("sw_session", {"action": "close", "name": PART, "discard": True}),
]
