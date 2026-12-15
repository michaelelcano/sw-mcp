# P36 (docs/DESIGN.md section 6, Phase 3; 4.11): a sketch the user has open is the user's.
# THE USER MUST BE PRESENT at the SOLIDWORKS machine, with every open document saved: SOLIDWORKS 2027 SP0 crashed with an API-opened sketch open
# between calls, and a sketch opened in the UI is untested. Run it from a terminal on the SOLIDWORKS machine (python tests\drive.py
# tests\probes\p36_user_sketch.py): each "ask" step prints what to do and waits for the user's answer; "stop" ends the run, and the run
# stops at once when there is no terminal.
# Decides
#   - what OpenSketch.Of (SketchManager.ActiveSketch), IFeature.GetEditStatus and GetRunningCommandInfo read out of process for a
#     sketch opened in the UI and for a PropertyManager page: the 4.11 check (UserEdit in src/Program.cs) logs them on each refusal,
#     and the ("log", n) steps print those lines;
#   - that every 4.11 refusal fires before anything touches the model: the user's sketch is still open and unchanged afterwards (the user looks;
#     the sketch's segments, relations and status are read before and after and compared);
#   - whether sw_status (it runs Measure.Take on the active part), sw_inspect and sw_render are safe while the user's sketch is open.
#     Server R is started with SWMCP_ALLOW_WHILE_SKETCH_OPEN=sw_inspect,sw_render, so those two run there; server A refuses them.
#     If all three are safe, DESIGN 4.11 lets sw_inspect and sw_render join UserEdit.Allowed; if not, they stay refused;
#   - that an open PropertyManager page (Fillet) is refused the same way, and that a new sketch of the user's reads UNDER DEFINED in
#     sw_status.
# Order: the refusals first (nothing reaches the model), then sw_status, sw_inspect, sw_render, each asked before and checked after.
# Scratch part <work_dir>\probes\p36_part.SLDPRT (tests/host.py), closed at the end discarding the sketch the user draws in it.
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, RESTORE_STEP

PART = WORK + r"\p36_part.SLDPRT"
STEP_OUT = WORK + r"\p36_part.step"

# A 60 x 40 x 10 plate on the Top Plane, 'Base profile' fully defined.
BUILD = r"""
Par.Set("plate_w", 60, note: "plate width, along X");
Par.Set("plate_d", 40, note: "plate depth, along Z");
Par.Set("plate_t", 10, note: "plate thickness, along Y");
SkSketch s = Sk.Begin("Top Plane", "Base profile").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 60, 40);
s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "plate_w", 60).Bind("plate_w");
s.Length(r.Left, "plate_d", 40).Bind("plate_d");
s.Close();
Ft.Extrude("Base", "Base profile", Ft.Blind("plate_t"));
"""

# 'Base profile' read without opening it: segments, points, relations, status. Run before the user opens it and after the user exits it.
SKETCH = r"""
IFeature p36f = null;
for (IFeature p36x = doc.FirstFeature() as IFeature; p36x != null; p36x = p36x.GetNextFeature() as IFeature) if (p36x.Name == "Base profile") p36f = p36x;
if (p36f == null) { print("BASE PROFILE: not found"); return null; }
ISketch p36s = p36f.GetSpecificFeature2() as ISketch;
object[] p36g = p36s.GetSketchSegments() as object[], p36p = p36s.GetSketchPoints2() as object[], p36r = p36s.RelationManager.GetRelations(0) as object[];
StringBuilder p36b = new StringBuilder();
if (p36p != null) foreach (object p36o in p36p) { ISketchPoint p36q = (ISketchPoint)p36o; p36b.Append(string.Format(CultureInfo.InvariantCulture, "({0:0.###},{1:0.###}) ", p36q.X * 1000, p36q.Y * 1000)); }
print("BASE PROFILE: " + (p36g == null ? 0 : p36g.Length) + " segments, " + (p36r == null ? 0 : p36r.Length) + " relations, status " + p36s.GetConstrainedStatus() + ", points " + p36b.ToString().TrimEnd());
print("ACTIVE SKETCH: " + (doc.SketchManager.ActiveSketch == null ? "none" : ((IFeature)doc.SketchManager.ActiveSketch).Name));
"""

SKETCH_OPEN = "is open for editing in SOLIDWORKS. Exit the sketch, then retry. Nothing was run."
REFUSED_SKETCH = "REFUSED: sketch 'Base profile' " + SKETCH_OPEN


def refused(tool, args):
    return [(tool, args), ("expect_error", True), ("expect", REFUSED_SKETCH)]


def runs(tool, args):
    return [(tool, args), ("expect_not", "REFUSED: sketch")]


STEPS = [
    ("note", "P36 needs the user at the SOLIDWORKS machine. Each >>> USER step waits for them; answer stop to end the run."),
    ("ask", "Save every document of yours that is open in SOLIDWORKS (File > Save All) and close what you do not need. Press Enter when done."),

    # ---------------------------------------------------------------- server A builds the scratch part; nothing of the user's is opened
    ("sw_session", {"action": "close", "name": PART, "discard": True}),
    ("sw_status", {}),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART, "overwrite": True}),
    ("expect_error", False),
    ("stop_on_error", True),
    ("sw_exec", {"code": BUILD}),
    ("expect", "Sketch 'Base profile': fully defined"),
    ("sw_session", {"action": "save"}),
    ("stop_on_error", False),
    ("sw_exec", {"code": SKETCH, "rebuild": False}),
    ("capture", ("p36_sk", r"^BASE PROFILE: (.*)$")),
    ("expect", "ACTIVE SKETCH: none"),

    # ---------------------------------------------------------------- the user opens the sketch
    ("ask", "In SOLIDWORKS, in p36_part's FeatureManager tree, expand 'Base', right-click 'Base profile' and choose Edit Sketch. "
            "Leave the sketch open and touch nothing else until asked. Press Enter when the sketch is open."),

    # Server A: every tool but sw_status and sw_dialog refuses, before anything runs (sw_guide and sw_api_docs read no model).
    ("note", "Refusals on server A. Each must say REFUSED and run nothing; none may change the user's open sketch."),
] + refused("sw_exec", {"code": 'print("this must not run");'}) + [
    ("expect", "Nothing was run."),
] + refused("sw_set_dimensions", {"values": {"plate_w@Base profile": 70}}) \
  + refused("sw_parameters", {"action": "set", "name": "plate_t", "value": 12}) \
  + refused("sw_parameters", {"action": "list"}) \
  + refused("sw_session", {"action": "save"}) \
  + refused("sw_session", {"action": "checkpoint"}) \
  + refused("sw_session", {"action": "restore"}) \
  + refused("sw_session", {"action": "list"}) \
  + refused("sw_export", {"path": STEP_OUT}) \
  + refused("sw_check", {"action": "health"}) \
  + refused("sw_inspect", {"sections": ["summary"]}) \
  + refused("sw_render", {}) \
  + refused("sw_changes", {"action": "show"}) + [
    ("sw_guide", {"topic": "iterate"}),
    ("expect_error", False),
    ("expect", "sw_guide iterate"),
] + runs("sw_dialog", {"action": "list"}) + runs("sw_api_docs", {"query": "ISketchManager.InsertSketch", "max_lines": 10}) + [
    ("note", "The '4.11 refused' lines: what the check read (ActiveSketch, GetEditStatus, GetRunningCommandInfo) for a UI-opened sketch."),
    ("log", 40),
    ("ask", "Look without clicking: is 'Base profile' still open for editing, unchanged (same lines, same dimensions)? "
            "Enter = yes; anything else: type what changed (stop ends the run)."),

    # ---------------------------------------------------------------- sw_status with the user's sketch open
    ("ask", "Next is sw_status, which reads the open documents and the active part's volume and box (Measure.Take) while your sketch "
            "is open. Untested with a sketch opened in the UI. Everything of yours saved? Enter to run it; stop to end here."),
    ("sw_status", {}),
    ("expect", "SKETCH OPEN FOR EDITING: 'Base profile' (FULLY DEFINED)"),
    ("ask", "Did SOLIDWORKS stay up and responsive, and is the sketch still open and unchanged? Enter = yes; or type what happened."),

    # ---------------------------------------------------------------- server R: the two read tools DESIGN 4.11 may allow
    ("server", "R", {"env": {"SWMCP_ALLOW_WHILE_SKETCH_OPEN": "sw_inspect,sw_render"}}),
    ("note", "Server R lets sw_inspect and sw_render run while a sketch is open (test only). Does reading the model disturb the user's sketch?"),
    ("ask", "Next: sw_inspect (summary, features, the sketch section of 'Base profile') with your sketch open. Enter to run; stop to end."),
    ("sw_inspect", {"sections": ["summary", "features"]}),
    ("expect_not", "REFUSED: sketch"),
    ("sw_inspect", {"sections": ["sketch"], "feature": "Base profile"}),
    ("sw_inspect", {"sections": ["sketches"]}),
    ("ask", "Did SOLIDWORKS stay up, and is the sketch still open and unchanged? Enter = yes; or type what happened."),
    ("ask", "Next: sw_render, which turns the view, takes an image and puts your view back, with your sketch open. Enter to run; stop to end."),
    ("sw_render", {}),
    ("expect_not", "REFUSED: sketch"),
    ("ask", "Did SOLIDWORKS stay up, is your view as it was, and is the sketch still open and unchanged? Enter = yes; or type what happened."),
    ("ask", "Next: sw_render of the sketch itself (D7: normal to it, without opening it; refused as an unknown argument if D7 is not built yet). Enter to run; stop to skip the rest."),
    ("sw_render", {"sketch": "Base profile"}),
    ("ask", "Did SOLIDWORKS stay up, and is the sketch still open and unchanged? Enter = yes; or type what happened."),
    ("log", 20),

    # ---------------------------------------------------------------- a PropertyManager page of the user's
    ("server", "A"),
    ("ask", "Exit the sketch now (Exit Sketch, top right of the graphics area), without changing it. Then start a Fillet (Insert > "
            "Features > Fillet/Round) and leave its PropertyManager page open with nothing selected. Enter when the Fillet page is open."),
    ("sw_parameters", {"action": "set", "name": "plate_t", "value": 12}),
    ("expect_error", True),
    ("expect", "REFUSED: a PropertyManager page is open in SOLIDWORKS"),
    ("expect", "Nothing was run."),
    ("sw_status", {}),
    ("expect", "ACTIVE COMMAND"),
    ("expect_not", "SKETCH OPEN FOR EDITING"),
    ("log", 10),
    ("ask", "Cancel the Fillet (the red X in its PropertyManager page). Enter when it is closed."),

    # ---------------------------------------------------------------- a new sketch of the user's
    ("ask", "Now a sketch of your own: click Front Plane in p36_part's tree, start a Sketch, draw one line anywhere, and leave the "
            "sketch open. Enter when it is open."),
    ("sw_status", {}),
    ("expect", "SKETCH OPEN FOR EDITING: 'Sketch"),
    ("expect", "(UNDER DEFINED)"),
    ("sw_exec", {"code": 'print("this must not run");'}),
    ("expect_error", True),
    ("expect", "REFUSED: sketch 'Sketch"),
    ("expect", SKETCH_OPEN),
    ("log", 10),
    ("ask", "Exit that sketch (Exit Sketch; keep it). Enter when it is closed."),

    # ---------------------------------------------------------------- afterwards: tools run again; 'Base profile' as it was
    ("sw_status", {}),
    ("expect_not", "SKETCH OPEN FOR EDITING"),
    ("expect_not", "ACTIVE COMMAND"),
    ("sw_exec", {"code": "return 1;", "rebuild": False}),
    ("expect_error", False),
    ("sw_exec", {"code": SKETCH, "rebuild": False}),
    ("expect", "BASE PROFILE: {p36_sk}"),
    ("expect", "ACTIVE SKETCH: none"),
    ("sw_inspect", {"sections": ["summary", "sketches"]}),
    ("sw_session", {"action": "close", "name": PART, "discard": True}),
    ("expect_error", False),
    RESTORE_STEP,
    ("ask", "Anything odd in SOLIDWORKS during the run (a flicker, a closed sketch, a dialog, a slow moment)? Type it, or Enter for nothing."),
    ("log", 30),
]
