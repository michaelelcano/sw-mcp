# P24 (docs/DESIGN.md section 6, Phase 3): two sw-mcp processes, sequential calls, the same document. Decides
#   - whether a second server process can attach to the SOLIDWORKS session server A already drives and run sw_status, sw_inspect,
#     a raw-API sw_exec script through the in-process host and sw_parameters on A's part, the calls strictly alternating (drive.py
#     waits for each answer), with no crash, no busy answer and CommandInProgress never found on (sw_status prints a NOTE when it was);
#   - whether what server B (started as the user: SWMCP_TRACK=read, so it writes no D5b snapshot) changed reads as the user's work
#     to A: A's next tracked call (sw_inspect; sw_status never compares) heads with CHANGED IN SOLIDWORKS SINCE and sw_changes show
#     lists it. If yes, t17, T2 and T5 run their "the user" steps on server B (drive.py ("server", "B", {"as_user": True}), one call
#     per visit, checkpoint false); if not, they run them as raw-API sw_exec scripts from A with the snapshot write switched off for
#     that call (DESIGN P24's fallback, a test-only track: false);
#   - I6: whether B treats a part A created after B started as server-created (CreatedSet re-reads created.txt when it changed) or
#     refuses to change it. That part gets a new name every run, so no created.txt line from an earlier run can answer for B;
#   - whether stopping one server disturbs the other (sw_exec puts back the preferences it changes inside each call;
#     pref-restore.txt is shared), and what a restarted A reads: B's changes once, then nothing new (T5's last item).
# Answered yes on every point on 2026-12-11 (docs/PROBES.md P24); the expectations below hold those answers.
# The user need not be present: only scratch parts in <work_dir>\probes (tests/host.py) are opened, and they are closed at the end.
# No sketch is opened: B's script only renames, sets an equation and rebuilds.
import ntpath
import os
import re
import sys
import time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, RESTORE_STEP

BLOCK = WORK + r"\p24_block.SLDPRT"
# A new name every run (I6 must not pass on a created.txt line an earlier run wrote). Old copies stay in <work_dir>\probes.
LATE = WORK + r"\p24_late_" + time.strftime("%Y%m%d_%H%M%S") + ".SLDPRT"
LATE_T = re.escape(ntpath.splitext(ntpath.basename(LATE))[0]) + r"(?:\.SLDPRT)?"  # its title, with or without the extension
SINCE = r"CHANGED IN SOLIDWORKS SINCE (?:\d{4}-\d\d-\d\d )?\d\d:\d\d:\d\d"
NOT_ON = ("expect_not", "CommandInProgress was found ON")

# A 40 x 30 x 10 block: three parameters, two features. Volume 12000 mm3.
BUILD = r"""
Par.Set("blk_w", 40, note: "block width, along X");
Par.Set("blk_d", 30, note: "block depth, along Z");
Par.Set("blk_h", 10, note: "block height, along Y");
SkSketch s = Sk.Begin("Top Plane", "Block profile").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 40, 30);
s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "blk_w", 40).Bind("blk_w");
s.Length(r.Left, "blk_d", 30).Bind("blk_d");
s.Close();
Ft.Extrude("Block", "Block profile", Ft.Blind("blk_h"));
"""

# What the user would do in SOLIDWORKS, as raw API through the host (no library: the library is the assistant's): rename the feature,
# change the blk_h equation, rebuild. Prints what it saw so the record shows which server's view it was.
AS_USER = r"""
IFeature p24f = null;
for (IFeature p24x = doc.FirstFeature() as IFeature; p24x != null; p24x = p24x.GetNextFeature() as IFeature) if (p24x.Name == "Block") p24f = p24x;
if (p24f == null) { print("no feature 'Block'"); return null; }
p24f.Name = "Base block";
IEquationMgr p24em = doc.GetEquationMgr() as IEquationMgr;
int p24i = -1;
for (int p24k = 0; p24k < p24em.GetCount(); p24k++) if (p24em.get_Equation(p24k).Replace(" ", "").StartsWith("\"blk_h\"=")) p24i = p24k;
if (p24i < 0) { print("no blk_h equation"); return null; }
string p24old = p24em.get_Equation(p24i);
p24em.set_Equation(p24i, "\"blk_h\" = 12mm");
bool p24ok = doc.EditRebuild3();
print("renamed Block -> " + p24f.Name + "; " + p24old + " -> " + p24em.get_Equation(p24i) + "; EditRebuild3 " + p24ok + "; title " + doc.GetTitle());
"""

# Read only, from either server: the feature names, the equations, and the process the script ran in (SOLIDWORKS: the host).
LOOK = r"""
StringBuilder p24n = new StringBuilder();
for (IFeature p24y = doc.FirstFeature() as IFeature; p24y != null; p24y = p24y.GetNextFeature() as IFeature) p24n.Append(p24y.Name + "; ");
IEquationMgr p24m = doc.GetEquationMgr() as IEquationMgr;
for (int p24j = 0; p24j < p24m.GetCount(); p24j++) p24n.Append(p24m.get_Equation(p24j) + "; ");
print("FEATURES AND EQUATIONS: " + p24n.ToString().TrimEnd());
print("the script ran in " + System.Diagnostics.Process.GetCurrentProcess().ProcessName + " (pid " + System.Diagnostics.Process.GetCurrentProcess().Id + ")");
"""

STEPS = [
    # leftovers from an earlier run (not checked; the late part has a new name every run)
    ("sw_session", {"action": "close", "name": BLOCK, "discard": True}),

    # ---------------------------------------------------------------- server A builds and saves the block
    ("server", "A"),
    ("sw_status", {}),
    ("capture", ("swpid", r"pid (\d+), (?:visible|hidden)\)")),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": BLOCK, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": BUILD}),
    ("expect_error", False),
    ("expect", "12000 mm3"),
    ("sw_session", {"action": "save"}),
    ("expect_error", False),

    # ---------------------------------------------------------------- server B, as the user, on the same document
    ("server", "B", {"as_user": True}),
    ("note", "B started while A is running and idle. Does B see the same SOLIDWORKS, the block as the active document, the host loaded?"),
    ("sw_status", {}),
    ("expect", "pid {swpid}, "),
    ("expect_re", r"^  \* p24_block(?:\.SLDPRT)? \(part, created by this server\)"),
    ("expect", "In-process host: SwMcpHost"),
    NOT_ON,
    ("sw_inspect", {"sections": ["summary", "features"]}),
    ("expect_error", False),
    ("expect_not", "CHANGED IN SOLIDWORKS SINCE"),
    ("note", "B: a raw-API script through the host, as the user would edit (rename, equation, rebuild); no checkpoint and no image, as in t17, T2 and T5."),
    ("sw_exec", {"code": AS_USER, "checkpoint": False, "render": False}),
    ("expect_error", False),
    ("expect_not", "CHANGED IN SOLIDWORKS SINCE"),
    ("expect_not", "Checkpoint "),
    ("expect", "Changed: blk_h 10 -> 12 mm"),
    ("expect", "Changed: renamed Block -> Base block"),
    ("sw_exec", {"code": LOOK, "rebuild": False}),
    ("expect", "the script ran in sldworks (pid {swpid})"),
    ("note", "B: sw_parameters on the same part. B writes no snapshot, so its own earlier changes head its results (B's results are not what the user sees)."),
    ("sw_parameters", {"action": "set", "name": "blk_w", "value": 50, "checkpoint": False, "render": False}),
    ("expect_error", False),
    ("expect_not", "Checkpoint "),
    ("expect", "Now: blk_w = 50 mm"),
    ("sw_parameters", {"action": "list"}),

    # ---------------------------------------------------------------- back on A: does it read B's work as the user's?
    ("server", "A"),
    ("note", "A after B's changes. sw_status never compares (src/Changes.cs); A's first tracked call, sw_inspect, heads with CHANGED IN SOLIDWORKS SINCE (blk_h 10 -> 12, blk_w 40 -> 50, Block renamed to Base block)."),
    ("sw_status", {}),
    ("expect_not", "CHANGED IN SOLIDWORKS SINCE"),
    NOT_ON,
    ("sw_inspect", {"sections": ["parameters", "features"]}),
    ("expect_error", False),
    ("expect_re", r"\A" + SINCE + r", in p24_block(?:\.SLDPRT)?: "),
    ("expect", "blk_w 40 -> 50 mm"),
    ("expect", "blk_h 10 -> 12 mm"),
    ("expect", "renamed Block -> Base block"),
    ("sw_changes", {"action": "show"}),
    ("expect_error", False),
    ("expect", "Nothing changed in p24_block"),
    ("expect_re", r"found by sw_inspect: p24_block[^\n]* changed in SOLIDWORKS since [^,\n]+, 4 items"),
    ("expect", "  renamed Block -> Base block"),
    ("note", "A edits on top of B's version: the result does not head with B's changes again (A read them already)."),
    ("sw_exec", {"code": 'Par.Set("blk_d", 35);'}),
    ("expect_error", False),
    ("expect_not", "CHANGED IN SOLIDWORKS SINCE"),
    ("expect", "Changed: blk_d 30 -> 35 mm"),
    ("sw_exec", {"code": LOOK, "rebuild": False}),
    ("expect_not", "CHANGED IN SOLIDWORKS SINCE"),

    # ---------------------------------------------------------------- B again: A's change from B's side, and the checkpoints
    ("server", "B"),
    ("sw_inspect", {"sections": ["summary", "parameters"]}),
    ("expect", "blk_d = 35 mm"),
    ("note", "Checkpoints are per file and shared by every server: A's checkpoint from its last edit is listed here (B's own steps took none)."),
    ("sw_session", {"action": "checkpoints"}),

    # ---------------------------------------------------------------- I6: a part A creates after B started
    ("server", "A"),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": LATE, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": 'Par.Set("late_v", 5);'}),
    ("expect_error", False),
    ("sw_session", {"action": "save"}),
    ("expect_error", False),
    ("server", "B"),
    ("note", "I6: B started before the late part existed (a new name this run). Does B list it as created by this server, and does B's sw_exec change it or refuse it as a file this server did not create?"),
    ("sw_status", {}),
    ("expect_re", r"^  \* " + LATE_T + r" \(part, created by this server\)"),
    NOT_ON,
    ("sw_exec", {"code": 'Par.Set("late_v", 6);', "checkpoint": False, "render": False}),
    ("expect_error", False),
    ("expect_not", "REFUSED"),
    ("expect", "Changed: late_v 5 -> 6 mm"),
    ("sw_parameters", {"action": "list"}),
    ("expect", "late_v = 6 mm"),

    # ---------------------------------------------------------------- one server stops; the other goes on
    ("server", "A", {"stop": True}),
    ("server", "B"),
    ("note", "A stopped (sw_exec puts back the preferences it changes inside each call, so A had none outstanding). Is B still fine?"),
    ("sw_status", {}),
    ("expect_error", False),
    NOT_ON,
    ("sw_exec", {"code": LOOK, "rebuild": False}),
    ("expect_error", False),
    ("expect", "the script ran in sldworks (pid {swpid})"),
    ("server", "A"),
    ("note", "A restarted: what does it read of the block and of the late part (T5: B's changes once, then nothing new)?"),
    ("sw_status", {}),
    NOT_ON,
    ("sw_session", {"action": "activate", "name": BLOCK}),
    ("expect_error", False),
    ("expect_re", r"\A" + SINCE + r" \(earlier session\), in " + LATE_T + r": late_v 5 -> 6 mm\."),
    ("sw_inspect", {"sections": ["summary", "parameters"]}),
    ("expect_not", "CHANGED IN SOLIDWORKS SINCE"),
    ("sw_changes", {"action": "show"}),
    ("expect", "Nothing changed in p24_block"),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect_not", "CHANGED IN SOLIDWORKS SINCE"),
    ("sw_changes", {"action": "show"}),
    ("expect", "Nothing changed in p24_block"),
    ("note", "The late part again: B's change was read once (by the activate above), so nothing new now."),
    ("sw_session", {"action": "activate", "name": LATE}),
    ("expect_error", False),
    ("expect_not", "CHANGED IN SOLIDWORKS SINCE"),

    # ---------------------------------------------------------------- clean up from A; B stops at the end of the run
    ("sw_session", {"action": "close", "name": LATE, "discard": True}),
    ("sw_session", {"action": "close", "name": BLOCK, "discard": True}),
    RESTORE_STEP,
    ("server", "B"),
    ("sw_status", {}),
    NOT_ON,
    ("log", 80),
]
