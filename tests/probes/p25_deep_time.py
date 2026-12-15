# P25 (docs/DESIGN.md section 6, Phase 3; D5a lib/Track.cs, D5b src/Changes.cs): what the change tracking costs on a real part, the
# dock rear block, read only. Decides
#   - the deep snapshot's time (every feature's D2 line, every dimension, equation and sketch fingerprint, bodies, mass properties)
#     and the cheap stamp's time (Track.Stamp: document update stamp, configuration, file time, the tree's ids, names and types,
#     equations), from sw_changes timing, twice (cold, then warm);
#   - whether the stamp gate holds: with nothing changed, the stamp matches the snapshot's, so a tracked call costs the stamp only
#     (SWMCP_TRACK unset) instead of a deep read (SWMCP_TRACK=deep) or nothing (SWMCP_TRACK=off). The same sw_inspect summary and
#     sw_check health run on three servers, one per mode; drive.py prints each call's time. If the gated call is not close to the
#     untracked one, the gate needs to be cheaper (DESIGN: feature count and names, GetUpdateStamp, equation count);
#   - the snapshot's JSON size and parse time, and that the JSON round trip gives back the same snapshot;
#   - whether a deep read of this part changes anything SOLIDWORKS reports as unsaved (the part is opened read-only and closed with
#     discard; sw_session close refuses a user's file with unsaved changes, so the close line says it).
# The block is a file only some hosts have: set SWMCP_DOCK_REAR to a copy of dock2-v39-rear-block-sw.SLDPRT in this host's work_dir
# (as P18 and P66 do with SWMCP_DOCK_BLOCK); without it the probe prints SKIP and runs nothing. It is never saved or changed: only
# reading tools run on it (sw_changes, sw_inspect, sw_check health); no sw_exec, no user_file_ok. The default server writes its
# snapshot to %LOCALAPPDATA%\sw-mcp\snapshots, the server's own folder, not next to the part. The user need not be present; the block
# must not be open in SOLIDWORKS when the probe starts (the probe closes it at the end).
# Targets are printed, not counted: open within 60 s, a gated sw_inspect summary within 2 s.
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import common  # noqa: E402,F401  (puts tests/ on sys.path)
from host import need  # noqa: E402

BLOCK = need("SWMCP_DOCK_REAR", "P25 dock rear block")


def timed(server, label):
    """The same two reading calls on one server, each between a mark and a printed target."""
    return [
        ("mark", label + " inspect"),
        ("sw_inspect", {"sections": ["summary"]}),
        ("target_within", (label + " inspect", 2)),
        ("expect_error", False),
        ("expect_not", "CHANGED IN SOLIDWORKS SINCE"),
        ("mark", label + " inspect again"),
        ("sw_inspect", {"sections": ["summary"]}),
        ("target_within", (label + " inspect again", 2)),
        ("mark", label + " health"),
        ("sw_check", {"action": "health"}),
        ("target_within", (label + " health", 60)),
        ("expect_error", False),
    ]


STEPS = []
if BLOCK:
    STEPS = [
        ("server", "P25"),
        ("note", "Server P25 tracks (SWMCP_TRACK unset): the open takes the first snapshot (or reports changes since an earlier run's)."),
        ("mark", "open"),
        ("sw_session", {"action": "open", "path": BLOCK, "read_only": True}),  # read-only on purpose: the work_dir copy may be one this server created (P18)
        ("target_within", ("open", 60)),
        ("expect_error", False),
        ("expect", "read-only"),

        ("note", "Cold, then warm: stamp, deep snapshot, diff, JSON write and parse, round trip; the stamp should match the snapshot's."),
        ("sw_changes", {"action": "show", "timing": True}),
        ("expect_error", False),
        ("expect_re", r"^timing: stamp \d+ ms, deep snapshot \d+ ms \("),
        ("expect", "JSON round trip: same"),
        ("expect", "stamp matches the snapshot's"),
        ("sw_changes", {"action": "show", "timing": True}),
        ("expect", "Nothing changed in "),
        ("expect", "stamp matches the snapshot's"),
    ] + timed("P25", "gated") + [

        ("note", "Server P25deep (SWMCP_TRACK=deep): every tracked call reads the part in full, no stamp gate."),
        ("server", "P25deep", {"env": {"SWMCP_TRACK": "deep"}}),
    ] + timed("P25deep", "deep") + [

        ("note", "Server P25off (SWMCP_TRACK=off): no tracking at all, the baseline for the two above."),
        ("server", "P25off", {"env": {"SWMCP_TRACK": "off"}}),
    ] + timed("P25off", "untracked") + [
        ("sw_changes", {"action": "show"}),
        ("expect", "Change tracking is off in this server (SWMCP_TRACK=off)"),

        ("server", "P25deep", {"env": {"SWMCP_TRACK": "deep"}, "stop": True}),
        ("server", "P25off", {"env": {"SWMCP_TRACK": "off"}, "stop": True}),
        ("server", "P25"),
        ("note", "Nothing above writes to the part: the close below is refused if SOLIDWORKS says it has unsaved changes."),
        ("sw_session", {"action": "close", "name": BLOCK, "discard": True}),
        ("expect_error", False),
    ]
