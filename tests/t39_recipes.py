# t39: every build script in docs/guide/recipes.md (sw_guide recipes) runs as written, and the parts follow the modeling rules: each
# sketch fully defined, health clean, recipe 1's volume as the page states, and no dimension driven by an expression except the
# sheet-metal radius placeholder. The scripts are read from the page itself (each recipe's lines ending in ';'), so the guide
# cannot drift from what passes. Scratch parts in <work_dir>\tests, created by this test and closed at the end.
import os
import re

from host import work  # work_dir from tests/host.py; the folder is made on Windows only
OUT = work("tests")
HERE = os.path.dirname(os.path.abspath(__file__))
PAGE = open(os.path.join(HERE, "..", "docs", "guide", "recipes.md"), encoding="utf-8").read()


def recipe(n):
    m = re.search(r"^%d\. .*?(?=^\d+\. |\Z)" % n, PAGE, re.S | re.M)
    if not m:
        raise SystemExit("recipe %d not found in recipes.md" % n)
    lines = [ln.strip() for ln in m.group(0).splitlines()[1:]]
    return "\n".join(ln for ln in lines if ln.endswith(";"))


CHECK = 'Expect.FullyDefined(); Expect.Healthy(); Expect.Bodies(1);'

STEPS = []
for n, name, extra in [
    (1, "t39_bracket", ['("expect", "volume 18663.562 -> 18285.0222 mm3")', '("expect", "Feature \'End chamfer\' [Chamfer]: 0.5 mm x 45 deg on 4 edges")']),
    (2, "t39_plate", ['("expect", "2 x 30 mm along model -Z")']),
    (3, "t39_cbore", ['("expect", "4 counterbored M3 holes at 4 points, clearance 3.4, counterbore 6.2 x 3.2")']),
    (4, "t39_sheet", ['("expect", "Edge flange \'Right flange\'")']),
]:
    path = os.path.join(OUT, name + ".SLDPRT")
    STEPS += [
        ("sw_session", {"action": "close", "name": name, "discard": True}),   # a leftover from an earlier run, if any
        ("sw_session", {"action": "new", "kind": "part"}),
        ("sw_session", {"action": "save_as", "path": path, "overwrite": True}),
        ("expect_error", False),
        ("sw_exec", {"code": recipe(n), "timeout_s": 300}),
        ("expect_error", False),
        ("expect_not", "ROLLED BACK"),
    ] + [eval(x) for x in extra] + [
        ("sw_exec", {"code": CHECK}),
        ("expect_error", False),
        ("expect", "EXPECT ok: HEALTH: clean ("),
        ("expect_not", "EXPECT FAILED"),
        ("sw_parameters", {}),
        ("expect_error", False),
        ("sw_session", {"action": "close", "name": path, "discard": True}),
    ]

# R23 (b): a sketch dimension driven by an equation of two parameters is a health NOTE; unbound to a plain value it is not.
EQ = os.path.join(OUT, "t39_equation.SLDPRT")
EQ_BUILD = r"""
Par.Set("plate_t", 4, note: "plate thickness"); Par.Set("lip", 3, note: "lip height");
SkSketch s = Sk.Begin("Front Plane", "Step profile").For(Sk.Use.Boss);
SkPath p = s.Polyline(true, 0, 0, 40, 0, 40, 7, 0, 7);
s.Coincident(p.First, s.Origin);
s.Length(p.Lines[0], "step_w", 40);
s.Length(p.Lines[1], "step_h", 7).Bind("\"plate_t\" + \"lip\"");
s.Close();
Ft.Extrude("Step", "Step profile", Ft.Blind(10));
"""
STEPS += [
    ("sw_session", {"action": "close", "name": "t39_equation", "discard": True}),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": EQ, "overwrite": True}),
    ("sw_exec", {"code": EQ_BUILD}),
    ("expect_error", False),
    ("sw_check", {"action": "health"}),
    ("expect", "NOTE R23"),
    ("expect", "step_h (7 mm) is driven by an equation of 2 parameters"),
    ("expect", "keep the equation only if the user asked for it"),
    ("sw_parameters", {"action": "unbind", "dimension": "step_h@Step profile"}),   # a plain value again: the rule's fix
    ("expect_error", False),
    ("sw_check", {"action": "health"}),
    ("expect_not", "is driven by an equation"),
    ("sw_session", {"action": "close", "name": EQ, "discard": True}),
]
