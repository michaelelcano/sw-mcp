# P68: what clears the selection between an sw_exec with keep_selection_after and the next call (t13 step 18, 2026-12-11:
# "Selected objects: 0" on the Phase 3 build, where Phase 2 kept it). One face is selected each time; the selection is read
# inside the next script and with sw_inspect. Run it twice: as is, and with SWMCP_TRACK=off in the environment (no D5b compare).
# Uses t13's bracket (server-created, in the tests work folder); it is closed without saving.
import ntpath

from host import work

BRACKET = ntpath.join(work("tests"), "t13_bracket.SLDPRT")

SELECT = r"""
IFace2 f = Pick.Face(-1, 0, 0);
bool ok = ((IEntity)f).Select4(false, null);
print("P68 selected " + ok + ", count " + ((ISelectionMgr)doc.SelectionManager).GetSelectedObjectCount2(-1));
"""
COUNT = r"""
print("P68 count now " + ((ISelectionMgr)doc.SelectionManager).GetSelectedObjectCount2(-1));
"""

STEPS = [
    ("sw_session", {"action": "open", "path": BRACKET, "read_only": False}),
    ("expect_error", False),
    # A: no checkpoint
    ("sw_exec", {"code": SELECT, "keep_selection_after": True, "checkpoint": False}),
    ("sw_exec", {"code": COUNT, "keep_selection": True, "checkpoint": False}),
    ("sw_inspect", {"sections": ["selection"]}),
    # B: with the checkpoint (default)
    ("sw_exec", {"code": SELECT, "keep_selection_after": True}),
    ("sw_exec", {"code": COUNT, "keep_selection": True, "checkpoint": False}),
    ("sw_inspect", {"sections": ["selection"]}),
    # C: select, then sw_inspect straight away
    ("sw_exec", {"code": SELECT, "keep_selection_after": True, "checkpoint": False}),
    ("sw_inspect", {"sections": ["selection"]}),
    ("sw_session", {"action": "close", "name": "t13_bracket", "discard": True}),
]
