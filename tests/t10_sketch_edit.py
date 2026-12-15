# Phase 2 of docs/DESIGN.md, sketch builder: the rest of A2 (Polyline, Path with arcs, Slot, Polygon, Offset), A3 model references and
# Convert Entities on a face sketch (P14), the zero-distance message, the Arc path defined by intent calls (A8: nothing automatic), and
# A7 editing a sketch a feature already uses:
# a failed edit is undone by reopening the saved file (4.9 b), a good one closes fully defined. Saved scratch part in
# <work_dir>\tests (created by this test, never the user's); closed at the end.
import os

from host import work  # work_dir from tests/host.py; the folder is made on Windows only
OUT = work("tests")
PART = os.path.join(OUT, "t10_sketches.SLDPRT")

M = r'''
static IFace2 FaceN(int axis, double sign) { foreach (object bo in (object[])((IPartDoc)doc).GetBodies2(0, true)) foreach (object fo in (object[])((IBody2)bo).GetFaces()) { IFace2 f = (IFace2)fo; double[] n = f.Normal as double[]; if (n != null && n[axis] * sign > 0.99) return f; } return null; }
static IEdge EdgeOf(IFace2 face, int axis, double mm) { foreach (object eo in (object[])face.GetEdges()) { IEdge e = (IEdge)eo; double[] a = ((IVertex)e.GetStartVertex()).GetPoint() as double[], b = ((IVertex)e.GetEndVertex()).GetPoint() as double[]; if (Math.Abs(a[axis] * 1000 - mm) < 1e-6 && Math.Abs(b[axis] * 1000 - mm) < 1e-6) return e; } return null; }
static string Box(List<SkSeg> segs) { double x0 = 1e9, y0 = 1e9, x1 = -1e9, y1 = -1e9; foreach (SkLine l in segs.OfType<SkLine>()) foreach (SkPoint p in new SkPoint[] { l.Start, l.End }) { x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); } return "(" + Ctx.N(x0) + ", " + Ctx.N(y0) + ") - (" + Ctx.N(x1) + ", " + Ctx.N(y1) + ")"; }
'''

SHAPES = r"""
// a closed L outline: six lines, joined, with Horizontal / Vertical
SkSketch s = Sk.Begin("Front Plane", "L outline");
SkPath l = s.Polyline(true, 0, 0, 40, 0, 40, 10, 10, 10, 10, 30, 0, 30);
s.Coincident(l.First, s.Origin);
print("L: " + l.Segs.Count + " lines, relations " + s.RelationCount());
s.Length(l.Lines[0], "leg_w", 40); s.Length(l.Lines[1], "leg_t", 10); s.Length(l.Lines[4], "post_w", 10); s.Length(l.Lines[5], "post_h", 30);
s.For(Sk.Use.Boss).Close();

// a path with a tangent arc and a centre arc, defined by intent: the bottom edge on the origin's X axis, the corner round and the cap
// blend into the right side, the cap is a half round, the overall width and the shoulder height from the datum edges, one round size
SkSketch a = Sk.Begin("Front Plane", "Arc path");
SkPath p = a.Path(60, 0).LineTo(80, 0).TangentTo(90, 10).LineTo(90, 30).ArcTo(80, 30, 70, 30).LineTo(60, 30).Close();
print("path: " + p.Segs.Count + " segments (" + p.Arcs.Length + " arcs), relations " + a.RelationCount() + ", " + SkRead.StatusName(a.S.GetConstrainedStatus()));
SkArc t = p.Arcs[0]; print("tangent arc radius " + Ctx.N(t.Radius) + " centre (" + Ctx.N(t.Center.X) + ", " + Ctx.N(t.Center.Y) + ") ccw " + t.Ccw);
SkArc c = p.Arcs[1]; print("centre arc radius " + Ctx.N(c.Radius) + " from (" + Ctx.N(c.Start.X) + ", " + Ctx.N(c.Start.Y) + ") to (" + Ctx.N(c.End.X) + ", " + Ctx.N(c.End.Y) + ") ccw " + c.Ccw);
SkLine l0 = p.Lines[0], l1 = p.Lines[1], l3 = p.Lines[3];
a.Tangent(t, l1); a.Tangent(l1, c); a.Horizontal(c.Start, c.End);
a.Horizontal(a.Origin, l0.Start); a.DistH(a.Origin, l0.Start, "path_x", 60);
a.Dist(l3, l1, "path_w", 30); a.Length(l3, "shoulder_h", 30);
a.Rad(t, "round_r", 10); a.Equal(t, c);
a.For(Sk.Use.Boss).Close();

// a slot and a hexagon
SkSketch h = Sk.Begin("Top Plane", "Slot and hex");
SkSlot sl = h.Slot(-20, 0, 20, 0, 8);
print("slot relations " + h.RelationCount());
h.Midpoint(h.Origin, sl.Axis);
h.Length(sl.Axis, "slot_len", 40); h.Dist(sl.Side1, sl.Side2, "slot_w", 8);
SkPolygon hx = h.Polygon(0, 30, 6, 10);
print("hex: " + hx.Lines.Length + " lines, flat " + hx.Flat.Id + " horizontal " + hx.Flat.IsHorizontal + ", relations " + h.RelationCount());
h.Dia(hx.Circle, "hex_af", 10); h.Vertical(h.Origin, hx.Center); h.DistV(h.Origin, hx.Center, "hex_y", 30);
try { h.DistH(h.Origin, hx.Center, "zero_x"); } catch (__ScriptFail e) { print("zero: " + e.Message); }
h.Close();

// an offset outline
SkSketch o = Sk.Begin("Right Plane", "Offset ring");
SkRect r = o.CornerRect(0, 0, 30, 20);
o.Coincident(r.BL, o.Origin); o.Length(r.Bottom, "ow", 30); o.Length(r.Left, "oh", 20);
List<SkSeg> ring = o.Offset(r.Bottom, 3, "gap");
print("offset: " + ring.Count + " segments, box " + Box(ring));
o.For(Sk.Use.Boss).Close();
"""

BLOCK = r"""
SkSketch s = Sk.Begin("Top Plane", "Base");
SkRect r = s.CenterRect(0, 0, 60, 40); s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "w"); s.Length(r.Left, "d"); s.For(Sk.Use.Boss).Close();
Ft.Extrude("Block", "Base", Ft.Blind(10));
"""

FACE = r"""
IFace2 top = FaceN(1, 1); if (top == null) Fail("no top face");
IEdge front = EdgeOf(top, 2, 20), right = EdgeOf(top, 0, 30);
SkSketch s = Sk.Begin(top, "Boss on top");
double[] at = s.FromModel(20, 10, 10);
SkCircle c = s.Circle(at[0], at[1], 6);
s.Dist(c.Center, s.Ref(front), "inset_front", 10);
s.Dist(c.Center, s.Ref(right), "inset_right", 10);
s.Dia(c, "boss_d", 6);
s.For(Sk.Use.Boss).Close();
Ft.Extrude("Boss", "Boss on top", Ft.Blind(5));

SkSketch k = Sk.Begin(FaceN(1, -1), "Rim");
List<SkSeg> rim = k.Convert(FaceN(1, -1));
print("rim: " + rim.Count + " segments");
k.Close();
"""

NEVER_SAVED = r"""
SkSketch s = Sk.Edit("Base");
s.Close();
"""

EDIT_FAIL = r"""
SkSketch s = Sk.Edit("Slot and hex");
SkLine ax = s.Entities.OfType<SkLine>().First(x => x.Construction);
print("axis " + ax.Id + " found again: " + (s.Find<SkLine>(ax.Id) == ax));
s.DeleteRelation("horizontal", ax);
s.Close();
"""

EDIT_OK = r"""
SkSketch s = Sk.Edit("Slot and hex");
SkLine ax = s.Entities.OfType<SkLine>().First(x => x.Construction);
SkCircle hc = s.Entities.OfType<SkCircle>().First(x => x.Construction);
s.DeleteRelation("horizontal", ax);
try { s.DistV(ax.Start, ax.End, "tilt"); } catch (__ScriptFail e) { print("zero: " + e.Message); }
s.Horizontal(ax.Start, ax.End);
s.DeleteDim("hex_y");
s.DistV(s.Origin, hc.Center, "hex_rise", 30);
SkPoint extra = s.Point(50, 50); s.Delete(extra);
try { s.DeleteRelation("tangent", ax); } catch (__ScriptFail e) { print("none: " + e.Message); }
s.Close();
"""

STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("capture", ("doc", r"New part from [^:]+: (.+?) \(part")),
    ("sw_exec", {"code": NEVER_SAVED}),
    ("expect_error", True),
    ("expect", "REFUSED: the script edits existing sketches or features (line 2: SkSketch s = Sk.Edit(\"Base\");)"),
    ("expect", "has never been saved"),
    ("sw_session", {"action": "save_as", "path": PART, "overwrite": True}),
    ("expect_error", False),

    ("sw_exec", {"code": SHAPES, "members": M}),
    ("expect_error", False),
    ("expect", "L: 6 lines, relations 7"),
    ("expect", "Sketch 'L outline': fully defined, 6 segments, 7 relations, 4 dimensions"),
    ("expect", "path: 6 segments (2 arcs)"),
    ("expect", "tangent arc radius 10 centre (80, 10) ccw True"),
    ("expect", "centre arc radius 10 from (90, 30) to (70, 30) ccw True"),
    ("expect", "Sketch 'Arc path': fully defined, 6 segments"),
    ("expect", "4 dimensions (path_x 60 mm, path_w 30 mm, shoulder_h 30 mm, round_r 10 mm)"),
    ("expect", "SKETCH NOTE: path_w and shoulder_h are all 30 mm and not linked"),
    ("expect", "is a sketch fillet (10 mm, tangent to L"),
    ("expect_not", "auto_"),
    ("expect", "slot relations 6"),
    ("expect", "hex: 6 lines"),
    ("expect", "horizontal True"),
    ("expect", "zero: dimension zero_x: origin (0, 0) and P"),
    ("expect", "are vertically in line, so the horizontal distance is 0 and SOLIDWORKS will not create it. Use s.Vertical("),
    ("expect", "Sketch 'Slot and hex': fully defined"),
    ("expect", "offset: 4 segments, box (-3, -3) - (33, 23)"),
    ("expect", "Sketch 'Offset ring': fully defined"),

    ("sw_exec", {"code": "{" + BLOCK + "}\n{" + FACE + "}", "members": M}),
    ("expect_error", False),
    ("expect", "Sketch 'Boss on top' begun on a face of Block"),
    ("expect", "Sketch 'Boss on top': fully defined"),
    ("expect", "Feature 'Boss' [ICE] from 'Boss on top': blind 5 mm along model +Y"),
    ("expect", "rim: 4 segments"),
    ("expect", "Sketch 'Rim': fully defined"),
    ("sw_inspect", {"sections": ["sketch"], "feature": "Boss on top"}),
    ("expect", "inset_front@Boss on top = 10 mm, distance P"),
    ("expect", "to model edge"),
    ("expect_not", "NOT TIED"),
    ("sw_inspect", {"sections": ["sketch"], "feature": "Rim"}),
    ("expect", "convert entity "),
    ("expect", "model edge (L"),
    ("expect", "FULLY DEFINED, 4 segments, 4 relations, 0 dimensions"),
    ("expect_not", "NOT TIED"),
    ("sw_session", {"action": "save"}),
    ("expect_error", False),

    ("sw_inspect", {"sections": ["sketch"], "feature": "Slot and hex"}),
    ("capture", ("before", r"(FULLY DEFINED, \d+ segments, \d+ relations, \d+ dimensions)")),
    ("sw_exec", {"code": EDIT_FAIL}),
    ("expect_error", True),
    ("expect", "found again: True"),
    ("expect", "Deleted horizontal L"),
    ("expect", "is UNDER DEFINED (R1): 1 degree of freedom is free (position 1)"),
    ("expect", "turns about what ties it: nothing holds the direction of L"),
    ("expect", "RESTORED FROM " + PART),
    ("expect", "Measured change: none"),
    ("sw_inspect", {"sections": ["sketch"], "feature": "Slot and hex"}),
    ("expect", "{before}"),
    ("expect", "    horizontal L"),

    ("sw_exec", {"code": EDIT_OK}),
    ("expect_error", False),
    ("expect", "opened for editing on Top Plane: FULLY DEFINED"),
    ("expect", "zero: dimension tilt:"),
    ("expect", "Deleted dimension hex_y@Slot and hex"),
    ("expect", "Deleted P"),
    ("expect", "none: no tangent relation on L"),
    ("expect", "Sketch 'Slot and hex' (edited): fully defined"),
    ("expect", "hex_rise 30 mm"),
    ("expect", "Rebuild problems: none"),
    ("sw_inspect", {"sections": ["sketch"], "feature": "Slot and hex"}),
    ("expect", "horizontal points P"),
    ("expect", "hex_rise@Slot and hex = 30 mm, vertical distance origin to P"),
    ("expect_not", "hex_y@"),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "(all fully defined)"),
    ("sw_session", {"action": "close", "name": PART, "discard": True}),
    ("expect_error", False),
]
