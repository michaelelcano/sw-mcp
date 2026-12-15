# P41b (2026-12-12): why Ft.SketchedBend returned null in P41 (plate + 20 mm hole + flange up + flange down, line at x = -60 edge to
# edge, 30 deg, fixed point (0, 0, 30)) when t19a's (plate only, line 40 mm from the -X edge, 90 deg, fixed (50, 0, 0)) worked.
# Part A has P41's plate, hole and flanges and tries settings on the same line until one is made; part B is the bare plate at 30 deg.
# Scratch parts <work_dir>\probes\p41b_a.SLDPRT and p41b_b.SLDPRT, closed discarding.
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, RESTORE_STEP  # noqa: E402

A = WORK + r"\p41b_a.SLDPRT"
B = WORK + r"\p41b_b.SLDPRT"

MEMBERS = r"""
static void Plate(bool hole, bool up, bool down, string cut = "both")
{
    Par.Set("sm_t", 6.35, note: "P41b thickness"); Par.Expr("sm_r", "\"sm_t\"", note: "P41b radius"); Par.Expr("sm_k", "0.44", note: "P41b K");
    SkSketch s = Sk.Begin("Top Plane", "Plate profile");
    SkRect r = s.CenterRect(0, 0, 200, 120); s.Coincident(r.Center, s.Origin); s.Length(r.Bottom, "plate_w", 200); s.Length(r.Left, "plate_d", 120); s.Close();
    Ft.BaseFlange("Plate", "Plate profile");
    if (hole) {
    SkSketch h = Sk.Begin(Pick.FaceAt(0, 0, 30), "Hole sketch");
    SkCircle c = h.Circle(0, 0, 20); h.Coincident(c.Center, h.Origin); h.Dia(c, "hole_d", 20); h.Close();
    Ft.Cut("Hole", "Hole sketch", cut == "blind" ? Ft.Blind(6.35) : cut == "all" ? Ft.ThroughAll() : Ft.ThroughAllBoth()); }
    if (up) { Par.Set("up_h", 50, note: "P41b flange up"); Ft.EdgeFlange("Flange up", Pick.EdgeAt(100, 0, 0), "up_h"); }
    if (down) { Par.Set("down_h", 40, note: "P41b flange down"); Ft.EdgeFlange("Flange down", Pick.EdgeAt(-100, -6.35, 0), "down_h"); }
}
static void Line()
{
    SkSketch b = Sk.Begin(Pick.FaceAt(0, 0, 30), "Bend line");
    double[] a1 = b.FromModel(-60, 0, -60), a2 = b.FromModel(-60, 0, 60);
    SkLine l = b.Line(a1[0], a1[1], a2[0], a2[1]);
    b.Coincident(l.Start, b.Ref(Pick.EdgeAt(-60, 0, -60))); b.Coincident(l.End, b.Ref(Pick.EdgeAt(-60, 0, 60)));
    if (l.IsVertical) { b.Vertical(l); b.DistH(b.Origin, l.Start, "bend_x"); } else { b.Horizontal(l); b.DistV(b.Origin, l.Start, "bend_x"); }
    b.Close();
}
static bool Try(string tag, double angle, double[] fixedAt)
{
    try
    {
        Ft.SketchedBend("Bend 30", Pick.FaceAt(0, 0, 30), "Bend line", angle, fixedFace: fixedAt);
        print("P41b " + tag + ": MADE");
        return true;
    }
    catch (Exception x) { print("P41b " + tag + ": " + x.Message); return false; }
}
static string Box()
{
    object[] bs = (object[])((IPartDoc)Ctx.Model()).GetBodies2(0, true); double[] b = (double[])((IBody2)bs[0]).GetBodyBox();
    return "box (" + Math.Round(b[0] * 1000, 4) + ", " + Math.Round(b[1] * 1000, 4) + ", " + Math.Round(b[2] * 1000, 4) + ") to (" + Math.Round(b[3] * 1000, 4) + ", " + Math.Round(b[4] * 1000, 4) + ", " + Math.Round(b[5] * 1000, 4) + ")";
}
"""

def part(tag, hole, up, down):
    code = 'Plate(%s, %s, %s); Line(); bool ok = Try("%s 30 deg, fixed (0, 0, 30)", 30, new double[] { 0, 0, 30 }); print("P41b %s " + (ok ? Box() : "nothing made"));' % (
        str(hole).lower(), str(up).lower(), str(down).lower(), tag, tag)
    path = WORK + "\\p41b_%s.SLDPRT" % tag.lower()
    return [("sw_session", {"action": "new", "kind": "part"}), ("sw_session", {"action": "save_as", "path": path, "overwrite": True}),
            ("sw_exec", {"code": code, "members": MEMBERS, "render": False}), ("sw_session", {"action": "close", "name": path, "discard": True})]


BEND_THEN_HOLE = r'''
Plate(false, false, false); Line();
bool ok = Try("F bend first, then the hole", 30, new double[] { 0, 0, 30 });
if (ok)
{
    try
    {
        IFeature fp = null; for (IFeature f = (IFeature)Ctx.Model().FirstFeature(); f != null; f = (IFeature)f.GetNextFeature()) if (f.GetTypeName2() == "FlatPattern") fp = f;
        SkSketch h = Sk.Begin(Pick.FaceAt(0, 0, 30), "Hole sketch");
        SkCircle c = h.Circle(0, 0, 20); h.Coincident(c.Center, h.Origin); h.Dia(c, "hole_d", 20); h.Close();
        Ft.Cut("Hole", "Hole sketch", Ft.ThroughAllBoth()); print("P41b F hole after the bend: made, " + Box());
    }
    catch (Exception x) { print("P41b F hole after the bend: " + x.Message); }
}
'''


def part2(tag, code):
    path = WORK + "\\p41b_%s.SLDPRT" % tag.lower()
    return [("sw_session", {"action": "new", "kind": "part"}), ("sw_session", {"action": "save_as", "path": path, "overwrite": True}),
            ("sw_exec", {"code": code, "members": MEMBERS, "render": False}), ("sw_session", {"action": "close", "name": path, "discard": True})]


def cutpart(tag, cut):
    return part2(tag, 'Plate(true, false, false, "%s"); Line(); bool ok = Try("%s hole cut %s", 30, new double[] { 0, 0, 30 }); print("P41b %s " + (ok ? Box() : "nothing made"));' % (cut, tag, cut, tag))


STEPS = part2("F", BEND_THEN_HOLE) + cutpart("G", "blind") + cutpart("H", "all") + [RESTORE_STEP]
