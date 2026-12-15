# T5 rough takeover (docs/DESIGN.md section 8, Phase 3; FR1; A9, D5b, D8, K1, R24, P24). Server A builds t18's bracket (the bracket
# brief's L, fillet and chamfer; holes and slots left out, the rib is clear of them), saves it and delivers it (G3) to
# projects\_sw-mcp-tests on the engineering share. Server B, started as the user (SWMCP_TRACK=read: it writes no snapshot), draws
# t18's rough outline on the delivered part with raw API calls in one sw_exec script through the in-process host (the user's drawing:
# six segments joined end to end, open by 1.2 mm, 0.8 mm under the upright's top edge, default name).
# A saves his drawing into the delivered file before adopting it (he would have saved it; B, as the user, does not save a file it did
# not create). Pass when:
#   - A's next call begins with CHANGED IN SOLIDWORKS SINCE and names the new sketch, its plane, "open chain" and "not used";
#   - sw_inspect sketch detail adopt reads it (the gap, the tilted line, the edge it is near) and sw_render sketch shows it;
#   - t18's adopt script runs on an automatic checkpoint (K1): 'Rib profile' closes fully defined, every dimension bound, no auto_;
#     'Rib' builds to the exact volume; his sketch is kept as 'Rough rib' with the fingerprint D8 printed before the script;
#   - sw_check health is clean with one INFO (R24, unchanged since it was kept);
#   - sw_session restore to that checkpoint brings back the rough-only state: his sketch under its own name with the same
#     fingerprint, no rib, the volume as delivered;
#   - after A restarts, sw_changes show reports nothing new.
# The one- or two-line reading a session states before building is judged by the user in T4, not here. Needs the in-process host,
# Pick.EdgeAt (lib/Pick.cs) and K1's automatic checkpoint. Scratch part in <work_dir>\tests, delivered copy on the share
# (tests/host.py), which deliver opens in place of the scratch part; it is closed at the end discarding changes, and the file is
# left on the share as last saved (with his rough sketch).
import ntpath

import host  # tests/host.py: work_dir and the share root on this host
from host import work
from t18_rough import ADOPT, BUILD, HIS_SKETCH, N, V0, V1, adopt_checks, health_checks, read_checks

OUT = work("tests")
SCRATCH = ntpath.join(OUT, "T5_bracket.SLDPRT")
DELIVERED = host.SHARE + r"projects\_sw-mcp-tests\T5_bracket.SLDPRT"

STEPS = [
    ("server", "A"),
    # leftovers from an earlier run that stopped part way, if any (not checked: usually none is open)
    ("sw_session", {"action": "close", "name": DELIVERED, "discard": True}),
    ("sw_session", {"action": "close", "name": SCRATCH, "discard": True}),

    # ---------------------------------------------------------------- A builds and delivers
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": SCRATCH, "overwrite": True}),
    ("expect_error", False),
    ("stop_on_error", True),
    ("sw_exec", {"code": BUILD}),
    ("expect", "Sketch 'L profile': fully defined"),
    ("sw_session", {"action": "save"}),
    ("sw_session", {"action": "deliver", "path": DELIVERED, "overwrite": True}),
    ("expect", "Delivered T5_bracket"),
    ("stop_on_error", False),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "volume %s mm3" % N(V0)),
    ("expect_not", "CHANGED IN SOLIDWORKS SINCE"),

    # ---------------------------------------------------------------- B, as the user, draws the rough outline
    ("server", "B", {"as_user": True}),
    ("sw_exec", {"code": HIS_SKETCH, "checkpoint": False, "render": False}),
    ("expect_error", False),
    ("expect_re", r"^ROUGH: \S+ 6 segments 8 points$"),
    ("capture", ("rough", r"^ROUGH: (\S+) ")),

    # ---------------------------------------------------------------- A's next call names it
    ("server", "A"),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect_error", False),
    ("expect_re", r"\ACHANGED IN SOLIDWORKS SINCE "),
    ("expect", "new sketch '{rough}' on Front Plane: UNDER DEFINED, 6 segments, 1 open chain, not used by a feature "
               "(read it with sw_inspect sketch detail adopt)"),

    # ---------------------------------------------------------------- the reading
    ("sw_inspect", {"sections": ["sketch"], "feature": "{rough}", "detail": "adopt"}),
] + read_checks() + [
    ("capture", ("t5_fp", r"fingerprint ([0-9a-f]{16})\.")),
    ("sw_render", {"sketch": "{rough}"}),
    ("expect_error", False),
    # his drawing saved into the delivered file, as he would save it: the checkpoint below is then a copy of the open part with his
    # sketch in it, not M17's copy of the file as delivered (which has no sketch to restore to)
    ("sw_session", {"action": "save"}),
    ("expect_error", False),

    # ---------------------------------------------------------------- the takeover, on an automatic checkpoint
    ("sw_exec", {"code": ADOPT}),
    ("capture", ("t5_cp", r"^Checkpoint (\d+) \(")),
    ("expect_not", "the saved file as it was before the open changes were saved into it"),
] + adopt_checks("t5_fp") + [
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "volume %s mm3" % N(V1)),
    ("sw_check", {"action": "health"}),
] + health_checks("t5_fp") + [

    # ---------------------------------------------------------------- back to the rough-only state
    ("sw_session", {"action": "restore", "name": "{t5_cp}"}),
    ("expect_error", False),
    ("sw_inspect", {"sections": ["features"]}),
    ("expect", "{rough}"),
    ("expect_not", "Rib profile"),
    ("expect_not", "Rough sketches"),
    ("sw_inspect", {"sections": ["sketch"], "feature": "{rough}", "detail": "adopt"}),
] + read_checks() + [
    ("expect", "fingerprint {t5_fp}."),
    ("sw_inspect", {"sections": ["summary"]}),
    ("expect", "volume %s mm3" % N(V0)),

    # ---------------------------------------------------------------- A restarts: nothing new
    ("server", "A", {"restart": True}),
    ("sw_changes", {"action": "show"}),
    ("expect_error", False),
    ("expect", "Nothing changed in T5_bracket"),

    # ---------------------------------------------------------------- done: close what this test made
    ("sw_session", {"action": "close", "name": DELIVERED, "discard": True}),
    ("expect_error", False),
]

# Without an engineering share (share_root) this test has nothing to run: it skips, and says so.
if not host.need_share("T5 (it delivers the bracket to the engineering share)"):
    STEPS = []
