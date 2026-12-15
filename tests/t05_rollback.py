# A script that fails halfway must leave the part as it was.
# The test builds its own new part (as t01 does) instead of activating t01_plate: on 2026-12-10 SOLIDWORKS 2027 SP0 crashed
# in this test right after t01_plate was activated from an open drawing of it (2026-12-10). Save other work before running.
import os, runpy

T01 = runpy.run_path(os.path.join(os.path.dirname(os.path.abspath(__file__)), "t01_build_part.py"))
PLATE, HOLE = T01["PLATE"], T01["HOLE"]   # 120 x 80 x 6 mm plate (centre rectangle to corner 60, 40) with a 10 mm hole

HALF = r"""
if (!doc.Extension.SelectByID2("Top Plane", "PLANE", 0, 0, 0, false, 0, null, 0)) Fail("no Top Plane");
doc.SketchManager.InsertSketch(true);
doc.SketchManager.CreateCircleByRadius(0, 0, 0, mm(4));
doc.SketchManager.InsertSketch(true);
IFeature boss = doc.FeatureManager.FeatureExtrusion3(true, false, false, 0, 0, mm(30), 0, false, false, false, false, 0, 0, false, false, false, false, true, true, true, 0, 0, false) as IFeature;
if (boss == null) Fail("extrude failed");
print("boss made: " + boss.Name);
Fail("pretend the next step went wrong");
"""
OPEN_SKETCH = r"""
doc.Extension.SelectByID2("Top Plane", "PLANE", 0, 0, 0, false, 0, null, 0);
doc.SketchManager.InsertSketch(true);
doc.SketchManager.CreateCircleByRadius(0, 0, 0, mm(4));
object o = null; print(o.ToString());
"""
# Removes the boss the keep_on_error run left (whatever SOLIDWORKS numbered it) and its sketch: exactly the selection.
CLEANUP = r"""
List<IFeature> kill = new List<IFeature>();
IFeature f = doc.FirstFeature() as IFeature;
while (f != null) { if (f.Name.StartsWith("Boss-Extrude")) kill.Add(f); f = f.GetNextFeature() as IFeature; }
if (kill.Count == 0) Fail("no Boss-Extrude feature");
doc.ClearSelection2(true);
foreach (IFeature k in kill) { k.Select2(true, 0); IFeature s = k.GetFirstSubFeature() as IFeature; while (s != null) { s.Select2(true, 0); s = s.GetNextSubFeature() as IFeature; } }
print("deleting " + kill.Count + " boss feature(s)");
if (!doc.Extension.DeleteSelection2(0)) Fail("delete failed");
"""
STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("capture", ("doc", r"New part from [^:]+: (.+?) \(part")),
    ("expect_error", False),
    ("sw_exec", {"code": PLATE}),
    ("expect", "solid bodies 0 -> 1"),
    ("sw_exec", {"code": HOLE}),
    ("expect", "Hole [ICE]"),
    ("sw_inspect", {"sections": ["summary", "sketch"], "feature": "Sketch"}),
    ("expect", "circle center P0.2 (30, 20) [free], diameter 10 [free]"),
    ("expect", "volume 57128.76 mm3"),
    # 1. fails after the extrude: the boss and its sketch are deleted and the model is as before
    ("sw_exec", {"code": HALF}),
    ("expect_error", True),
    ("expect", "ROLLED BACK"),
    ("expect", "match the state before"),
    ("expect_not", "ROLLBACK REMOVED EXISTING FEATURES"),
    ("expect_not", "ROLLBACK INCOMPLETE"),
    # 2. fails with a sketch open: the sketch is closed and deleted, and no stale "sketch is still open" note
    ("sw_exec", {"code": OPEN_SKETCH}),
    ("expect_error", True),
    ("expect", "ROLLED BACK"),
    ("expect_not", "A sketch is still open"),
    # 3. keep_on_error keeps the partial work and says so
    ("sw_exec", {"code": HALF, "keep_on_error": True}),
    ("expect_error", True),
    ("expect", "NOT ROLLED BACK: kept on request"),
    ("expect", "features added"),
    ("sw_exec", {"code": CLEANUP}),
    ("expect", "features removed"),
    ("sw_inspect", {"sections": ["summary", "features"]}),
    ("expect", "volume 57128.76 mm3"),
    ("sw_status", {}),
    ("expect_not", "CRASHED"),
    ("expect_not", "CommandInProgress was found ON"),
    ("sw_session", {"action": "close", "name": "{doc}", "discard": True}),
    ("expect_error", False),
]
