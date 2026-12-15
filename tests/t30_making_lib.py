# Phase 11, the making kit's library, first half (docs/DESIGN.md Y1 to Y5; lib/FastTable.cs, lib/FtHole.cs, lib/Fast.cs, lib/Vendor.cs,
# lib/Asm.cs AsmComp.Cyl and FlatAt). Everything is a scratch file under <work_dir>\tests\t30, which is also the work folder of the
# server this test starts (SWMCP_WORK_DIR), so the generated fastener parts go to <work_dir>\tests\t30\fasteners and are deleted
# and made again on each run without touching the fasteners of real work; its vendor library folder is <that>\vendor_lib
# (SWMCP_VENDOR_ROOT). No vendor file is needed and nothing is downloaded.
#  1 Y3 hole kinds: a plate with one hole of each kind (clearance through and blind, countersunk, tapped blind and through, insert
#    pilot); each printed line, the diameters of the faces made against FastTable, the names on the faces, and Fast.Holes reading
#    all six back in a one-part assembly.
#  2 Y5 tables against this install's Hole Wizard: for M2 to M8 one raw HoleWizard5 call each for a clearance hole, a tapped hole
#    and a countersink with the diameters left to the Wizard (-1); the diameters it made are compared with FastTable. Asserted:
#    clearance (normal) and tap drill for every size, the countersink for M3 to M8 (ISO 10642 starts at M3).
#  3 Y4 the fastener wizard on a 5 mm plate over a 20 mm block of 6061: Fast.Holes finds the eight holes (two of them plain
#    circles of the plate's sketch); Fast.Plan states stack, engagement and standard length for a tapped hole (2 d in aluminium,
#    1 d with material "steel"), for a nut (with and without washers) and for an insert pilot (no standard length reaches: the
#    longest that fits, with a WARNING), each confirmed by the hand calculation below; two refusals; Fast.Place leaves every
#    fastener fully placed, where the hand calculation puts it, with sw_check interference none.
#  4 Y2 a plain revolved pin with no named faces, mated by Cyl and FlatAt: NOTE R28 on the mates and in sw_check health, the pin
#    fully placed where the shapes put it; the two refusals that list what the part has.
#  5 Y1 vendor parts: a scratch part with the properties PartNo, Vendor, Desc1, Desc2 and Material is copied into the vendor
#    library folder as <PN>_<text>.SLDPRT (as a downloaded file would be), found and inserted by its part number, described by
#    Vendor.Info (mass from the table's density) and by sw_inspect; a part number with no file is refused, saying where it looked.
# Needs the in-process host (sw_session load_host). Everything is closed with discard at the end.
# UNCONFIRMED before this test ran: the IModeler cylinder and cone arrays (the generated parts check their own volume), a new part
# made, saved and closed from inside a script on an assembly, component body faces as mate entities, and a blind Hole Wizard depth
# measured to the shoulder of the drill point (the plans below assume it).
import ntpath
import re
import sys

from host import work  # work_dir from tests/host.py; the folders are made on Windows only

T30 = work("tests", "t30")
VROOT = work("tests", "t30", "vendor_lib")
FAST = ntpath.join(T30, "fasteners")
KINDS = ntpath.join(T30, "t30_kinds.SLDPRT")
KINDS_ASM = ntpath.join(T30, "t30_kinds_asm.SLDASM")
WIZ = ntpath.join(T30, "t30_wizard.SLDPRT")
PLATE = ntpath.join(T30, "t30_plate.SLDPRT")
BLOCK = ntpath.join(T30, "t30_block.SLDPRT")
PIN = ntpath.join(T30, "t30_pin.SLDPRT")
ASM = ntpath.join(T30, "t30_asm.SLDASM")
SPACER_SRC = ntpath.join(T30, "t30_spacer_src.SLDPRT")
PN, PN_MISSING = "T30-0001", "T30-9999"   # made-up part numbers of a made-up vendor
VFILE = ntpath.join(VROOT, PN + "_scratch_spacer.SLDPRT")
VENDOR_ASM = ntpath.join(T30, "t30_vendor_asm.SLDASM")


def n(v):
    """A number as Ctx.N prints it: at most 4 decimals, no trailing zeros."""
    s = ("%.4f" % v).rstrip("0").rstrip(".")
    return "0" if s in ("-0", "") else s


# ---------------------------------------------------------------- the hand calculation (Y4)
# Tables, from the standards: ISO 261 pitch, ISO 4762 standard lengths, ISO 4032 nut height, ISO 7089 washer thickness.
M3_D, M3_LENGTHS = 3.0, [5, 6, 8, 10, 12, 16, 20, 25, 30]
M4_PITCH, M4_NUT_M, M4_NUT_AF, M4_WASHER_T, M4_LENGTHS = 0.7, 3.2, 7.0, 0.8, [6, 8, 10, 12, 16, 20, 25, 30, 35, 40]
PLATE_T, BLOCK_T = 5.0, 20.0                 # the plate is clamped; the block holds the thread, the nut passage and the insert
DRILL, THREAD = 12.0, 9.0                    # the tapped hole: tap drill depth and full thread
INSERT_L, PILOT = 5.7, 6.7                   # the generic M3 insert and its pilot (length + 1)


def shortest(lengths, lo, hi=None):
    """The shortest standard length from lo up (to hi), or None."""
    for x in lengths:
        if x >= lo - 1e-9 and (hi is None or x <= hi + 1e-9):
            return x
    return None


def around(lengths, x):
    """The standard lengths two either side of x, as the plan lists them."""
    i = lengths.index(x)
    return ", ".join(n(v) for v in lengths[max(0, i - 2):i + 3])


# a tapped hole in aluminium: 2 d of thread wanted; the screw may go to the end of the thread (9) and stays 0.5 off the floor (11.5)
AL_WANT = 2.0 * M3_D                                                   # 6
TAP_LIMIT = min(THREAD, DRILL - 0.5)                                   # 9
AL_L = shortest(M3_LENGTHS, PLATE_T + AL_WANT, PLATE_T + TAP_LIMIT)    # 11 to 14: 12
AL_IN = AL_L - PLATE_T                                                 # 7 goes in, all of it in thread
AL_TIP = DRILL - AL_IN                                                 # 5 off the floor
# the same hole taken as steel: 1 d
ST_WANT = 1.0 * M3_D                                                   # 3
ST_L = shortest(M3_LENGTHS, PLATE_T + ST_WANT, PLATE_T + TAP_LIMIT)    # 8 to 14: 8
ST_IN = ST_L - PLATE_T                                                 # 3
ST_TIP = DRILL - ST_IN                                                 # 9
# a nut behind the block: the nut's height and 2 pitches past the stack
NUT_STACK = PLATE_T + BLOCK_T                                          # 25
NUT_WANT = M4_NUT_M + 2 * M4_PITCH                                     # 4.6
NUT_L = shortest(M4_LENGTHS, NUT_STACK + NUT_WANT)                     # 29.6: 30
NUT_PAST = NUT_L - NUT_STACK - M4_NUT_M                                # 1.8 past the nut
# the same with a washer under the head and under the nut
W_UNDER = NUT_STACK + 2 * M4_WASHER_T                                  # 26.6
W_L = shortest(M4_LENGTHS, W_UNDER + NUT_WANT)                         # 31.2: 35
W_PAST = W_L - W_UNDER - M4_NUT_M                                      # 5.2
# an insert: its length less 0.5 wanted, and the tip stays 0.5 off the pilot's floor; no standard length lies in 10.2 to 11.2
INS_WANT = INSERT_L - 0.5                                              # 5.2
INS_LIMIT = PILOT - 0.5                                                # 6.2
assert shortest(M3_LENGTHS, PLATE_T + INS_WANT, PLATE_T + INS_LIMIT) is None
INS_L = max(x for x in M3_LENGTHS if x <= PLATE_T + INS_LIMIT)         # the longest that fits: 10
INS_IN = INS_L - PLATE_T                                               # 5, under the 5.2 wanted
INS_TIP = PILOT - INS_IN                                               # 1.7
assert (AL_L, ST_L, NUT_L, W_L, INS_L) == (12, 8, 30, 35, 10)

# ---------------------------------------------------------------- scripts
# A hole position: one point in a sketch of its own on the top face, at model (x, top, z), fixed where it is drawn. The scratch
# parts say so with allowFix; a real part locates its holes with dimensions (sw_guide recipes).
AT = r"""
Func<string, double, double, SkPoint> at = (nm, x, z) =>
{
    IFace2 top = Pick.Faces(0, 1, 0)[0];
    double y = ((double[])((ISurface)top.GetSurface()).PlaneParams)[4] * 1000;
    SkSketch h = Sk.Begin(top, nm + " position", allowFix: "t30: a scratch hole position, fixed where it is drawn");
    double[] q = h.FromModel(x, y, z);
    SkPoint p = h.Point(q[0], q[1]); h.Fix(p);
    h.Close();
    return p;
};
"""

KINDS_PLATE = r"""
SkSketch s = Sk.Begin("Top Plane", "Kinds sketch").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 84, 30); s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "kinds_w", 84); s.Length(r.Left, "kinds_d", 30);
s.Close();
Ft.Extrude("Kinds plate", "Kinds sketch", Ft.Blind(12));
"""

KIND_HOLES = [
    ('Ft.Hole("Clear through", new SkPoint[] { at("Clear through", -30, 0) }, Ft.Clear("M3"));',
     "Feature 'Clear through' [HoleWzd]: 1 clearance M3 hole (normal fit) at 1 point, diameter 3.4, through all; ",
     "Faces named: 'Clear through.axis'."),
    ('Ft.Hole("Clear blind", new SkPoint[] { at("Clear blind", -18, 0) }, Ft.Clear("M4", "close"), Ft.Blind(6));',
     "Feature 'Clear blind' [HoleWzd]: 1 clearance M4 hole (close fit) at 1 point, diameter 4.3, blind 6; ",
     "Faces named: 'Clear blind.axis'."),
    ('Ft.Hole("Flat head", new SkPoint[] { at("Flat head", -6, 0) }, Ft.Csk("M4"));',
     "Feature 'Flat head' [HoleWzd]: 1 countersunk M4 hole at 1 point, clearance 4.5, countersink 8.96 at 90 deg, through all; ",
     "Faces named: 'Flat head.axis', 'Flat head.seat'."),
    ('Ft.Hole("Thread blind", new SkPoint[] { at("Thread blind", 6, 0) }, Ft.Tap("M3", 8, 6));',
     "Feature 'Thread blind' [HoleWzd]: 1 tapped M3x0.5 hole at 1 point, tap drill 2.5, blind 8, thread 6 deep, cosmetic thread; ",
     "Faces named: 'Thread blind.axis'."),
    ('Ft.Hole("Thread through", new SkPoint[] { at("Thread through", 18, 0) }, Ft.Tap("M5"));',
     "Feature 'Thread through' [HoleWzd]: 1 tapped M5x0.8 hole at 1 point, tap drill 4.2, through all, thread through, cosmetic thread; ",
     "Faces named: 'Thread through.axis'."),
    ('Ft.Hole("Insert pilot", new SkPoint[] { at("Insert pilot", 30, 0) }, Ft.Insert("M3"));',
     "Feature 'Insert pilot' [HoleWzd]: 1 insert pilot for M3 (generic, insert 5.7 long) at 1 point, diameter 4, blind 6.7, flat bottom, "
     "lead-in 0.3 x 45 deg, wall around it 1.6 or more; ",
     "Faces named: 'Insert pilot.axis', 'Insert pilot.floor'."),
]

# The diameters of the faces each hole feature made (cylinders, and the largest circle of each cone), beside the table's value,
# and whether the names are on faces of the part.
KINDS_READ = r"""
IPartDoc pd = (IPartDoc)doc;
Func<string, string> faces = fn =>
{
    IFeature f = pd.FeatureByName(fn) as IFeature; if (f == null) return "no feature";
    List<double> cyl = new List<double>(), cone = new List<double>();
    foreach (object o in (object[])f.GetFaces())
    {
        IFace2 fc = (IFace2)o; ISurface su = (ISurface)fc.GetSurface();
        if (su.IsCylinder()) { double d = Math.Round(((double[])su.CylinderParams)[6] * 2000, 3); if (!cyl.Contains(d)) cyl.Add(d); }
        else if (su.IsCone())
        {
            double m = 0;
            foreach (object e in (object[])fc.GetEdges()) { ICurve cv = (ICurve)((IEdge)e).GetCurve(); if (cv.IsCircle()) m = Math.Max(m, Math.Round(((double[])cv.CircleParams)[6] * 2000, 3)); }
            if (!cone.Contains(m)) cone.Add(m);
        }
    }
    cyl.Sort(); cone.Sort();
    return "cyl " + string.Join(" ", cyl.Select(v => Ctx.N(v)).ToArray()) + (cone.Count > 0 ? ", cone " + string.Join(" ", cone.Select(v => Ctx.N(v)).ToArray()) : "");
};
Func<string, string> named = nm => pd.GetEntityByName(nm, 2) != null ? "yes" : "no";
FastInsert row = FastTable.Insert("M3");
print("T30 kinds Clear through: " + faces("Clear through") + "; table " + Ctx.N(FastTable.Clearance("M3", "normal")) + "; axis " + named("Clear through.axis"));
print("T30 kinds Clear blind: " + faces("Clear blind") + "; table " + Ctx.N(FastTable.Clearance("M4", "close")) + "; axis " + named("Clear blind.axis"));
print("T30 kinds Flat head: " + faces("Flat head") + "; table " + Ctx.N(FastTable.Clearance("M4", "normal")) + " " + Ctx.N(FastTable.Csk("M4")[0]) + "; axis " + named("Flat head.axis") + ", seat " + named("Flat head.seat"));
print("T30 kinds Thread blind: " + faces("Thread blind") + "; table " + Ctx.N(FastTable.TapDrill("M3")) + "; axis " + named("Thread blind.axis"));
print("T30 kinds Thread through: " + faces("Thread through") + "; table " + Ctx.N(FastTable.TapDrill("M5")) + "; axis " + named("Thread through.axis"));
print("T30 kinds Insert pilot: " + faces("Insert pilot") + "; table " + Ctx.N(row.Pilot) + " " + Ctx.N(row.Pilot + 2 * row.Lead) + "; axis " + named("Insert pilot.axis") + ", floor " + named("Insert pilot.floor"));
"""

KINDS_HOLES = r"""
Asm.Insert(@"__KINDS__", "Kinds");
Fast.Holes();
"""

WIZ_PLATE = r"""
SkSketch s = Sk.Begin("Top Plane", "Wizard sketch").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 160, 60); s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "wiz_w", 160); s.Length(r.Left, "wiz_d", 60);
s.Close();
Ft.Extrude("Wizard plate", "Wizard sketch", Ft.Blind(25));
"""

# Raw HoleWizard5 (27 arguments, PROBES P82 and P83) with the diameter and every value at -1, so the Wizard uses its own table:
# clearance 2 / 144 blind 6, tapped 4 / 147 blind 20 (deeper than the 2 d thread it defaults to), countersink 1 / 140 through all.
WIZ_COMPARE = r"""
IFace2 top = Pick.Faces(0, 1, 0)[0];
double y = ((double[])((ISurface)top.GetSurface()).PlaneParams)[4] * 1000;
string[] sizes = FastTable.Metric; double[] rows = { -18, 0, 18 };
SkSketch h = Sk.Begin(top, "Wizard positions", allowFix: "t30: scratch hole positions, fixed where they are drawn");
SkPoint[,] pt = new SkPoint[sizes.Length, 3];
for (int i = 0; i < sizes.Length; i++)
    for (int k = 0; k < 3; k++) { double[] q = h.FromModel(-60 + 20 * i, y, rows[k]); pt[i, k] = h.Point(q[0], q[1]); h.Fix(pt[i, k]); }
h.Close();
Func<string, SkPoint, int, int, string, int, double, double[]> wiz = (nm, p, type, ft, size, end, depth) =>
{
    double[] got = { double.NaN, double.NaN };   // the smallest cylinder and the largest cone circle the feature made, mm
    doc.ClearSelection2(true);
    if (!p.P.Select4(true, null)) return got;
    IFeature f = null;
    try { f = doc.FeatureManager.HoleWizard5(type, 8, ft, size, (short)end, -1, depth / 1000.0, 0, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, "", false, true, true, false, false, false) as IFeature; }
    catch (Exception) { }
    doc.ClearSelection2(true);
    if (f == null) return got;
    try { f.Name = nm; } catch (Exception) { }
    foreach (object o in (object[])f.GetFaces())
    {
        IFace2 fc = (IFace2)o; ISurface su = (ISurface)fc.GetSurface();
        if (su.IsCylinder()) { double d = ((double[])su.CylinderParams)[6] * 2000; if (double.IsNaN(got[0]) || d < got[0]) got[0] = d; }
        else if (su.IsCone())
            foreach (object e in (object[])fc.GetEdges())
            {
                ICurve cv = (ICurve)((IEdge)e).GetCurve(); if (!cv.IsCircle()) continue;
                double c = ((double[])cv.CircleParams)[6] * 2000; if (double.IsNaN(got[1]) || c > got[1]) got[1] = c;
            }
    }
    return got;
};
Func<double, double, string> cmp = (got, want) => double.IsNaN(got) ? "none (table " + Ctx.N(want) + ")" : Math.Abs(got - want) < 0.0011 ? Ctx.N(got) + " = table" : Ctx.N(got) + " (table " + Ctx.N(want) + ")";
for (int i = 0; i < sizes.Length; i++)
{
    string sz = sizes[i];
    double[] cl = wiz("Wizard clearance " + sz, pt[i, 0], 2, 144, sz, 0, 6);
    double[] tp = wiz("Wizard thread " + sz, pt[i, 1], 4, 147, FastTable.Thread(sz), 0, 20);
    if (double.IsNaN(tp[0])) tp = wiz("Wizard thread " + sz, pt[i, 1], 4, 147, sz, 0, 20);
    double[] cs = wiz("Wizard countersink " + sz, pt[i, 2], 1, 140, sz, 1, 10);
    print("T30 wizard " + sz + ": clearance " + cmp(cl[0], FastTable.Clearance(sz, "normal")) + ", tap drill " + cmp(tp[0], FastTable.TapDrill(sz)) +
        ", countersink " + cmp(cs[1], FastTable.Csk(sz)[0]) + ", under it " + cmp(cs[0], FastTable.Clearance(sz, "normal")));
}
"""

# The plate: 50 x 30 x 5 on the Top Plane (y 0 to 5), two plain circles in its sketch (6.2 at the origin for the pin, 5.5 at x 20:
# an M5 clearance by its diameter only), and three Hole Wizard clearance holes.
PLATE_BUILD = r"""
SkSketch s = Sk.Begin("Top Plane", "Plate sketch").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 50, 30); s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "plate_w", 50); s.Length(r.Left, "plate_d", 30);
SkCircle c = s.Circle(0, 0, 6.2); s.Coincident(c.Center, s.Origin); s.Dia(c, "pin_hole_d", 6.2);
SkCircle g = s.Circle(20, 0, 5.5); s.Horizontal(s.Origin, g.Center); s.DistH(s.Origin, g.Center, "spare_x", 20); s.Dia(g, "spare_d", 5.5);
s.Close();
Ft.Extrude("Plate", "Plate sketch", Ft.Blind(5));
"""
PLATE_HOLES = AT + r"""
Ft.Hole("Mount hole", new SkPoint[] { at("Mount hole", -12, 0) }, Ft.Clear("M3"));
Ft.Hole("Nut hole", new SkPoint[] { at("Nut hole", 12, 0) }, Ft.Clear("M4"));
Ft.Hole("Insert hole", new SkPoint[] { at("Insert hole", 0, -9) }, Ft.Clear("M3"));
"""

# The block: 50 x 30 x 20 under the Top Plane (y -20 to 0), 6061 from the SOLIDWORKS library, with the thread, the passage for
# the screw that takes a nut, and an insert pilot, each under its hole of the plate.
BLOCK_BUILD = r"""
SkSketch s = Sk.Begin("Top Plane", "Block sketch").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 50, 30); s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "block_w", 50); s.Length(r.Left, "block_d", 30);
s.Close();
Ft.Extrude("Block", "Block sketch", Ft.Blind(20), reverse: true);
((IPartDoc)doc).SetMaterialPropertyName2("", "SOLIDWORKS Materials", "6061 Alloy");
string db; print("T30 block material: " + ((IPartDoc)doc).GetMaterialPropertyName2("", out db));
double[] box = (double[])((IPartDoc)doc).GetPartBox(true);
print("T30 block y: " + Ctx.N(box[1] * 1000) + " to " + Ctx.N(box[4] * 1000));
"""
BLOCK_HOLES = AT + r"""
Ft.Hole("Thread", new SkPoint[] { at("Thread", -12, 0) }, Ft.Tap("M3", 12, 9));
Ft.Hole("Nut passage", new SkPoint[] { at("Nut passage", 12, 0) }, Ft.Clear("M4"));
Ft.Hole("Insert pilot", new SkPoint[] { at("Insert pilot", 0, -9) }, Ft.Insert("M3"));
"""

# The pin: revolved about the Y axis, a 6 x 4 shank (y 0 to 4) under a 10 x 3 head (y 4 to 7). No face is named.
PIN_BUILD = r"""
Ft.Axis("Pin axis", "Front Plane", "Right Plane");
SkSketch p = Sk.Begin("Front Plane", "Pin profile").For(Sk.Use.Boss);
SkPath l = p.Polyline(true, 0, 0, 3, 0, 3, 4, 5, 4, 5, 7, 0, 7);
p.Coincident(l.First, p.Origin);
p.Length(l.Lines[0], "shank_r", 3); p.Length(l.Lines[1], "shank_h", 4);
p.Length(l.Lines[4], "head_r", 5); p.Length(l.Lines[5], "pin_h", 7);
p.Close();
Ft.Revolve("Pin", "Pin profile", "Pin axis");
"""

ASM_BUILD = r"""
AsmComp block = Asm.Insert(@"__BLOCK__", "Block");
AsmComp plate = Asm.Insert(@"__PLATE__", "Plate", 0, 10, 0);
Asm.Coincident("Plate on block centre X", plate.Plane("Right Plane"), block.Plane("Right Plane"));
Asm.Coincident("Plate on block centre Z", plate.Plane("Front Plane"), block.Plane("Front Plane"));
Asm.Coincident("Plate on block", plate.Plane("Top Plane"), block.Plane("Top Plane"));
"""

HOLES = r"""
List<FastHole> hs = Fast.Holes();
print("T30 holes: " + hs.Count);
"""

PLANS = r"""
FastHole mount = Fast.Hole("Plate", "Mount hole"), nutHole = Fast.Hole("Plate", "Nut hole"), insHole = Fast.Hole("Plate", "Insert hole");
Func<string, FastPlan, string> said = (tag, q) => "T30 plan " + tag + ": " + q.Screw + "; end " + q.End + ", length " + Ctx.N(q.Length) + ", stack " + Ctx.N(q.Stack) +
    ", engagement " + Ctx.N(q.Engagement) + ", wanted " + Ctx.N(q.Wanted) + ", tip " + Ctx.N(q.Tip) + ", past " + Ctx.N(q.Protrusion) + ", material " + q.Material + " (" + q.MaterialClass + "), holes " + q.Holes.Count + ", warnings " + q.Warnings.Count;
print(said("aluminium", Fast.Plan(mount)));
print(said("steel", Fast.Plan(mount, material: "steel")));
print(said("nut", Fast.Plan(nutHole)));
print(said("washers", Fast.Plan(nutHole, washer: true)));
print(said("insert", Fast.Plan(insHole)));
try { Fast.Plan(mount, end: "nut"); print("a nut was planned on a tapped hole"); } catch (__ScriptFail e) { print("wrong end: " + e.Message); }
try { Fast.Plan(mount, head: "csk"); print("a flat head was planned in a plain hole"); } catch (__ScriptFail e) { print("wrong head: " + e.Message); }
"""

PLACE_TAP = r"""
List<AsmComp> a = Fast.Place(Fast.Plan(Fast.Hole("Plate", "Mount hole")));
print("T30 placed: " + string.Join(" | ", a.Select(c => c.Name).ToArray()));
double[] xf = AsmRead.Xf(a[0].Component);
print("T30 screw axis: " + Ctx.N(xf[6]) + " " + Ctx.N(xf[7]) + " " + Ctx.N(xf[8]));
"""

PLACE_NUT = r"""
List<AsmComp> b = Fast.Place(Fast.Plan(Fast.Hole("Plate", "Nut hole"), washer: true));
print("T30 placed: " + string.Join(" | ", b.Select(c => c.Name).ToArray()));
"""

# After placing: the washers' and the nut's bores are not read as holes, and the same plan comes out again.
AFTER = r"""
List<FastHole> hs = Fast.Holes();
print("T30 holes after placing: " + hs.Count);
FastPlan again = Fast.Plan(Fast.Hole("Plate", "Nut hole"), washer: true);
print("T30 planned again: " + again.Screw + ", holes " + again.Holes.Count);
"""

PIN_MATES = r"""
AsmComp plate = Asm.Comp("Plate"), pin = Asm.Insert(@"__PIN__", "Pin", 0, 30, 0);
Asm.Coincident("Pin head on plate", pin.FlatAt("-Y", "+"), plate.FlatAt("+Y"), flip: true);
Asm.Concentric("Pin in hole", pin.Cyl(6), plate.Cyl(6.2));
Asm.Parallel("Pin square", pin.Plane("Front Plane"), plate.Plane("Front Plane"));
try { pin.Cyl(7); print("a 7 mm cylinder was found on the pin"); } catch (__ScriptFail e) { print("no cyl: " + e.Message); }
try { pin.FlatAt("+X"); print("a face facing +X was found on the pin"); } catch (__ScriptFail e) { print("no flat: " + e.Message); }
Asm.Close();
"""

PLACE_INSERT = r"""
List<AsmComp> c = Fast.Place(Fast.Plan(Fast.Hole("Plate", "Insert hole")));
print("T30 placed: " + string.Join(" | ", c.Select(x => x.Name).ToArray()));
Asm.Close();
"""

# The other generated parts, made on their own (the screw heads that need a cone).
MAKE_MORE = r"""
foreach (string hd in new string[] { "button", "csk" })
{
    try { print("T30 made: " + Path.GetFileName(Fast.MakeScrew("M4", hd, 16))); }
    catch (__ScriptFail e) { print("T30 not made (" + hd + "): " + e.Message); }
}
print("T30 active after making: " + ((IModelDoc2)app.ActiveDoc).GetTitle());
"""

# A scratch "vendor" part: an 8 x 6 spacer that says who made it in its file properties, as a vendor's file does (PROBES P81).
SPACER_BUILD = r"""
SkSketch s = Sk.Begin("Top Plane", "Spacer sketch").For(Sk.Use.Boss);
SkCircle c = s.Circle(0, 0, 8); s.Coincident(c.Center, s.Origin); s.Dia(c, "spacer_d", 8);
s.Close();
Ft.Extrude("Spacer", "Spacer sketch", Ft.Blind(6));
ICustomPropertyManager pm = doc.Extension.get_CustomPropertyManager("");
pm.Add3("PartNo", 30, "__PN__", 1); pm.Add3("Vendor", 30, "Test Vendor", 1); pm.Add3("Material", 30, "18-8 Stainless Steel", 1);
pm.Add3("Desc1", 30, "Scratch spacer", 1); pm.Add3("Desc2", 30, "8 mm OD, 6 mm Long", 1);
print("T30 vendor properties written: " + Vendor.Read(doc));
"""

VENDOR = r"""
print("T30 vendor root: " + Vendor.Root);
AsmComp sp = Asm.InsertVendor("__PN__", "Spacer");
VendorInfo v = Vendor.Info(sp);
print("T30 vendor info: " + v.PartNo + " | " + v.Vendor + " | " + v.Desc1 + " | " + v.Material + " | " + Ctx.N(v.Density) + " | vendor file " + Vendor.IsVendorFile(sp.Path) + " | vendor doc " + Vendor.IsVendorDoc(sp.Component.GetModelDoc2() as IModelDoc2));
try { Asm.InsertVendor("__MISSING__", "Missing part", 30, 0, 0); print("a part with no file was inserted"); } catch (__ScriptFail e) { print("missing: " + e.Message); }
AsmRef side = sp.Cyl(8), top = sp.FlatAt("+Y");
print("T30 vendor faces found by shape: " + (side != null && top != null));
"""


def code(s):
    return (s.replace("__KINDS__", KINDS).replace("__PLATE__", PLATE).replace("__BLOCK__", BLOCK).replace("__PIN__", PIN)
            .replace("__PN__", PN).replace("__MISSING__", PN_MISSING))


def part(path, *scripts):
    """A new part built by the scripts (each sw_exec step may be followed by expectations), saved at path and closed."""
    steps = [("sw_session", {"action": "new", "kind": "part"})]
    for s in scripts:
        steps += s if isinstance(s, list) else [("sw_exec", {"code": s, "render": False}), ("expect_error", False)]
    return steps + [("sw_session", {"action": "save_as", "path": path, "overwrite": True}), ("expect_error", False),
                    ("sw_session", {"action": "close", "name": path, "discard": True})]


def hole_re(text):
    """A Fast.Holes line of a through hole with nothing at either end: either end is its mouth (SOLIDWORKS' choice of axis)."""
    return re.escape(text).replace("YY", "(0|5|12|-20)").replace("DIR", "[+-]Y")


SCREW3, SCREW4, SCREWI = "Screw Plate Mount hole", "Screw Plate Nut hole", "Screw Plate Insert hole"

STEPS = [
    # generated fasteners of an earlier run, in this test's own work folder
    ("run", {"argv": [sys.executable, "-c", "import glob, os, sys; [os.remove(f) for f in glob.glob(os.path.join(sys.argv[1], '*.SLDPRT'))]", FAST],
             "timeout_s": 30}),
    ("expect_error", False),
    ("server", "t30", {"env": {"SWMCP_WORK_DIR": T30, "SWMCP_VENDOR_ROOT": VROOT}}),
    ("sw_status", {}),
    ("expect", ", work " + T30 + " (from "),
    ("expect", "vendor parts " + VROOT),
    ("sw_session", {"action": "load_host"}),
]

# ---------------------------------------------------------------- 1 Y3: one hole of each kind
kinds = [KINDS_PLATE]
for call, line, names in KIND_HOLES:
    kinds.append([("sw_exec", {"code": AT + call, "render": False}), ("expect_error", False), ("expect", line), ("expect", names)])
kinds.append([
    ("sw_exec", {"code": KINDS_READ, "render": False}),
    ("expect_error", False),
    ("expect", "T30 kinds Clear through: cyl 3.4; table 3.4; axis yes"),
    ("expect_re", r"T30 kinds Clear blind: cyl 4\.3(, cone 4\.3)?; table 4\.3; axis yes"),      # the cone is the drill point
    ("expect", "T30 kinds Flat head: cyl 4.5, cone 8.96; table 4.5 8.96; axis yes, seat yes"),
    ("expect_re", r"T30 kinds Thread blind: cyl 2\.5(, cone 2\.5)?; table 2\.5; axis yes"),
    ("expect", "T30 kinds Thread through: cyl 4.2; table 4.2; axis yes"),
    ("expect", "T30 kinds Insert pilot: cyl 4, cone 4.6; table 4 4.6; axis yes, floor yes"),    # the cone is the lead-in
])
STEPS += part(KINDS, *kinds)
STEPS += [
    ("sw_session", {"action": "new", "kind": "assembly"}),
    ("sw_session", {"action": "save_as", "path": KINDS_ASM, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": code(KINDS_HOLES), "render": False}),
    ("expect_error", False),
    ("expect", "Holes in t30_kinds_asm.SLDASM: 6"),
    ("expect", "Kinds 'Clear blind': clearance M4 (close fit), dia 4.3, blind 6; at (-18, 12, 0) along -Y; faces 'Clear blind.axis'"),
    ("expect_re", hole_re("Kinds 'Clear through': clearance M3 (normal fit), dia 3.4, through 12; at (-30, YY, 0) along DIR; faces 'Clear through.axis'")),
    ("expect", "Kinds 'Flat head': countersunk M4, dia 4.5, countersink 8.96 at 90 deg, through 12; at (-6, 12, 0) along -Y; faces 'Flat head.axis', 'Flat head.seat'"),
    ("expect", "Kinds 'Insert pilot': insert pilot M3, dia 4, lead-in to 4.6, blind 6.7, flat bottom, insert 5.7 long; at (30, 12, 0) along -Y; "
               "faces 'Insert pilot.axis', 'Insert pilot.floor'"),
    ("expect", "Kinds 'Thread blind': tapped M3x0.5, dia 2.5, blind 8, thread 6 deep; at (6, 12, 0) along -Y; faces 'Thread blind.axis'"),
    ("expect_re", hole_re("Kinds 'Thread through': tapped M5x0.8, dia 4.2, through 12, thread through; at (18, YY, 0) along DIR; faces 'Thread through.axis'")),
    ("sw_session", {"action": "close", "name": KINDS_ASM, "discard": True}),
]

# ---------------------------------------------------------------- 2 Y5: the tables against this install's Hole Wizard
STEPS += part(WIZ, WIZ_PLATE, [
    ("sw_exec", {"code": WIZ_COMPARE, "render": False, "timeout_s": 300}),
    ("expect_error", False),
    ("expect", "T30 wizard M2: clearance 2.4 = table, tap drill 1.6 = table, countersink "),
    ("expect", "T30 wizard M2.5: clearance 2.9 = table, tap drill 2.05 = table, countersink "),
    ("expect", "T30 wizard M3: clearance 3.4 = table, tap drill 2.5 = table, countersink 6.72 = table, under it 3.4 = table"),
    ("expect", "T30 wizard M4: clearance 4.5 = table, tap drill 3.3 = table, countersink 8.96 = table, under it 4.5 = table"),
    ("expect", "T30 wizard M5: clearance 5.5 = table, tap drill 4.2 = table, countersink 11.2 = table, under it 5.5 = table"),
    ("expect", "T30 wizard M6: clearance 6.6 = table, tap drill 5 = table, countersink 13.44 = table, under it 6.6 = table"),
    ("expect", "T30 wizard M8: clearance 9 = table, tap drill 6.8 = table, countersink 17.92 = table, under it 9 = table"),
])

# ---------------------------------------------------------------- 3 Y4: the parts and the assembly
STEPS += part(PLATE, PLATE_BUILD, [
    ("sw_exec", {"code": PLATE_HOLES, "render": False}),
    ("expect_error", False),
    ("expect", "Feature 'Mount hole' [HoleWzd]: 1 clearance M3 hole (normal fit) at 1 point, diameter 3.4, through all; "),
    ("expect", "Feature 'Nut hole' [HoleWzd]: 1 clearance M4 hole (normal fit) at 1 point, diameter 4.5, through all; "),
    ("expect", "Faces named: 'Insert hole.axis'."),
])
STEPS += part(BLOCK, [
    ("sw_exec", {"code": BLOCK_BUILD, "render": False}),
    ("expect_error", False),
    ("expect", "T30 block material: 6061 Alloy"),
    ("expect", "T30 block y: -20 to 0"),
], [
    ("sw_exec", {"code": BLOCK_HOLES, "render": False}),
    ("expect_error", False),
    ("expect", "Feature 'Thread' [HoleWzd]: 1 tapped M3x0.5 hole at 1 point, tap drill 2.5, blind 12, thread 9 deep, cosmetic thread; "),
    ("expect", "Feature 'Nut passage' [HoleWzd]: 1 clearance M4 hole (normal fit) at 1 point, diameter 4.5, through all; "),
    ("expect", "Feature 'Insert pilot' [HoleWzd]: 1 insert pilot for M3 (generic, insert 5.7 long) at 1 point, diameter 4, blind 6.7, flat bottom, "),
])
STEPS += part(PIN, PIN_BUILD)

STEPS += [
    ("sw_session", {"action": "new", "kind": "assembly"}),
    ("sw_session", {"action": "save_as", "path": ASM, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": code(ASM_BUILD), "render": False}),
    ("expect_error", False),
    ("expect", "Component 'Block': t30_block.SLDPRT, the first in the assembly, so it is fixed at the origin"),
    ("expect", "Mate 'Plate on block': coincident, Plate Top Plane to Block Top Plane. Plate is fully placed."),

    # Fast.Holes: every hole of both parts, in assembly coordinates
    ("sw_exec", {"code": HOLES, "render": False}),
    ("expect_error", False),
    ("expect", "Holes in t30_asm.SLDASM: 8"),
    ("expect", "T30 holes: 8"),
    ("expect", "Block 'Insert pilot': insert pilot M3, dia 4, lead-in to 4.6, blind 6.7, flat bottom, insert 5.7 long; at (0, 0, -9) along -Y; "
               "faces 'Insert pilot.axis', 'Insert pilot.floor'"),
    ("expect_re", hole_re("Block 'Nut passage': clearance M4 (normal fit), dia 4.5, through 20; at (12, YY, 0) along DIR; faces 'Nut passage.axis'")),
    ("expect", "Block 'Thread': tapped M3x0.5, dia 2.5, blind 12, thread 9 deep; at (-12, 0, 0) along -Y; faces 'Thread.axis'"),
    ("expect_re", hole_re("Plate 'Insert hole': clearance M3 (normal fit), dia 3.4, through 5; at (0, YY, -9) along DIR; faces 'Insert hole.axis'")),
    ("expect_re", hole_re("Plate 'Mount hole': clearance M3 (normal fit), dia 3.4, through 5; at (-12, YY, 0) along DIR; faces 'Mount hole.axis'")),
    ("expect_re", hole_re("Plate 'Nut hole': clearance M4 (normal fit), dia 4.5, through 5; at (12, YY, 0) along DIR; faces 'Nut hole.axis'")),
    ("expect_re", r"Plate 'Plate'( \(2\))?: plain \(no screw size read\), dia 6\.2, through 5; at \(0, (0|5), 0\) along [+-]Y; no named faces"),
    ("expect_re", r"Plate 'Plate'( \(2\))?: clearance M5 \(normal fit, by its diameter\), dia 5\.5, through 5; at \(20, (0|5), 0\) along [+-]Y; no named faces"),

    # Fast.Plan against the hand calculation at the top of this file
    ("sw_exec", {"code": PLANS, "render": False}),
    ("expect_error", False),
    # a tapped hole in aluminium
    ("expect", "Fastener plan: shcs M3x0.5 x %s (%s mm), head on Plate 'Mount hole' (clearance M3 (normal fit), dia 3.4), into the tapped hole "
               "Block 'Thread' (M3x0.5, thread %s deep, hole %s deep), pointing -Y." % (n(AL_L), n(AL_L), n(THREAD), n(DRILL))),
    ("expect", "  stack %s mm: Plate %s" % (n(PLATE_T), n(PLATE_T))),
    ("expect", "  engagement: 2 d in aluminium = %s mm wanted; %s - %s = %s mm goes in, %s mm of it in thread, the tip %s mm off the floor."
               % (n(AL_WANT), n(AL_L), n(PLATE_T), n(AL_IN), n(AL_IN), n(AL_TIP))),
    ("expect", "  length %s mm: the shortest standard length that does it (%s are standard)." % (n(AL_L), around(M3_LENGTHS, AL_L))),
    ("expect", "  Fast.Place(plan) puts it in; a vendor's part in place of a generated one: plan.ScrewPn = \"<part number>\" first."),
    ("expect", "T30 plan aluminium: shcs M3x0.5 x %s; end tap, length %s, stack %s, engagement %s, wanted %s, tip %s, past NaN, material 6061 Alloy (aluminium), holes 2, warnings 0"
               % (n(AL_L), n(AL_L), n(PLATE_T), n(AL_IN), n(AL_WANT), n(AL_TIP))),
    # the same hole taken as steel
    ("expect", "  engagement: 1 d in steel = %s mm wanted; %s - %s = %s mm goes in, %s mm of it in thread, the tip %s mm off the floor."
               % (n(ST_WANT), n(ST_L), n(PLATE_T), n(ST_IN), n(ST_IN), n(ST_TIP))),
    ("expect", "  length %s mm: the shortest standard length that does it (%s are standard)." % (n(ST_L), around(M3_LENGTHS, ST_L))),
    ("expect", "T30 plan steel: shcs M3x0.5 x %s; end tap, length %s, stack %s, engagement %s, wanted %s, tip %s, past NaN, material steel (steel), holes 2, warnings 0"
               % (n(ST_L), n(ST_L), n(PLATE_T), n(ST_IN), n(ST_WANT), n(ST_TIP))),
    # a nut behind the block
    ("expect", "Fastener plan: shcs M4x0.7 x %s (%s mm), head on Plate 'Nut hole' (clearance M4 (normal fit), dia 4.5), into a nut on the far side of "
               "Block 'Nut passage' (height %s, %s across flats), pointing -Y." % (n(NUT_L), n(NUT_L), n(M4_NUT_M), n(M4_NUT_AF))),
    ("expect", "  stack %s mm: Plate %s + Block %s" % (n(NUT_STACK), n(PLATE_T), n(BLOCK_T))),
    ("expect", "  engagement: the nut's height %s + 2 pitches %s = %s mm past the stack; the tip stands %s mm past the nut."
               % (n(M4_NUT_M), n(2 * M4_PITCH), n(NUT_WANT), n(NUT_PAST))),
    ("expect", "  length %s mm: the shortest standard length that does it (%s are standard)." % (n(NUT_L), around(M4_LENGTHS, NUT_L))),
    ("expect", "  Fast.Place(plan) puts it in with the nut; "),
    ("expect", "T30 plan nut: shcs M4x0.7 x %s; end nut, length %s, stack %s, engagement %s, wanted %s, tip NaN, past %s, material  (), holes 2, warnings 0"
               % (n(NUT_L), n(NUT_L), n(NUT_STACK), n(M4_NUT_M), n(NUT_WANT), n(NUT_PAST))),
    # the same with washers
    ("expect", "  stack %s mm: Plate %s + Block %s; washer %s under the head and under the nut, so %s mm under the head"
               % (n(NUT_STACK), n(PLATE_T), n(BLOCK_T), n(M4_WASHER_T), n(W_UNDER))),
    ("expect", "  engagement: the nut's height %s + 2 pitches %s = %s mm past the stack; the tip stands %s mm past the nut."
               % (n(M4_NUT_M), n(2 * M4_PITCH), n(NUT_WANT), n(W_PAST))),
    ("expect", "  length %s mm: the shortest standard length that does it (%s are standard)." % (n(W_L), around(M4_LENGTHS, W_L))),
    ("expect", "  Fast.Place(plan) puts it in with the washers and the nut; "),
    ("expect", "T30 plan washers: shcs M4x0.7 x %s; end nut, length %s, stack %s, " % (n(W_L), n(W_L), n(NUT_STACK))),
    # an insert: no standard length reaches, the longest that fits, with a warning
    ("expect", "Fastener plan: shcs M3x0.5 x %s (%s mm), head on Plate 'Insert hole' (clearance M3 (normal fit), dia 3.4), into the insert in "
               "Block 'Insert pilot' (M3, %s long, pilot %s deep), pointing -Y." % (n(INS_L), n(INS_L), n(INSERT_L), n(PILOT))),
    ("expect", "  engagement: the insert's length %s - 0.5 = %s mm wanted; %s - %s = %s mm goes in, %s mm of it in thread, the tip %s mm off the floor."
               % (n(INSERT_L), n(INS_WANT), n(INS_L), n(PLATE_T), n(INS_IN), n(INS_IN), n(INS_TIP))),
    ("expect", "  length %s mm: the longest standard length that fits, short of the engagement wanted (%s are standard)." % (n(INS_L), around(M3_LENGTHS, INS_L))),
    ("expect", "  WARNING: the engagement is %s mm, under the %s mm wanted (the insert's length %s - 0.5 = %s mm): the next standard length would come "
               "within 0.5 mm of the pilot's floor (%s deep). A deeper pilot or a thinner stack would give it."
               % (n(INS_IN), n(INS_WANT), n(INSERT_L), n(INS_WANT), n(PILOT))),
    ("expect", "  Fast.Place(plan) puts it in with the insert; "),
    ("expect", "T30 plan insert: shcs M3x0.5 x %s; end insert, length %s, stack %s, engagement %s, wanted %s, tip %s, past NaN, material  (), holes 2, warnings 1"
               % (n(INS_L), n(INS_L), n(PLATE_T), n(INS_IN), n(INS_WANT), n(INS_TIP))),
    # refusals
    ("expect", "wrong end: Fast.Plan: end \"nut\" was asked, and the axis ends in Block 'Thread' (tapped M3x0.5, blind), which takes the screw in its thread"),
    ("expect", "wrong head: Fast.Plan: a countersunk screw needs a countersunk hole, and Plate 'Mount hole' is clearance M3 (normal fit) with none: "
               "make it with Ft.Csk(\"M3\"), or take head: \"shcs\""),

    # Fast.Place: the screw into the thread
    ("sw_exec", {"code": PLACE_TAP, "render": False, "timeout_s": 300}),
    ("expect_error", False),
    ("expect", "Made shcs_M3x%s.SLDPRT in %s: Socket head cap screw M3x0.5 x %s mm (simplified: no thread, root diameter 2.387 over the threaded length), material AISI 304; "
               % (n(AL_L), FAST, n(AL_L))),
    ("expect", "Mate '%s seat': coincident, %s face 'seat' to Plate planar face the face around hole 'Mount hole' (found by shape)." % (SCREW3, SCREW3)),
    ("expect", "Mate '%s axis': concentric, %s face 'shank' to Plate face 'Mount hole.axis'." % (SCREW3, SCREW3)),
    ("expect_re", r"Mate '%s turn': parallel, %s (Top|Right) Plane to Plate (Front|Right) Plane\. %s is fully placed" % (SCREW3, SCREW3, SCREW3)),
    ("expect", "Fastener '%s': shcs M3x0.5 x %s (shcs_M3x%s.SLDPRT, generated) through Plate 'Mount hole' -> Block 'Thread'; '%s' fully placed. "
               "Check it: sw_check interference." % (SCREW3, n(AL_L), n(AL_L), SCREW3)),
    ("expect", "T30 placed: " + SCREW3),
    ("expect", "T30 screw axis: 0 1 0"),                    # the part's Z, its head end, points up out of the plate
    ("expect_not", "FASTENER NOTE"),

    # the screw with two washers and a nut
    ("sw_exec", {"code": PLACE_NUT, "render": False, "timeout_s": 300}),
    ("expect_error", False),
    ("expect", "Made shcs_M4x%s.SLDPRT in " % n(W_L)),
    ("expect", "Made washer_M4.SLDPRT in "),
    ("expect", "Made nut_M4.SLDPRT in "),
    ("expect", "Fastener '%s': shcs M4x0.7 x %s (shcs_M4x%s.SLDPRT, generated) through Plate 'Nut hole' -> Block 'Nut passage', nut nut_M4.SLDPRT, "
               "washer washer_M4.SLDPRT; '%s' fully placed, '%s washer' fully placed, '%s nut washer' fully placed, '%s nut' fully placed. "
               "Check it: sw_check interference." % (SCREW4, n(W_L), n(W_L), SCREW4, SCREW4, SCREW4, SCREW4)),
    ("expect", "T30 placed: %s | %s washer | %s nut washer | %s nut" % (SCREW4, SCREW4, SCREW4, SCREW4)),
    ("expect_not", "FASTENER NOTE"),

    # where the hand calculation puts them: head seats on the plate (y 5) or on its washer (5.8); behind the block (y -20) the washer, then the nut
    ("sw_inspect", {"sections": ["components"]}),
    ("expect", "%s: shcs_M3x%s.SLDPRT, floating, fully placed, origin at (-12, %s, 0) mm" % (SCREW3, n(AL_L), n(PLATE_T))),
    ("expect", "%s washer: washer_M4.SLDPRT, floating, fully placed, origin at (12, %s, 0) mm" % (SCREW4, n(PLATE_T))),
    ("expect", "%s: shcs_M4x%s.SLDPRT, floating, fully placed, origin at (12, %s, 0) mm" % (SCREW4, n(W_L), n(PLATE_T + M4_WASHER_T))),
    ("expect", "%s nut washer: washer_M4.SLDPRT, floating, fully placed, origin at (12, %s, 0) mm" % (SCREW4, n(-BLOCK_T))),
    ("expect", "%s nut: nut_M4.SLDPRT, floating, fully placed, origin at (12, %s, 0) mm" % (SCREW4, n(-BLOCK_T - M4_WASHER_T))),
    ("sw_check", {"action": "interference", "timeout_s": 300}),
    ("expect_error", False),
    ("expect", "INTERFERENCE: none (7 components)"),

    # the placed washers and nut are not holes, and the plan is the same again
    ("sw_exec", {"code": AFTER, "render": False}),
    ("expect_error", False),
    ("expect", "T30 holes after placing: 8"),
    ("expect", "T30 planned again: shcs M4x0.7 x %s, holes 2" % n(W_L)),

    # ------------------------------------------------------------ 4 Y2: a pin with no named faces, mated by its shape
    ("sw_exec", {"code": code(PIN_MATES), "render": False}),
    ("expect_error", False),
    ("expect", "Mate 'Pin head on plate': coincident, Pin planar face FlatAt('-Y', '+') (found by shape) to Plate planar face FlatAt('+Y') (found by shape)."),
    ("expect", "NOTE R28: both faces were found by shape (a part with no named faces); the mate records how."),
    ("expect", "Mate 'Pin in hole': concentric, Pin cylindrical face Cyl(6) (found by shape) to Plate cylindrical face Cyl(6.2) (found by shape)."),
    ("expect", "Mate 'Pin square': parallel, Pin Front Plane to Plate Front Plane. Pin is fully placed"),
    ("expect", "no cyl: Pin.Cyl(7): Pin has no cylindrical face of diameter 7 mm (within 0.05). Its cylindrical faces: dia 6 (4 long), dia 10 (3 long)."),
    ("expect", "no flat: Pin.FlatAt(\"+X\"): Pin has no flat face facing +X. Its flat faces: 1 facing +Y, 2 facing -Y (the component's own axes, not the assembly's)"),
    ("expect", "Assembly t30_asm.SLDASM: 8 components, 21 mates; every component is fully placed, no mate is in error."),
    ("sw_inspect", {"sections": ["components"]}),
    ("expect", "Pin: t30_pin.SLDPRT, floating, fully placed, origin at (0, 1, 0) mm"),          # the head's underside (y 4 of the pin) on the plate's top (y 5)
    ("sw_check", {"action": "health"}),
    ("expect", "NOTE R28 mate 'Pin in hole': it takes Pin cylindrical face Cyl(6) (found by shape): a face of a part that carries no names"),
    ("expect", "the same call finds the face again: Asm.Comp(\"Pin\").Cyl(6)."),
    ("expect", "the same call finds the face again: Asm.Comp(\"Pin\").FlatAt(\"-Y\", \"+\")."),
    ("expect", "HEALTH: clean"),
    ("sw_check", {"action": "interference", "timeout_s": 300}),
    ("expect_error", False),
    ("expect", "INTERFERENCE: none (8 components)"),

    # ------------------------------------------------------------ the insert, placed with its screw
    ("sw_exec", {"code": PLACE_INSERT, "render": False, "timeout_s": 300}),
    ("expect_error", False),
    ("expect", "Made insert_M3x%s_d4.SLDPRT in " % n(INSERT_L)),
    ("expect", "Fastener '%s': shcs M3x0.5 x %s (shcs_M3x%s.SLDPRT, generated) through Plate 'Insert hole' -> Block 'Insert pilot', insert insert_M3x%s_d4.SLDPRT; "
               "'%s' fully placed, '%s insert' fully placed. Check it: sw_check interference." % (SCREWI, n(INS_L), n(INS_L), n(INSERT_L), SCREWI, SCREWI)),
    ("expect", "T30 placed: %s | %s insert" % (SCREWI, SCREWI)),
    ("expect", "Assembly t30_asm.SLDASM: 10 components, 27 mates; every component is fully placed, no mate is in error."),
    ("sw_inspect", {"sections": ["components"]}),
    ("expect", "%s: shcs_M3x%s.SLDPRT, floating, fully placed, origin at (0, %s, -9) mm" % (SCREWI, n(INS_L), n(PLATE_T))),
    ("expect", "%s insert: insert_M3x%s_d4.SLDPRT, floating, fully placed, origin at (0, 0, -9) mm" % (SCREWI, n(INSERT_L))),      # flush with the block's top
    ("sw_check", {"action": "interference", "timeout_s": 300}),
    ("expect_error", False),
    ("expect", "INTERFERENCE: none (10 components)"),

    # the screw heads made from a cone, on their own; the assembly is the active document again afterwards
    ("sw_exec", {"code": MAKE_MORE, "render": False, "timeout_s": 300}),
    ("expect_error", False),
    ("expect", "T30 made: button_M4x16.SLDPRT"),
    ("expect", "T30 made: csk_M4x16.SLDPRT"),
    ("expect", "T30 active after making: t30_asm"),
    ("sw_session", {"action": "close", "name": ASM, "discard": True}),
]

# ---------------------------------------------------------------- 5 Y1: a vendor part by its part number
STEPS += part(SPACER_SRC, [
    ("sw_exec", {"code": code(SPACER_BUILD), "render": False}),
    ("expect_error", False),
    ("expect", "T30 vendor properties written: Test Vendor %s (Scratch spacer, 8 mm OD, 6 mm Long)" % PN),
])
STEPS += [
    # the file arrives in the vendor library folder the way a download does: copied there under <PN>_<text>.SLDPRT
    ("run", {"argv": [sys.executable, "-c", "import shutil, sys; shutil.copyfile(sys.argv[1], sys.argv[2])", SPACER_SRC, VFILE], "timeout_s": 30}),
    ("expect_error", False),
    ("sw_session", {"action": "new", "kind": "assembly"}),
    ("sw_session", {"action": "save_as", "path": VENDOR_ASM, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": code(VENDOR), "render": False}),
    ("expect_error", False),
    ("expect", "T30 vendor root: " + VROOT),
    ("expect", "Component 'Spacer': %s_scratch_spacer.SLDPRT, the first in the assembly, so it is fixed at the origin" % PN),
    ("expect", "Vendor part 'Spacer': Test Vendor %s (Scratch spacer, 8 mm OD, 6 mm Long); %s (read and inserted; never saved, never delivered). "
               "Its faces carry no names: mate it with Asm.Comp(\"Spacer\").Cyl(dia) and .FlatAt(axis)." % (PN, VFILE)),
    # 8 x 6: pi x 16 x 6 = 301.593 mm3; at the table's 8000 kg/m3 for stainless, 2.413 g
    ("expect_re", r"Vendor part 'Spacer': Test Vendor %s \(Scratch spacer, 8 mm OD, 6 mm Long\); volume 301\.59\d* mm3, mass 2\.413 g at 8000 kg/m3 \(18-8 Stainless Steel\)\."
                  % re.escape(PN)),
    ("expect", "T30 vendor info: %s | Test Vendor | Scratch spacer | 18-8 Stainless Steel | 8000 | vendor file True | vendor doc True" % PN),
    ("expect", "missing: Asm.InsertVendor: there is no file for part number '%s' in the vendor library folder %s (looked for %s_*.SLDPRT, %s.SLDPRT, "
               "%s*.step and %s*.stp in the folder itself). This server downloads nothing" % (PN_MISSING, VROOT, PN_MISSING, PN_MISSING, PN_MISSING, PN_MISSING)),
    ("expect_not", "a part with no file was inserted"),
    ("expect", "T30 vendor faces found by shape: True"),
    ("sw_inspect", {"sections": ["components"]}),
    ("expect", "Spacer: %s_scratch_spacer.SLDPRT, fixed, origin at (0, 0, 0) mm, vendor Test Vendor %s (Scratch spacer, 8 mm OD, 6 mm Long)" % (PN, PN)),
    ("sw_session", {"action": "close", "name": VENDOR_ASM, "discard": True}),
]
