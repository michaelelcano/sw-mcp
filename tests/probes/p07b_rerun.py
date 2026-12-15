# Re-runs p07's cut and primitive steps on the open p07_phase2 part.
import os, runpy
os.environ["P07_KEEP"] = "1"
P = runpy.run_path(os.path.join(os.path.dirname(os.path.abspath(__file__)), "p07_phase2.py"))
STEPS = [
    ("sw_session", {"action": "activate", "name": "p07_phase2"}),
    ("sw_exec", {"code": P["PRIMS"], "members": P["M"], "timeout_s": 60}),
    P["RESTORE_STEP"],
    ("sw_inspect", {"sections": ["features"]}),
    ("sw_session", {"action": "save"}),
]
