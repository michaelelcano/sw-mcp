# P77b (2026-12-12): s.Close(allowUnderDefined) on a sketch of two free arcs failed in Missing's Prune ("could not put back the
# trial relation for A0.1 centre ... swings about its end") on the fixes build (P77). Run with the installed build (the last commit)
# to see whether the failure is older than the fixes, then again with TraceMissing to see the trial SOLIDWORKS would not take back.
ARCS = r"""
SkSketch s = Sk.Begin("Front Plane", "probe arcs");
SkArc a = s.Arc(0, 0, 10, 0, 0, 10, true);
SkArc b = s.Arc(30, 0, 40, 0, 30, -10, false);
s.Close(allowUnderDefined: "probe");
"""

STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("capture", ("p", r"New part from [^:]+: (.+?) \(part")),
    ("expect_error", False),
    ("sw_exec", {"code": ARCS}),
    ("sw_exec", {"code": "Sk.TraceMissing = true;\n" + ARCS}),
    ("sw_session", {"action": "close", "name": "{p}", "discard": True}),
]
