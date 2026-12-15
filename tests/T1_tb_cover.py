# T1 (docs/DESIGN.md section 8, rebuilt in Phase 4 the way the user models): the dock 2 TB cover as a native parametric part. Part frame:
# origin at the centre of the plate's bottom face (a center rectangle on the origin, as every plate of his is), +X across, +Y up, the
# front edge at +Z (Top Plane sketch y = -model Z). Hole groups hang on frames and are located once: the four cover screws are Hole
# Wizard counterbores on the corners of a construction frame (5 dimensions for 4 holes), the clamp screw clearance is Concentric with
# the insert bores (no location dimensions), the relief is centred on the rear insert by a relation, not by "clamp_x2 - relief_w / 2".
# Numbers: mbp-dock/solidworks/oracle_numbers.json through dock2_common.py (Fusion oracle, final volume 21236.5242 mm3).
# Scratch part in <work_dir>\T1, created by this test and closed at the end. The health step joins with E1.
import os

from host import need, work  # work_dir from tests/host.py; the folder is made on Windows only
OUT = work("T1")
PART = os.path.join(OUT, "tb_cover.SLDPRT")
# The Fusion oracle's STEP (read only; sw_check compare imports a temporary copy) and its frame:
# p_part = (xF - 56.525, zF + 4, -yF + 337.05) (the Phase 2 corner frame moved by the half plate, 29.22 across and 23.45 deep).
# A file only one host has (mbp-dock/solidworks/source/ref-fusion-rear-block-and-cover.step in the Mac's folder): set SWMCP_T1_REF to
# its path on this host; without it the compare steps are skipped.
REF = need("SWMCP_T1_REF", "T1 compare against the Fusion STEP")
REF_XF = [1, 0, 0, -56.525, 0, 0, 1, 4, 0, -1, 0, 337.05, 0, 0, 0, 1]
CHECK_ARG = "action"   # sw_check's selector (src/Check.cs)

PARAMS = r"""
Par.Set("cover_w", 58.44, note: "cover width, along X");
Par.Set("cover_d", 46.9, note: "cover depth front to back, along -Z");
Par.Set("cover_t", 8.08, note: "cover thickness, along Y");
Par.Set("screw_d", 3.4, note: "M3 clearance: 4 cover screws and 2 clamp screws");
Par.Set("cbore_d", 6.2, note: "M3 cap screw head counterbore, from the bottom");
Par.Set("cbore_h", 3.2, note: "counterbore depth from the bottom");
Par.Set("screw_l_in", 9.4, note: "left screw pair from the left edge");
Par.Set("screw_rb_in", 12.7, note: "right-back screw from the right edge");
Par.Set("screw_rf_in", 7.0, note: "right-front screw from the right edge");
Par.Set("screw_f_in", 5.0, note: "front screw pair from the front edge");
Par.Set("screw_b_in", 14.72, note: "back screw pair from the back edge");
Par.Set("clamp_x1", 21.995, note: "front-port clamp from the left edge");
Par.Set("clamp_x2", 36.845, note: "rear-port clamp from the left edge");
Par.Set("clamp_f", 9.92, note: "clamp bores from the front edge");
Par.Set("ins_d", 4.0, note: "heat-set insert bore");
Par.Set("ins_depth", 6.0, note: "insert bore depth from the top: insert 5.7 + 0.3");
Par.Set("ins_chamfer", 0.5, note: "insert bore entrance chamfer, 45 deg");
Par.Set("relief_w", 12.19, note: "rear clamp relief width, centred on the rear clamp");
Par.Set("relief_f", 22.51, note: "rear clamp relief start, back from the front edge");
Par.Set("relief_len", 5.17, note: "rear clamp relief length, front to back");
Par.Set("relief_h", 0.79, note: "rear clamp relief depth from the top");
Par.Set("reveal", 1.0, note: "45 deg chamfer round the underside");
"""

PLATE = r"""
SkSketch p = Sk.Begin("Top Plane", "Plate sketch").For(Sk.Use.Boss);
SkRect r = p.CenterRect(0, 0, 58.44, 46.9);
p.Coincident(r.Center, p.Origin);
p.Length(r.Bottom, "cover_w", 58.44).Bind("cover_w");
p.Length(r.Left, "cover_d", 46.9).Bind("cover_d");
print("Top Plane sketch +y is model " + (p.ToModel(0, 1)[2] < 0 ? "-Z" : "+Z"));
p.Close();
Ft.Extrude("Cover plate", "Plate sketch", Ft.Blind("cover_t"));
"""

# Face picks and edge references (model mm, origin at the bottom centre): the plate's bottom face (y 0) and top face (y cover_t), each
# with its four outer edges; and the relations that mean "same model X" or "along model Z" whichever way a face's sketch is turned.
MEMBERS = r"""
static IFace2 Bottom() { return Pick.FaceAt(0, 0, -15); }
static IFace2 TopFace() { return Pick.FaceAt(-15, 8.08, -15); }
static IEdge Side(IFace2 f, double x, double z) { return Pick.EdgesBetween(f, Pick.FaceAt(x, 4, z), 1)[0]; }
static IEdge LeftOf(IFace2 f) { return Side(f, -29.22, 0); }
static IEdge RightOf(IFace2 f) { return Side(f, 29.22, 0); }
static IEdge FrontOf(IFace2 f) { return Side(f, 0, 23.45); }
static IEdge BackOf(IFace2 f) { return Side(f, 0, -23.45); }
static bool XAlongX(SkSketch s) { double[] a = s.ToModel(0, 0), b = s.ToModel(1, 0); return Math.Abs(b[0] - a[0]) > 0.5; }
static void AlongX(SkSketch s, SkLine l) { if (XAlongX(s)) s.Horizontal(l); else s.Vertical(l); }
static void AlongZ(SkSketch s, SkLine l) { if (XAlongX(s)) s.Vertical(l); else s.Horizontal(l); }
static void SameZ(SkSketch s, SkPoint a, SkPoint b) { if (XAlongX(s)) s.Horizontal(a, b); else s.Vertical(a, b); }
static void SameX(SkSketch s, SkPoint a, SkPoint b) { if (XAlongX(s)) s.Vertical(a, b); else s.Horizontal(a, b); }
static double[] At(SkSketch s, double x, double y, double z) { return s.FromModel(x, y, z); }
static SkLine AlongModel(SkSketch s, SkRect r, int axis)
{
    foreach (SkLine l in r.Lines) { double[] a = s.ToModel(l.Start.X, l.Start.Y), b = s.ToModel(l.End.X, l.End.Y); if (Math.Abs(b[axis] - a[axis]) > 1e-6) return l; }
    throw new Exception("no rectangle side runs along model axis " + axis);
}
static SkPoint FrontLeft(SkSketch s, SkRect r)
{
    SkPoint best = null; double bx = 1e9, bz = -1e9;
    foreach (SkPoint p in new SkPoint[] { r.BL, r.BR, r.TR, r.TL }) { double[] m = s.ToModel(p.X, p.Y); if (m[0] < bx - 1e-6 || (Math.Abs(m[0] - bx) < 1e-6 && m[2] > bz)) { best = p; bx = m[0]; bz = m[2]; } }
    return best;
}
"""

# The four cover screws: a construction frame on the bottom face (front and back sides along X, left side along Z, the right side
# slanted because the right pair is not in line), a point on each corner, five dimensions from the edges; Hole Wizard counterbores.
SCREWS = r"""
IFace2 bottom = Bottom();
SkSketch h = Sk.Begin(bottom, "Screw positions");
double[] lf = At(h, -19.82, 0, 18.45), rf = At(h, 22.22, 0, 18.45), rb = At(h, 16.52, 0, -8.73), lb = At(h, -19.82, 0, -8.73);
SkLine front = h.CLine(lf[0], lf[1], rf[0], rf[1]);
SkLine right = h.CLine(front.End, h.Point(rb[0], rb[1]));
SkLine back = h.CLine(right.End, h.Point(lb[0], lb[1]));
SkLine left = h.CLine(back.End, front.Start);
AlongX(h, front); AlongX(h, back); AlongZ(h, left);
SkPoint[] pts = { h.Point(lf[0], lf[1]), h.Point(rf[0], rf[1]), h.Point(rb[0], rb[1]), h.Point(lb[0], lb[1]) };
h.Coincident(pts[0], front); h.Coincident(pts[0], left); h.Coincident(pts[1], front); h.Coincident(pts[1], right);
h.Coincident(pts[2], back); h.Coincident(pts[2], right); h.Coincident(pts[3], back); h.Coincident(pts[3], left);
SkRef L = h.Ref(LeftOf(bottom)), R = h.Ref(RightOf(bottom)), F = h.Ref(FrontOf(bottom)), B = h.Ref(BackOf(bottom));
h.Dist(pts[0], L, "left_pair_from_left", 9.4).Bind("screw_l_in");
h.Dist(pts[0], F, "front_pair_from_front", 5).Bind("screw_f_in");
h.Dist(pts[3], B, "back_pair_from_back", 14.72).Bind("screw_b_in");
h.Dist(pts[2], R, "rb_from_right", 12.7).Bind("screw_rb_in");
h.Dist(pts[1], R, "rf_from_right", 7).Bind("screw_rf_in");
h.Close();
Ft.Hole("Screw counterbores", pts, Ft.Cbore("M3", "screw_d", "cbore_d", "cbore_h"));
"""

# The clamps: insert bores from the top (the leaders, located once), their entrance chamfers, the screw clearance from the bottom
# Concentric with the bores, and the relief centred on the rear bore by a relation.
CLAMPS = r"""
IFace2 top = TopFace();
SkSketch b = Sk.Begin(top, "Insert sketch").For(Sk.Use.Cut);
double[] q1 = At(b, -7.225, 8.08, 13.53), q2 = At(b, 7.625, 8.08, 13.53);
SkCircle i1 = b.Circle(q1[0], q1[1], 4), i2 = b.Circle(q2[0], q2[1], 4);
b.Dia(i1, "ins_d", 4).Bind("ins_d");
b.Equal(i1, i2);
SameZ(b, i1.Center, i2.Center);
SkRef bl = b.Ref(LeftOf(top)), bf = b.Ref(FrontOf(top));
b.Dist(i1.Center, bl, "front_clamp_from_left", 21.995).Bind("clamp_x1");
b.Dist(i2.Center, bl, "rear_clamp_from_left", 36.845).Bind("clamp_x2");
b.Dist(i1.Center, bf, "clamps_from_front", 9.92).Bind("clamp_f");
b.Close();
Ft.Cut("Clamp insert bores", "Insert sketch", Ft.Blind("ins_depth"));

top = TopFace();
List<IEdge> rims = new List<IEdge>();
rims.AddRange(Pick.Rim(Pick.FaceAt(-7.225 + 2, 6, 13.53), top, 1));
rims.AddRange(Pick.Rim(Pick.FaceAt(7.625 + 2, 6, 13.53), top, 1));
Ft.Chamfer("Insert chamfers", rims, "ins_chamfer");

IFace2 bottom = Bottom();
IEdge floor1 = Pick.Rim(Pick.FaceAt(-7.225 + 2, 4, 13.53), Pick.FaceAt(-7.225 + 1, 2.08, 13.53), 1)[0];
IEdge floor2 = Pick.Rim(Pick.FaceAt(7.625 + 2, 4, 13.53), Pick.FaceAt(7.625 + 1, 2.08, 13.53), 1)[0];
SkSketch u = Sk.Begin(bottom, "Clamp screw sketch").For(Sk.Use.Cut);
double[] u1 = At(u, -7.225, 0, 13.53), u2 = At(u, 7.625, 0, 13.53);
SkCircle s1 = u.Circle(u1[0], u1[1], 3.4), s2 = u.Circle(u2[0], u2[1], 3.4);
u.Dia(s1, "screw_d", 3.4).Bind("screw_d");
u.Equal(s1, s2);
u.Concentric(s1, u.Ref(floor1)); u.Concentric(s2, u.Ref(floor2));
u.Close();
Ft.Cut("Clamp screw clearance", "Clamp screw sketch", Ft.ThroughAll());

top = TopFace();
IEdge rearRim = Pick.EdgesBetween(top, Pick.FaceAt(7.625 + 2.25, 7.83, 13.53), 1)[0];
SkSketch v = Sk.Begin(top, "Relief sketch").For(Sk.Use.Cut);
bool xx = XAlongX(v);
double[] rc = At(v, 7.625, 8.08, -1.645), rq = At(v, 7.625, 8.08, 13.53);
SkRect rr = v.CenterRect(rc[0], rc[1], xx ? 12.19 : 5.17, xx ? 5.17 : 12.19);
v.Length(AlongModel(v, rr, 0), "relief_w", 12.19).Bind("relief_w");
v.Length(AlongModel(v, rr, 2), "relief_len", 5.17).Bind("relief_len");
v.Dist(FrontLeft(v, rr), v.Ref(FrontOf(top)), "relief_from_front", 22.51).Bind("relief_f");
SkCircle rear = v.CCircle(rq[0], rq[1], 5.0);
v.Coradial(rear, v.Ref(rearRim));
SameX(v, rr.Center, rear.Center);
v.Close();
Ft.Cut("Rear clamp relief", "Relief sketch", Ft.Blind("relief_h"));

Ft.Chamfer("Underside reveal", Pick.OuterEdges(Bottom(), 4), "reveal");
"""

STEPS = [
    ("sw_session", {"action": "close", "name": PART, "discard": True}),   # a leftover from an earlier run, if any
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART, "overwrite": True}),
    ("expect_error", False),
    ("stop_on_error", True),
    ("sw_exec", {"code": PARAMS + PLATE}),
    ("expect_error", False),
    ("expect", "Top Plane sketch +y is model -Z"),
    ("expect", "Sketch 'Plate sketch': fully defined"),
    ("expect", "volume 0 -> 22145.95"),
    ("sw_exec", {"code": SCREWS, "members": MEMBERS}),
    ("expect_error", False),
    ("expect", "Sketch 'Screw positions': fully defined"),
    ("expect", "Feature 'Screw counterbores' [HoleWzd]: 4 counterbored M3 holes at 4 points"),
    ("expect", "-> 21582.28"),
    ("sw_exec", {"code": CLAMPS, "members": MEMBERS}),
    ("expect_error", False),
    ("sw_inspect", {"sections": ["summary", "features"]}),
    ("expect", "volume 21236.52 mm3"),
    ("expect", "58.44 x 8.08 x 46.9 mm, from (-29.22, 0, -23.45) to (29.22, 8.08, 23.45)"),
    ("expect", "(all fully defined)"),
    ("expect", "rebuild problems: none"),
    ("sw_parameters", {}),
    ("sw_session", {"action": "save"}),
    ("expect_error", False),
    # The plan's pass line: every sketch fully defined, no Fixed relation, every driving dimension named, health clean (no ERROR).
    # NOTE and INFO lines are allowed; they are printed for the modeling review.
    ("sw_check", {CHECK_ARG: "health", "verbose": True}),
    ("expect_error", False),
    ("expect", "HEALTH: clean ("),
    ("expect_not", "ERROR "),
    ("expect_not", " R2 "),
    ("expect_not", " R6 "),
    ("expect_not", " R17 "),
    ("expect", "INFO wizard sketch 'Sketch3'"),
    ("expect_not", "INFO R12"),   # Hole Wizard's sizes read as driven but hold the hole
    *([
        ("sw_check", {CHECK_ARG: "compare", "path": REF, "transform": REF_XF, "body": "TB cover", "timeout_s": 300}),
        ("expect_error", False),
        ("expect", "TB cover[1] 21236.5242 mm3"),
        ("expect", "part minus STEP: 0 pieces, 0 mm3"),
        ("expect", "STEP minus part: 0 pieces, 0 mm3"),
        ("expect", "COMPARE: MATCH"),
        ("expect", "The part was not changed: Measured change: none"),
    ] if REF else []),
    ("sw_check", {CHECK_ARG: "flex", "parameters": ["cover_w", "cover_t", "screw_d"],
                  "ranges": {"cover_w": [52, 73], "cover_t": [7, 10], "screw_d": [3.0, 4.0]}, "timeout_s": 300}),
    ("expect_error", False),
    ("expect", "FLEX: 6 of 6 cases rebuild cleanly."),
    ("expect", "ok    cover_w 58.44 -> 52 mm: volume 18802.51 mm3"),
    ("expect", "ok    cover_w 58.44 -> 73 mm: volume 26739.51 mm3"),
    ("expect", "ok    cover_t 8.08 -> 7 mm"),
    ("expect", "ok    cover_t 8.08 -> 10 mm"),
    ("expect", "ok    screw_d 3.4 -> 3 mm"),
    ("expect", "ok    screw_d 3.4 -> 4 mm"),
    ("expect", "Put back: equations as at the start; volume 21236.52 mm3, the same as at the start"),
    ("sw_session", {"action": "close", "name": PART, "discard": True}),
    ("expect_error", False),
]
