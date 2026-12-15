# The motion study close guard (2026-12-15, Session.MotionCloseGuard). SOLIDWORKS 2027 SP0 crashed when its prompt "Update Initial
# Animation State" was answered after the document it belongs to had closed. SOLIDWORKS raises that prompt when a motion study is
# shown whose start keys no longer match the model (the model was changed on the Model tab after the study was keyed), and a
# document can be closed through the API while the prompt is open or about to open. The server therefore brings the Model tab
# forward before every close and answers the prompt No while the document is still open.
#  - an assembly of two pegs with a distance mate driven by the parameter gap; Motion Study 1 is shown and keyed (gap 30 mm at
#    2 s), then gap is changed on the Model tab and the study shown again: SOLIDWORKS asks, which is the state that crashed;
#  - server G (SWMCP_MOTION_CHECK_ONLY=1) runs the close guard without closing: it must report the prompt answered No, and the run
#    STOPS there when it does not (require), so a broken guard never reaches a real close in that state;
#  - the same state again, and the assembly really closed: no dialog is left behind;
#  - a study showing with nothing stale (a new study): the Model tab is brought forward and no prompt is answered;
#  - no study showing: the close says nothing about motion studies;
#  - a part with a study showing is restored from a checkpoint (restore closes it and opens it again).
# Not covered, on purpose: the prompt with no document open, which sw_dialog refuses to answer (reaching that state is the crash).
# Needs the in-process host (sw_session load_host). The files are scratch files this test makes again on each run.
import ntpath

from host import work

OUT = work("tests")
PEG = ntpath.join(OUT, "t38_peg.SLDPRT")
ASM = ntpath.join(OUT, "t38_motion.SLDASM")

PEG_BUILD = r"""
SkSketch s = Sk.Begin("Top Plane", "Peg sketch").For(Sk.Use.Boss);
SkCircle c = s.Circle(0, 0, 20); s.Coincident(c.Center, s.Origin); s.Dia(c, "peg_d", 20);
s.Close();
Ft.Extrude("Peg", "Peg sketch", Ft.Blind(30));
print("peg built");
"""

INSERT = r"""
Asm.Insert(@"__PEG__", "Peg A"); Asm.Insert(@"__PEG__", "Peg B", 40, 10, 0);
AsmComp pa = Asm.Comp("Peg A"), pb = Asm.Comp("Peg B");
Par.Set("gap", 10, "Peg B above Peg A");
Asm.Distance("Gap", pb.Plane("Top Plane"), pa.Plane("Top Plane"), 10, "gap", false);
doc.EditRebuild3();
print("pegs mated");
""".replace("__PEG__", PEG)

# Motion Study 1 shown, gap keyed to 30 mm at 2 s, the time bar back at 0: its start keys no longer match the model.
KEYS = r"""
dynamic msm = doc.Extension.GetMotionStudyManager();
dynamic ms = msm.GetMotionStudy("Motion Study 1");
ms.Activate(); ms.StudyType = 1; ms.SetDuration(5.0);
ms.SetTime(0.0);
ms.SetTime(2.0); Par.Expr("gap", "30mm"); doc.EditRebuild3();
print("calculate " + ms.Calculate());
ms.SetTime(0.0); doc.EditRebuild3();
print("study showing " + ms.IsActive);
"""
# The model changed on the Model tab, then the study shown again (its time bar is at 0 s from KEYS): its start keys no longer
# match, and SOLIDWORKS asks. Activate is the script's last call: the prompt is posted there in most runs, and a later call in the
# same script can open it inside the script, which then waits for an answer (seen 2026-12-15: three prompts inside one script, 120 s
# time limit). In some runs it opens inside Activate itself (1:53 pm PST the same day): stale() below answers it.
STALE = r"""
dynamic msm = doc.Extension.GetMotionStudyManager();
dynamic ms = msm.GetMotionStudy("Motion Study 1");
print("to Model " + msm.ActivateMotionStudy("Model"));
Par.Expr("gap", "__GAP__mm"); doc.EditRebuild3();
print("gap " + Par.Get("gap"));
ms.Activate();
print("study shown");
"""
NEW_STUDY = r"""
dynamic msm = doc.Extension.GetMotionStudyManager();
dynamic s2 = msm.CreateMotionStudy();
print("new study " + (s2 == null ? "none" : "showing " + s2.IsActive));
"""
NONE_SHOWING = r"""
dynamic msm = doc.Extension.GetMotionStudyManager();
int on = 0; foreach (object n in (object[])msm.GetMotionStudyNames()) { dynamic s = msm.GetMotionStudy((string)n); if (s.IsActive) on++; }
print("studies showing " + on);
"""

QUIET = {"render": False, "checkpoint": False, "rebuild": False}

PRESS_NO = ("sw_dialog", {"action": "press", "title": "Update Initial Animation State", "button": "No"})


def stale(gap):
    """The state that crashed: the study shown again after the model changed on the Model tab. SOLIDWORKS posts its prompt
    (it opens after the script) in most runs; in some it opens inside Activate and the script waits there. Then the prompt is
    answered No here, with its document open, and the script's result is read from sw_status."""
    return [
        ("stop_on_error", False),
        ("sw_exec", dict(QUIET, code=STALE.replace("__GAP__", gap), timeout_s=10)),
        ("when", "has not returned", PRESS_NO),
        ("when", "Pressed 'No'", ("sw_status", {"wait_s": 30})),
        ("stop_on_error", True),
        ("require", "study shown"), ("expect", "gap " + gap),
    ]


STEPS = [
    ("sw_session", {"action": "load_host"}), ("expect_error", False),
    ("stop_on_error", True),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_exec", {"code": PEG_BUILD, "render": False}), ("expect", "peg built"),
    ("sw_session", {"action": "save_as", "path": PEG, "overwrite": True}),
    ("sw_session", {"action": "close", "name": PEG, "discard": True}),
    ("expect_not", "motion stud"),

    ("sw_session", {"action": "new", "kind": "assembly"}),
    ("sw_session", {"action": "save_as", "path": ASM, "overwrite": True}),
    ("sw_exec", {"code": INSERT, "render": False}), ("expect", "pegs mated"),
    ("sw_session", {"action": "save"}),

    # The state that crashed, and the guard alone on server G: nothing is closed.
    ("sw_exec", dict(QUIET, code=KEYS)), ("expect", "study showing True"),
] + stale("10") + [
    ("sleep", 3),   # a posted prompt opens 0.2 to 1 s after the script
    ("sw_dialog", {}),
    ("when", "Update Initial Animation State", ("expect", "Answer it only while its document is open")),
    ("server", "G", {"env": {"SWMCP_MOTION_CHECK_ONLY": "1"}}),
    ("sw_session", {"action": "close", "name": ASM, "discard": True}),
    ("require", "was answered No"),
    ("expect", "Motion check only, t38_motion"),
    ("expect", "the Model tab was brought forward before the close"),
    ("server", "G", {"stop": True}),
    ("server", "A"),
    ("sw_dialog", {}), ("require", "No standard dialogs are open"),
    ("sw_exec", dict(QUIET, code=NONE_SHOWING)), ("require", "studies showing 0"),
    ("sw_dialog", {}), ("require", "No standard dialogs are open"),

    # The same state again, and the real close.
] + stale("20") + [
    ("sw_session", {"action": "close", "name": ASM, "discard": True}),
    ("expect", "Closed t38_motion"),
    ("expect", "the Model tab was brought forward before the close"),
    ("expect", "was answered No"),
    ("sw_dialog", {}), ("require", "No standard dialogs are open"),
    ("sw_status", {}), ("expect_not", "OPEN DIALOG"),

    # A study showing with nothing stale: the tab is changed, no prompt comes.
    ("sw_session", {"action": "open", "path": ASM}),
    ("sw_exec", dict(QUIET, code=NONE_SHOWING)), ("expect", "studies showing 0"),   # a document opens on its Model tab
    ("sw_exec", dict(QUIET, code=NEW_STUDY)), ("expect", "new study showing True"),
    ("sw_session", {"action": "close", "name": ASM, "discard": True}),
    ("expect", "Closed t38_motion"),
    ("expect", "the Model tab was brought forward before the close"),
    ("expect_not", "answered No"),
    ("sw_dialog", {}), ("require", "No standard dialogs are open"),

    # No study showing: nothing about motion studies.
    ("sw_session", {"action": "open", "path": ASM}),
    ("sw_session", {"action": "close", "name": ASM, "discard": True}),
    ("expect", "Closed t38_motion"),
    ("expect_not", "motion stud"),

    # A part with a study showing, restored from a checkpoint (closed and opened again).
    ("sw_session", {"action": "open", "path": PEG, "read_only": False}),
    ("sw_session", {"action": "checkpoint", "label": "before study"}),
    ("sw_exec", dict(QUIET, code=NEW_STUDY)), ("expect", "new study showing True"),
    ("sw_session", {"action": "restore", "name": "before study", "render": False}),
    ("expect_error", False),
    ("sw_dialog", {}), ("require", "No standard dialogs are open"),
    ("sw_exec", dict(QUIET, code=NONE_SHOWING)), ("expect", "studies showing 0"),
    ("sw_session", {"action": "close", "name": PEG, "discard": True}),
    ("sw_status", {}), ("expect_not", "OPEN DIALOG"),
]
