# P18 (docs/DESIGN.md section 6): IMassProperty2.AccuracyLevel, its values, error and time. A part with an exact volume
# (100 x 50 x 10 block minus a 10 mm hole: 50000 - 250 pi mm3) and the dock2 rear block (opened read-only, never saved).
# The block is a file only some hosts have: set SWMCP_DOCK_BLOCK to a copy of dock2-v39-rear-block-sw.SLDPRT in this host's
# work_dir (P66); without it the block steps are skipped.
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK  # noqa: E402  (also puts tests/ on sys.path)
from host import need  # noqa: E402
EXACT = WORK + r"\p18_exact.SLDPRT"
BLOCK = need("SWMCP_DOCK_BLOCK", "P18 dock rear block")

BUILD = r"""
SkSketch s = Sk.Begin("Top Plane", "Block sketch").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 100, 50);
s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "w", 100); s.Length(r.Left, "d", 50);
SkCircle c = s.Circle(0, 0, 10); s.Coincident(c.Center, s.Origin); s.Dia(c, "hole", 10);
s.Close();
Ft.Extrude("Block", "Block sketch", Ft.Blind(10));
"""

MEASURE = r"""
double exact = EXACT_MM3;
var sw = new System.Diagnostics.Stopwatch();
IMassProperty2 m0 = doc.Extension.CreateMassProperty2() as IMassProperty2; m0.UseSystemUnits = true;
print("default AccuracyLevel " + m0.AccuracyLevel);
foreach (int lv in new int[] { -1, 0, 1, 2, 3, 4 })
{
    IMassProperty2 x = doc.Extension.CreateMassProperty2() as IMassProperty2; x.UseSystemUnits = true;
    string set = "";
    if (lv >= 0) { try { x.AccuracyLevel = lv; set = ", reads back " + x.AccuracyLevel; } catch (Exception e) { print("level " + lv + " refused: " + e.Message); continue; } }
    sw.Restart(); bool rc = lv < 0 || x.Recalculate(); double v = x.Volume * 1e9, a = x.SurfaceArea * 1e6; long t = sw.ElapsedMilliseconds;
    print("level " + (lv < 0 ? "default" : lv.ToString()) + set + ", recalc " + rc + ": volume " + v.ToString("R", CultureInfo.InvariantCulture) +
        (exact > 0 ? " (error " + ((v - exact) / exact * 1e6).ToString("0.###", CultureInfo.InvariantCulture) + " ppm)" : "") + ", area " + a.ToString("R", CultureInfo.InvariantCulture) + ", " + t + " ms");
}
foreach (int acc in new int[] { 0, 1, 2 })
{
    int st; sw.Restart(); double[] mp = doc.Extension.GetMassProperties2(acc, out st, false) as double[]; long t2 = sw.ElapsedMilliseconds;
    if (mp == null) { print("GetMassProperties2(" + acc + "): null, status " + st); continue; }
    double v2 = mp[3] * 1e9;
    print("GetMassProperties2(" + acc + "): status " + st + ", volume " + v2.ToString("R", CultureInfo.InvariantCulture) + (exact > 0 ? " (error " + ((v2 - exact) / exact * 1e6).ToString("0.###", CultureInfo.InvariantCulture) + " ppm)" : "") + ", " + t2 + " ms");
}
IMassProperty2 m9 = doc.Extension.CreateMassProperty2() as IMassProperty2; print("a new IMassProperty2 now reads AccuracyLevel " + m9.AccuracyLevel);
double vb = 0; sw.Restart();
foreach (object b in ((IPartDoc)doc).GetBodies2(0, true) as object[]) vb += ((double[])((IBody2)b).GetMassProperties(1.0))[3] * 1e9;
print("IBody2.GetMassProperties: volume " + vb.ToString("R", CultureInfo.InvariantCulture) + (exact > 0 ? " (error " + ((vb - exact) / exact * 1e6).ToString("0.###", CultureInfo.InvariantCulture) + " ppm)" : "") + ", " + sw.ElapsedMilliseconds + " ms");
"""

EXACT_MM3 = 50000 - 250 * 3.141592653589793

STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": EXACT, "overwrite": True}),
    ("sw_exec", {"code": BUILD}),
    ("expect_error", False),
    ("sw_exec", {"code": MEASURE.replace("EXACT_MM3", repr(EXACT_MM3))}),
    ("sw_session", {"action": "close", "name": EXACT, "discard": True}),
]
if BLOCK:
    STEPS += [
        ("sw_session", {"action": "open", "path": BLOCK}),
        ("sw_exec", {"code": MEASURE.replace("EXACT_MM3", "0")}),
        ("sw_exec", {"code": MEASURE.replace("EXACT_MM3", "0")}),
        ("sw_session", {"action": "close", "name": BLOCK, "discard": True}),
    ]
