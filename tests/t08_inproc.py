# sw_exec inside SOLIDWORKS through the in-process host (SwMcpHost), including the exact script that crashed SOLIDWORKS 2027 SP0
# twice on 2026-12-10 when run out of process (Top Plane -> InsertSketch -> circle -> extrude), the error reporting inside the host,
# the t05 rollback cases, and the refusal of sketching scripts once the host is unloaded.
# Needs: the host registered once by the user (elevated: addin\register-host.ps1). Save other work before running.
import os, runpy

HERE = os.path.dirname(os.path.abspath(__file__))
T01 = runpy.run_path(os.path.join(HERE, "t01_build_part.py"))
T05 = runpy.run_path(os.path.join(HERE, "t05_rollback.py"))
PLATE, HOLE = T01["PLATE"], T01["HOLE"]          # 120 x 80 x 6 mm plate with a 10 mm hole: 57128.76 mm3
HALF, OPEN_SKETCH, CLEANUP = T05["HALF"], T05["OPEN_SKETCH"], T05["CLEANUP"]

# The crash case, as one script: select Top Plane, open a sketch on it, draw a circle, close the sketch, extrude.
# An r 4 mm, 30 mm boss through the middle of the plate: half of it lies inside the plate, so the volume grows by
# pi * 16 * 30 / 2 = 753.98 mm3, to 57882.74 mm3.
TOP_BOSS = r"""
if (!doc.Extension.SelectByID2("Top Plane", "PLANE", 0, 0, 0, false, 0, null, 0)) Fail("no Top Plane");
doc.SketchManager.InsertSketch(true);
if (doc.SketchManager.CreateCircleByRadius(0, 0, 0, mm(4)) == null) Fail("circle not created");
doc.SketchManager.InsertSketch(true);
IFeature boss = doc.FeatureManager.FeatureExtrusion3(true, false, false, 0, 0, mm(30), 0, false, false, false, false, 0, 0, false, false, false, false, true, true, true, 0, 0, false) as IFeature;
if (boss == null) Fail("extrude failed");
boss.Name = "TopBoss";
print("boss made: " + boss.Name);
"""
# Succeeds but leaves a sketch open on the Front Plane: the host must close it inside the same call (the crash precondition of
# 2026-12-10 is an open sketch plus a selected plane when SOLIDWORKS returns to its message loop) and sw_exec reports an error.
LEAVE_OPEN = r"""
if (!doc.Extension.SelectByID2("Front Plane", "PLANE", 0, 0, 0, false, 0, null, 0)) Fail("no Front Plane");
doc.SketchManager.InsertSketch(true);
doc.SketchManager.CreateCircleByRadius(0, mm(50), 0, mm(3));
print("sketch left open on purpose");
"""
THREAD = 'new System.Threading.Thread(delegate() { print("x"); }).Start();'
RUNTIME_ERROR = 'print("before");\nobject o = null;\nprint(o.ToString());'
FAIL_CALL = 'Fail("stop here on purpose");'
NO_SKETCH = 'print("title " + doc.GetTitle());'

STEPS = [
    ("sw_session", {"action": "load_host"}),
    ("expect_error", False),
    ("expect", "The host is"),
    ("sw_status", {}),
    ("expect", "In-process host: SwMcpHost"),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("capture", ("doc", r"New part from [^:]+: (.+?) \(part")),
    ("expect_error", False),
    # t01's scripts, inside SOLIDWORKS
    ("sw_exec", {"code": PLATE}),
    ("expect_error", False),
    ("expect", "solid bodies 0 -> 1"),
    ("expect", "inside SOLIDWORKS"),
    ("sw_exec", {"code": HOLE}),
    ("expect", "Hole [ICE]"),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "volume 57128.76 mm3"),
    # the crash case: must succeed and add the boss
    ("sw_exec", {"code": TOP_BOSS}),
    ("expect_error", False),
    ("expect", "TopBoss"),
    ("expect", "57882.74"),
    ("expect", "inside SOLIDWORKS"),
    ("sw_status", {}),
    ("expect_not", "CRASHED"),
    ("expect_not", "LAST FAULT"),
    # a runtime error inside the host: clean error, the line, what was printed before it
    ("sw_exec", {"code": RUNTIME_ERROR}),
    ("expect_error", True),
    ("expect", "NullReferenceException"),
    ("expect", "line 3"),
    ("expect", "before"),
    ("sw_exec", {"code": FAIL_CALL}),
    ("expect_error", True),
    ("expect", "Fail: stop here on purpose at line 1"),
    # t05's rollback cases, inside SOLIDWORKS
    ("sw_exec", {"code": HALF}),
    ("expect_error", True),
    ("expect", "ROLLED BACK"),
    ("expect", "match the state before"),
    ("expect_not", "ROLLBACK REMOVED EXISTING FEATURES"),
    ("expect_not", "ROLLBACK INCOMPLETE"),
    ("sw_exec", {"code": OPEN_SKETCH}),
    ("expect_error", True),
    ("expect", "ROLLED BACK"),
    ("expect_not", "A sketch is still open"),
    ("sw_exec", {"code": HALF, "keep_on_error": True}),
    ("expect_error", True),
    ("expect", "NOT ROLLED BACK: kept on request"),
    ("expect", "features added"),
    ("sw_exec", {"code": CLEANUP}),
    ("expect", "features removed"),
    ("sw_inspect", {"sections": ["summary", "features"]}),
    ("expect", "volume 57882.74 mm3"),
    ("expect", "TopBoss"),
    # a successful script that leaves a sketch open: closed by the host in the same call, reported as an error
    ("sw_exec", {"code": LEAVE_OPEN}),
    ("expect_error", True),
    ("expect", "SKETCH LEFT OPEN"),
    ("expect", "The host closed the sketch"),
    ("expect", "sketch left open on purpose"),
    ("expect_not", "A sketch is still open"),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "volume 57882.74 mm3"),
    # inside SOLIDWORKS a script may not start threads (an unhandled exception there would end SOLIDWORKS)
    ("sw_exec", {"code": THREAD}),
    ("expect_error", True),
    ("expect", "REFUSED"),
    ("expect", "Nothing was run"),
    # without the host: sketching scripts are refused, others run out of process
    ("sw_session", {"action": "unload_host"}),
    ("expect_error", False),
    ("expect", "The host is unloaded"),
    ("sw_status", {}),
    ("expect", "In-process host: the host (SwMcpHost) is not loaded"),
    ("sw_exec", {"code": TOP_BOSS}),
    ("expect_error", True),
    ("expect", "REFUSED"),
    ("expect", "allow_out_of_process_sketch"),
    ("expect", "Nothing was run"),
    ("sw_exec", {"code": NO_SKETCH}),
    ("expect_error", False),
    ("expect", "ran out of process"),
    # and back
    ("sw_session", {"action": "load_host"}),
    ("expect_error", False),
    ("expect", "The host is loaded"),
    ("sw_status", {}),
    ("expect", "In-process host: SwMcpHost"),
    ("expect_not", "CRASHED"),
    ("expect_not", "CommandInProgress was found ON"),
    ("sw_session", {"action": "close", "name": "{doc}", "discard": True}),
    ("expect_error", False),
]
