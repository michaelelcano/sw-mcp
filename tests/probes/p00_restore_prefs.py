# THE PARALLELS VM'S ONE-OFF: never run it on another host (it forces the values that install had; docs/DESIGN.md V1). Other hosts use
# common.py's RESTORE_STEP, which puts back only values recorded on the same host.
# Restore the preferences p02 left changed when SOLIDWORKS faulted at 11:59 am PST 2026-12-11 (its finally block never ran):
# toggles 10 swInputDimValOnCreate, 100 swSketchOverdefiningDimsPromptToSetState, 101 swSketchOverdefiningDimsSetDrivenByDefault were
# True before; the sketch manager's AddToDB / AutoInference were False / True.
CODE = r'''
foreach (int t in new int[] { 10, 100, 101 }) { bool was = app.GetUserPreferenceToggle(t); app.SetUserPreferenceToggle(t, true); print("toggle " + t + ": " + was + " -> " + app.GetUserPreferenceToggle(t)); }
ISketchManager sm = doc.SketchManager; print("AddToDB " + sm.AddToDB + ", AutoInference " + sm.AutoInference + ", AutoSolve " + sm.AutoSolve + ", active sketch " + (sm.ActiveSketch != null));
sm.AddToDB = false; sm.AutoInference = true; print("now AddToDB " + sm.AddToDB + ", AutoInference " + sm.AutoInference);
'''
STEPS = [("sw_exec", {"code": CODE})]
