# Server fixes of 2026-12-12, on a scratch box 40 (X) x 25.4 (Y, written as 1in) x 30 (Z) centred on the origin in X and Z
# (volume 30480 mm3) and a scratch lid 40 x 5 x 30 (6000 mm3):
#  - the image after sw_exec frames the whole part; render "changed" zooms to the change (issue 14);
#  - sw_check flex flexes a parameter written in inches, in inches (issue 11);
#  - sw_exec save true saves a part this server created, and refuses a part never saved and a failed script (issue 15);
#  - a failed script that was rolled back names keep_on_error, splitting the build and the checkpoint (issue 9);
#  - a call past its timeout_s says it is still running, and sw_status wait_s waits for it and shows its result (issue 8);
#  - sw_render writes PNG files: by default under <work_dir>\renders, save_to in the work folder or on the engineering share,
#    with the Mac path and the folders it made; refusals outside both (issue 17);
#  - sw_check interference of the box with its own STEP export and with the lid part, placed by a transform; touching is not
#    interference; refusals, an assembly among them (issue 18);
#  - deliver into a new nested folder on the share creates the folders and lists them (issue 16).
# Needs the in-process host (sw_session load_host) for interference. Scratch parts, STEP and PNG files in <work_dir>\tests and
# <work_dir>\renders, created by this test; the folders it makes under projects\_sw-mcp-tests on the share are removed at the end.
# With no share configured (share_root), the save_to and deliver cases on the share print SKIP and the rest runs.
import ntpath
import re
import sys
import time

from host import work  # work_dir from tests/host.py; the folder is made on Windows only
import host  # noqa: E402  (the share root, its Mac path and TEMP, tests/host.py)

OUT = work("tests")
BOX = ntpath.join(OUT, "t26_box.SLDPRT")
LID = ntpath.join(OUT, "t26_lid.SLDPRT")
BOX_STEP = ntpath.join(OUT, "t26_box.step")
PNG_WORK = ntpath.join(OUT, "t26_render.png")
RENDER_DIR = ntpath.join(OUT, "t26_renders")

# New folders on the share each run, so the folder lists are known. Used only when the share is configured (SHARE_OK).
SHARE_OK = host.need_share("t26 save_to on the share, deliver into new folders there, and their clean-up")
STAMP = time.strftime("%Y%m%d-%H%M%S")
SHARE_TESTS = host.SHARE + "projects\\_sw-mcp-tests"
SHARE_DIR = SHARE_TESTS + "\\t26_" + STAMP
SHARE_SUB = SHARE_DIR + "\\nested"
DELIVERED = SHARE_SUB + "\\t26_box.SLDPRT"
DELIVERED_MAC_NOTE = host.mac_note("projects/_sw-mcp-tests/t26_" + STAMP + "/nested/t26_box.SLDPRT")
SHARE_RDIR = SHARE_TESTS + "\\t26_" + STAMP + "_renders"
SHARE_PNG = SHARE_RDIR + "\\pics\\t26_box.png"
SHARE_PNG_MAC_NOTE = host.mac_note("projects/_sw-mcp-tests/t26_" + STAMP + "_renders/pics/t26_box.png")

# sw_check picks the check with this argument (src/Check.cs). timeout_s is accepted by every tool.
CHECK_ARG = "action"


def flex(**kw):
    d = {CHECK_ARG: "flex", "timeout_s": 300}
    d.update(kw)
    return ("sw_check", d)


def interference(**kw):
    d = {CHECK_ARG: "interference", "timeout_s": 300}
    d.update(kw)
    return ("sw_check", d)


def move(x=0, y=0, z=0):
    """A 4x4 transform, row by row, that moves by (x, y, z) mm."""
    return [1, 0, 0, x, 0, 1, 0, y, 0, 0, 1, z, 0, 0, 0, 1]


def file_ok(var):
    """A run step: the file named by the captured variable exists and holds more than 1000 bytes."""
    return ("run", {"argv": [sys.executable, "-c", "import os, sys; sys.exit(0 if os.path.getsize(sys.argv[1]) > 1000 else 1)",
                             "{" + var + "}"], "timeout_s": 30})


# The box: width and depth in mm, height in inches (Sm.SetIn writes "box_h" = 1in, P42), every size a parameter.
BUILD_BOX = r"""
Par.Set("box_w", 40, note: "box width, along X");
Par.Set("box_d", 30, note: "box depth, along Z");
Sm.SetIn("box_h", 1, "box height along Y, 1 in");
SkSketch s = Sk.Begin("Top Plane", "Box profile").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 40, 30);
s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "box_w", 40).Bind("box_w");
s.Length(r.Left, "box_d", 30).Bind("box_d");
s.Close();
Ft.Extrude("Box", "Box profile", Ft.Blind("box_h"));
"""

# The lid: the box's footprint, 5 mm thick, from the Top Plane up.
BUILD_LID = r"""
Par.Set("lid_w", 40, note: "lid width, along X");
Par.Set("lid_d", 30, note: "lid depth, along Z");
Par.Set("lid_t", 5, note: "lid thickness, along Y");
SkSketch s = Sk.Begin("Top Plane", "Lid profile").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 40, 30);
s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "lid_w", 40).Bind("lid_w");
s.Length(r.Left, "lid_d", 30).Bind("lid_d");
s.Close();
Ft.Extrude("Lid", "Lid profile", Ft.Blind("lid_t"));
"""

# Adds a boss and its sketch, then fails: both are rolled back (as t05).
HALF = r"""
if (!doc.Extension.SelectByID2("Top Plane", "PLANE", 0, 0, 0, false, 0, null, 0)) Fail("no Top Plane");
doc.SketchManager.InsertSketch(true);
doc.SketchManager.CreateCircleByRadius(0, 0, 0, mm(4));
doc.SketchManager.InsertSketch(true);
IFeature boss = doc.FeatureManager.FeatureExtrusion3(true, false, false, 0, 0, mm(40), 0, false, false, false, false, 0, 0, false, false, false, false, true, true, true, 0, 0, false) as IFeature;
if (boss == null) Fail("extrude failed");
print("boss made: " + boss.Name);
Fail("pretend the next step went wrong");
"""

# Outlives a 5 s time limit (Thread.Sleep is not one of the calls the host refuses).
SLEEP = r"""
System.Threading.Thread.Sleep(15000);
print("slept 15 s");
"""

RERUN = ("To avoid rerunning a whole build: split it into several sw_exec calls, as a failure undoes only what its own call added; "
         "or pass keep_on_error true, which keeps what ran before the failing line, and continue from there in the next call.")
WHOLE = "zoomed to the whole part (every visible solid body"
LATE = "'sw_exec' has not returned after 5 s, its time limit, and is still running inside SOLIDWORKS"
RENDER_FILE = r"^Image file: (.+\\renders\\t26_box_\d{8}-\d{6}\.png)\.( |$)"

STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("expect_error", False),
    ("sw_session", {"action": "save_as", "path": BOX, "overwrite": True}),
    ("expect_error", False),
    ("sw_session", {"action": "load_host"}),
    ("expect_error", False),

    # ---------------------------------------------------------------- issue 14: the image after sw_exec frames the whole part
    ("sw_exec", {"code": BUILD_BOX}),
    ("expect_error", False),
    ("expect", "Parameter box_h = 1in (25.4 mm)"),
    ("expect_re", r"^Image: .*, " + re.escape(WHOLE)),
    ("expect", "render \"changed\" zooms to the change) with a 30 % margin, 800 x 600; the user's view is put back."),
    ("expect_images", 1),
    ("expect_not", "(save true)"),
    ("sw_session", {"action": "save"}),
    ("expect_error", False),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "volume 30480 mm3"),

    # ---------------------------------------------------------------- issue 11: flex in inches
    flex(parameters=["box_h"]),
    ("expect_error", False),
    ("expect", "FLEX: 2 of 2 cases rebuild cleanly."),
    ("expect", "ok    box_h 1 -> 0.8 in: "),
    ("expect", "ok    box_h 1 -> 1.25 in: "),
    ("expect_not", "not a plain value"),
    ("expect_not", "FAIL"),
    flex(parameters=["box_h"], ranges={"box_h": [0.9, 1.1]}),
    ("expect_error", False),
    ("expect", "ok    box_h 1 -> 0.9 in: "),
    ("expect", "ok    box_h 1 -> 1.1 in: "),
    flex(parameters=["box_h"], ranges={"box_h": [1.1]}),
    ("expect_error", True),
    ("expect", "ranges: the value for box_h must be [low, high], two numbers in the parameter's own unit (inches, as it is written in inches)"),
    flex(),
    ("expect_error", False),
    ("expect", "FLEX: 6 of 6 cases rebuild cleanly."),
    ("expect", "box_w 40 -> 32 mm"),
    ("expect", "box_h 1 -> 1.25 in"),
    ("expect_not", "Skipped: box_h"),
    ("sw_parameters", {}),
    ("expect", "box_h = 1in"),

    # ---------------------------------------------------------------- issues 14 and 15: render "changed", save true
    ("sw_exec", {"code": "Par.Set(\"box_w\", 44);", "render": "changed"}),
    ("expect_error", False),
    ("expect_re", r"^Image: .*, zoomed to '[^']+'"),
    ("expect_not", WHOLE),
    ("expect_images", 1),
    ("sw_exec", {"code": "Par.Set(\"box_w\", 40);", "save": True}),
    ("expect_error", False),
    ("expect", WHOLE),
    ("expect", "Saved " + BOX + " (save true)."),
    ("sw_exec", {"code": "print(\"nothing changes\");", "save": True, "render": False}),
    ("expect", " (save true)"),
    ("expect_not", "NOT SAVED"),

    # ---------------------------------------------------------------- issue 9 (and 15): a failed script names keep_on_error
    ("sw_exec", {"code": HALF, "save": True}),
    ("expect_error", True),
    ("expect", "SCRIPT FAILED: "),
    ("expect", "ROLLED BACK"),
    ("expect", RERUN),
    ("expect", "The checkpoint taken before this call (below) is the way back with sw_session restore."),
    ("expect_re", r"^Checkpoint \d+ \("),
    ("expect", "NOT SAVED (save true): the script failed. Nothing was written."),
    ("expect_not", "NOT ROLLED BACK"),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "volume 30480 mm3"),

    # ---------------------------------------------------------------- issue 8: a call past its time limit, then sw_status wait_s
    ("sw_status", {"wait_s": 5}),
    ("expect", "wait_s: no call was running, so nothing was waited for."),
    ("sw_exec", {"code": SLEEP, "timeout_s": 5, "render": False}),
    ("expect_error", True),
    ("expect", LATE),
    ("expect", "the server stopped waiting, but the call was not stopped."),
    ("expect", "sw_status {\"wait_s\": 120} waits up to that many seconds (600 at most)"),
    ("expect", "a script that fails after its time limit is not rolled back"),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect_error", True),
    ("expect", "SOLIDWORKS is still busy with the earlier call"),
    ("expect", "sw_status {\"wait_s\": 120} waits up to that many seconds for the earlier call and shows its result."),
    ("sw_status", {"wait_s": 60}),
    ("expect", "Earlier call 'sw_exec' finished after its time limit. Its result:"),
    ("expect", "slept 15 s"),
    ("expect_re", r"^Waited \d+ s \(wait_s 60\): the call ended\.$"),
    ("expect_not", "is busy: pending call"),

    # ---------------------------------------------------------------- issue 15: a part never saved is not saved by save true
    ("sw_session", {"action": "new", "kind": "part"}),
    ("capture", ("scratch", r"New part from [^:]+: (.+?) \(part")),
    ("expect_error", False),
    ("sw_exec", {"code": "print(\"on a new part\");", "save": True}),
    ("expect_error", True),
    ("expect", "NOT SAVED (save true): {scratch}"),
    ("expect", "has never been saved, and the first save needs a path: sw_session save_as"),
    ("sw_session", {"action": "close", "name": "{scratch}", "discard": True}),
    ("expect_error", False),
    ("sw_session", {"action": "activate", "name": "t26_box"}),
    ("expect_error", False),

    # ---------------------------------------------------------------- issue 17: sw_render writes PNG files
    ("sw_render", {"views": ["iso"]}),
    ("expect_error", False),
    ("expect_re", RENDER_FILE),
    ("capture", ("png1", RENDER_FILE)),
    ("expect_images", 1),
    file_ok("png1"),
    ("expect_error", False),
    ("sw_render", {"views": ["iso"], "save_to": PNG_WORK}),
    ("expect_error", False),
    ("expect", "Image file: " + PNG_WORK + "."),
    ("sw_render", {"views": ["iso"], "save_to": PNG_WORK}),
    ("expect_error", False),
    ("expect", "Image file: " + PNG_WORK + "."),
    ("sw_render", {"views": ["front", "top"], "layout": "separate", "save_to": RENDER_DIR + "\\"}),
    ("expect_error", False),
    ("expect", "Image files: " + RENDER_DIR + "\\t26_box_"),
    ("expect_re", r"t26_box_\d{8}-\d{6}_front\.png; "),
    ("expect_re", r"t26_box_\d{8}-\d{6}_top\.png\."),
    ("expect_images", 2),
]
if SHARE_OK:
    STEPS += [
        ("sw_render", {"views": ["iso"], "save_to": SHARE_PNG}),
        ("expect_error", False),
        ("expect", "Image file: " + SHARE_PNG + SHARE_PNG_MAC_NOTE + "."),
        ("expect", " were created."),
        ("expect", SHARE_RDIR + "\\pics"),
        ("sw_render", {"views": ["iso"], "save_to": SHARE_PNG}),
        ("expect_error", False),
        ("expect", "Image file: " + SHARE_PNG + (" (on the Mac: " if host.SHARE_MAC else ".")),
        ("expect_not", "were created"),
    ]
STEPS += [
    # refusals, before anything is rendered (with no share, outside the work folder names share_root)
    ("sw_render", {"views": ["iso"], "save_to": ntpath.join(host.TEMP, "t26_outside.png")}),
    ("expect_error", True),
    ("expect", "save_to writes only in the work folder "),
    ("expect", "Nothing was rendered." if SHARE_OK else "a folder anywhere else" + host.NO_SHARE),
    ("expect_images", 0),
    ("sw_render", {"views": ["iso"], "save_to": "t26_relative.png"}),
    ("expect_error", True),
    ("expect", "save_to needs a full path"),
    ("sw_render", {"views": ["iso"], "save_to": ntpath.join(OUT, "t26_render.jpg")}),
    ("expect_error", True),
    ("expect", "save_to must be a .png file or a folder ending in \\, not t26_render.jpg. Nothing was rendered."),

    # ---------------------------------------------------------------- issue 18: sw_check interference
    ("sw_export", {"path": BOX_STEP, "overwrite": True}),
    ("expect_error", False),
    # the box against its own STEP: all of it overlaps
    interference(path=BOX_STEP),
    ("expect_error", False),
    ("expect_re", r"^INTERFERENCE: 1 piece, 304(79\.9\d*|80(\.0\d*)?) mm3 \(tolerance 0\.01 mm3\)$"),
    ("expect", "The part was not changed: Measured change: none"),
    ("expect_not", "WARNING"),
    # moved +30 X: 10 x 25.4 x 30 overlaps
    interference(path=BOX_STEP, transform=move(x=30)),
    ("expect_error", False),
    ("expect_re", r"^INTERFERENCE: 1 piece, 76(19\.9\d*|20(\.0\d*)?) mm3"),
    ("expect", "  overlap: part body 1 x other body 1: "),
    # moved +40 X: the faces touch, which is no interference
    interference(path=BOX_STEP, transform=move(x=40)),
    ("expect_error", False),
    ("expect", "INTERFERENCE: none ("),
    ("expect", "CLEARANCE: not measured"),
    # moved +50 X: 10 mm apart
    interference(path=BOX_STEP, transform=move(x=50)),
    ("expect_error", False),
    ("expect", "INTERFERENCE: none (overlap 0 mm3; tolerance 0.01 mm3)"),
    ("expect", "CLEARANCE: no two bounding boxes overlap; the nearest are "),
    # the open part against itself, as a .SLDPRT: read as it is open and left open
    interference(path=BOX, transform=move(x=30)),
    ("expect_error", False),
    ("expect", "read as it is open in SOLIDWORKS (unsaved changes included), and left open."),
    ("expect_re", r"^INTERFERENCE: 1 piece, 76(19\.9\d*|20(\.0\d*)?) mm3"),

    # the lid: built, saved and closed, then read from its file (opened read-only and closed again)
    ("sw_session", {"action": "new", "kind": "part"}),
    ("expect_error", False),
    ("sw_session", {"action": "save_as", "path": LID, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": BUILD_LID, "render": False}),
    ("expect_error", False),
    ("sw_session", {"action": "save"}),
    ("expect_error", False),
    ("sw_session", {"action": "close", "name": LID}),
    ("expect_error", False),
    ("sw_session", {"action": "activate", "name": "t26_box"}),
    ("expect_error", False),
    # lid moved up 23.4: its lowest 2 mm sit inside the box (40 x 2 x 30)
    interference(path=LID, transform=move(y=23.4)),
    ("expect_error", False),
    ("expect", "opened read-only and closed again."),
    ("expect_re", r"^INTERFERENCE: 1 piece, 2(399\.9\d*|400(\.0\d*)?) mm3"),
    ("expect_not", "documents left open by the check"),
    # lid on the box: touching
    interference(path=LID, transform=move(y=25.4)),
    ("expect_error", False),
    ("expect", "INTERFERENCE: none ("),
    ("sw_session", {"action": "list"}),
    ("expect_not", "t26_lid"),
    # refusals, before anything is done
    interference(path=ntpath.join(OUT, "t26_none.SLDASM")),
    ("expect_error", True),
    ("expect", "it is not an assembly tool (no mates, no components). Export the assembly to STEP"),
    interference(path="t26_lid.SLDPRT"),
    ("expect_error", True),
    ("expect", "path must be a full path on this machine"),
    interference(path=ntpath.join(OUT, "t26_missing.SLDPRT")),
    ("expect_error", True),
    ("expect", "File not found: "),
    interference(path=LID, tolerance=-1),
    ("expect_error", True),
    ("expect", "tolerance must be a volume in mm3, 0 or more, not -1. Nothing was done."),
    interference(path=LID, parameters=["box_h"]),
    ("expect_error", True),
    ("expect", "sw_check interference does not take parameters (flex), so nothing was done."),
    interference(),
    ("expect_error", True),
    ("expect", "sw_check interference needs path"),
]

# ---------------------------------------------------------------- issue 16: deliver creates the nested folders it needs
if SHARE_OK:
    STEPS += [
        ("sw_session", {"action": "deliver", "path": DELIVERED}),
        ("expect_error", False),
        ("expect", "Delivered t26_box"),
        ("expect", "folders created: "),
        ("expect", SHARE_DIR + ", " + SHARE_SUB),
        ("expect", "File to open: " + DELIVERED + DELIVERED_MAC_NOTE + "."),
        ("sw_session", {"action": "close", "name": DELIVERED, "discard": True}),
        ("expect_error", False),
        # clean up the share
        ("run", {"argv": [sys.executable, "-c", "import shutil, sys; [shutil.rmtree(p, ignore_errors=True) for p in sys.argv[1:]]",
                          SHARE_DIR, SHARE_RDIR], "timeout_s": 60}),
        ("expect_error", False),
    ]
else:
    STEPS += [
        ("sw_session", {"action": "close", "name": BOX, "discard": True}),
        ("expect_error", False),
    ]

# ---------------------------------------------------------------- clean up
STEPS += [
    ("sw_status", {}),
    ("expect_not", "t26_"),
    ("expect_not", "CommandInProgress was found ON"),
]
