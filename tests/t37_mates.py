# Phase 12 MR10 and MR11 (2026-12-14): the new assembly mates and the rule that a mate never takes a fillet, chamfer or pattern-copy
# face. Three scratch parts as in PROBES P99: a base 80 x 10 x 40 with a 10 mm hole at x = 25, a tab 20 x 10 x 10 with a 2 mm fillet
# on one vertical edge, and a pin 10 x 30; every face used is named in its part. In an assembly beside them:
#  - Asm.Width centres a tab between the base's end faces (x = 0); Asm.ProfileCenter places a tab fully on the base's top face;
#    Asm.Symmetric mirrors two tabs about the base's Right Plane (and refuses two component planes); Asm.Tangent lays a pin on the
#    top face (and refuses two flat faces); Asm.Perpendicular; Asm.Concentric with lockRotation leaves the pin sliding along Y only;
#    Asm.DistanceLimit and Asm.AngleLimit report their range (and refuse a value outside it);
#  - R34: Asm.Coincident to the tab's fillet face is refused; a concentric mate to it made outside the library is an ERROR A4 in
#    sw_check health.
# Needs the in-process host (sw_session load_host). Everything is closed with discard at the end; the files are scratch files this
# test makes again on each run.
import ntpath

from host import work

OUT = work("tests")
BASE = ntpath.join(OUT, "t37_base.SLDPRT")
TAB = ntpath.join(OUT, "t37_tab.SLDPRT")
PIN = ntpath.join(OUT, "t37_pin.SLDPRT")
ASM = ntpath.join(OUT, "t37_asm.SLDASM")

BASE_BUILD = r"""
SkSketch s = Sk.Begin("Top Plane", "Base sketch").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 80, 40); s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "base_w", 80); s.Length(r.Left, "base_d", 40);
SkCircle h = s.Circle(25, 0, 10); s.Horizontal(h.Center, s.Origin); s.Dia(h, "hole_d", 10); s.Dist(h.Center, s.Ref("Right Plane"), "hole_x", 25);
s.Close();
Ft.Extrude("Base", "Base sketch", Ft.Blind(10));
Pick.Name(Pick.Face(0, 1, 0), "Base top"); Pick.Name(Pick.Face(-1, 0, 0), "Base left"); Pick.Name(Pick.Face(1, 0, 0), "Base right");
Pick.Name(Pick.CylFaces("Base", 1)[0], "Hole wall");
print("named base faces");
"""
TAB_BUILD = r"""
SkSketch s = Sk.Begin("Top Plane", "Tab sketch").For(Sk.Use.Boss);
SkRect r = s.CenterRect(0, 0, 20, 10); s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "tab_w", 20); s.Length(r.Left, "tab_d", 10);
s.Close();
Ft.Extrude("Tab", "Tab sketch", Ft.Blind(10));
Ft.Fillet("Tab round", Pick.EdgeAt(10, 5, 5), 2);
Pick.Name(Pick.Face(-1, 0, 0), "Tab left"); Pick.Name(Pick.Face(1, 0, 0), "Tab right"); Pick.Name(Pick.Face(0, -1, 0), "Tab bottom");
Pick.Name(Pick.CylFaces("Tab round", 1)[0], "Tab round face");
print("named tab faces");
"""
PIN_BUILD = r"""
SkSketch s = Sk.Begin("Top Plane", "Pin sketch").For(Sk.Use.Boss);
SkCircle c = s.Circle(0, 0, 10); s.Coincident(c.Center, s.Origin); s.Dia(c, "pin_d", 10);
s.Close();
Ft.Extrude("Pin", "Pin sketch", Ft.Blind(30));
Pick.Name(Pick.CylFaces("Pin", 1)[0], "Pin side");
print("named pin faces");
"""

INSERT = r"""
Asm.Insert(@"__BASE__", "Base");
Asm.Insert(@"__TAB__", "Tab W", 10, 30, 0); Asm.Insert(@"__TAB__", "Tab PC", 10, 30, 30);
Asm.Insert(@"__TAB__", "Tab S1", -20, 30, -30); Asm.Insert(@"__TAB__", "Tab S2", 30, 30, -30);
Asm.Insert(@"__PIN__", "Pin T", -60, 30, 0); Asm.Insert(@"__PIN__", "Pin P", -60, 30, 40);
Asm.Insert(@"__PIN__", "Pin C", 25, 30, 0); Asm.Insert(@"__PIN__", "Pin D", 60, 30, 40);
Asm.Insert(@"__TAB__", "Tab A", 60, 30, -40); Asm.Insert(@"__TAB__", "Tab F", 25, 40, 0);
Asm.Insert(@"__TAB__", "Tab G", -25, 40, 15); Asm.Insert(@"__TAB__", "Tab H", -25, 40, -15);
Asm.Insert(@"__PIN__", "Pin U", 25, 60, 0); Asm.Insert(@"__PIN__", "Pin V", 25, 100, 0);
"""

# 2026-12-15 (found on a 20-part articulated test assembly): a concentric mate with a named face at either end keeps the part pointing the way it points
# (Pin U as inserted, Pin V turned upside down first: each keeps its own way up); a distance mate between two faces that look at
# each other (opposed); a coincident mate between two faces says when they end up flush; a limit mate that is all that holds a
# motion is reported as moving within its range, not as plain "fully placed".
FACES = r"""
AsmComp b = Asm.Comp("Base");
Func<string, double[]> X = n => (double[])((IMathTransform)AsmRead.FindComp(doc, n).Transform2).ArrayData;
IComponent2 pv = AsmRead.FindComp(doc, "Pin V");
double[] up = X("Pin V"); up[0] = 1; up[1] = 0; up[2] = 0; up[3] = 0; up[4] = -1; up[5] = 0; up[6] = 0; up[7] = 0; up[8] = -1;   // half a turn about X
pv.Transform2 = (MathTransform)((IMathUtility)app.GetMathUtility()).CreateTransform(up); doc.EditRebuild3();
print("Pin V before: y axis " + Ctx.N(X("Pin V")[4]));
Asm.Concentric("Pin U in hole", Asm.Comp("Pin U").Face("Pin side"), b.Face("Hole wall"));
Asm.Concentric("Pin V in hole", Asm.Comp("Pin V").Face("Pin side"), b.Face("Hole wall"));
print("Pin U y axis " + Ctx.N(X("Pin U")[4]) + ", Pin V y axis " + Ctx.N(X("Pin V")[4]));
Asm.Distance("Tab G over base", Asm.Comp("Tab G").Face("Tab bottom"), b.Face("Base top"), 5, opposed: true);
print("Tab G y " + Ctx.N(X("Tab G")[10] * 1000) + ", y axis " + Ctx.N(X("Tab G")[4]));
Asm.Coincident("Tab H flush", Asm.Comp("Tab H").Face("Tab bottom"), b.Face("Base top"));
Asm.DeleteMate("Tab H flush");
Asm.Coincident("Tab H seated", Asm.Comp("Tab H").Face("Tab bottom"), b.Face("Base top"), flip: true);
print("Tab H y " + Ctx.N(X("Tab H")[10] * 1000) + ", y axis " + Ctx.N(X("Tab H")[4]));
// Pin D: three plane mates, one of them the limit, so the limit is all that holds its travel along Y
Asm.Coincident("Pin D on X", Asm.Comp("Pin D").Plane("Right Plane"), b.Plane("Right Plane"));
Asm.Coincident("Pin D on Z", Asm.Comp("Pin D").Plane("Front Plane"), b.Plane("Front Plane"));
"""

MATES = r"""
AsmComp b = Asm.Comp("Base");
Asm.Width("Tab W centred", b.Face("Base left"), b.Face("Base right"), Asm.Comp("Tab W").Face("Tab left"), Asm.Comp("Tab W").Face("Tab right"));
print("Tab W x " + Ctx.N(((double[])((IMathTransform)AsmRead.FindComp(doc, "Tab W").Transform2).ArrayData)[9] * 1000));
Asm.ProfileCenter("Tab PC on base", Asm.Comp("Tab PC").Face("Tab bottom"), b.Face("Base top"));
try { Asm.Symmetric("Planes symmetric", Asm.Comp("Tab S1").Plane("Right Plane"), Asm.Comp("Tab S2").Plane("Right Plane"), b.Plane("Right Plane")); } catch (__ScriptFail e) { print("refused: " + e.Message); }
Asm.Symmetric("Tabs symmetric", Asm.Comp("Tab S1").Face("Tab right"), Asm.Comp("Tab S2").Face("Tab left"), b.Plane("Right Plane"));
print("S1 x " + Ctx.N(((double[])((IMathTransform)AsmRead.FindComp(doc, "Tab S1").Transform2).ArrayData)[9] * 1000) + ", S2 x " + Ctx.N(((double[])((IMathTransform)AsmRead.FindComp(doc, "Tab S2").Transform2).ArrayData)[9] * 1000));
try { Asm.Tangent("Flat tangent", Asm.Comp("Pin T").Plane("Top Plane"), b.Face("Base top")); } catch (__ScriptFail e) { print("refused: " + e.Message); }
Asm.Tangent("Pin T on base", Asm.Comp("Pin T").Face("Pin side"), b.Face("Base top"));
Asm.Perpendicular("Pin P upright", Asm.Comp("Pin P").Plane("Top Plane"), b.Plane("Right Plane"));
Asm.Concentric("Pin C in hole", Asm.Comp("Pin C").Face("Pin side"), b.Face("Hole wall"), lockRotation: true);
try { Asm.DistanceLimit("Bad travel", Asm.Comp("Pin D").Plane("Top Plane"), b.Plane("Top Plane"), 40, 10, 30); } catch (__ScriptFail e) { print("refused: " + e.Message); }
Asm.DistanceLimit("Pin D travel", Asm.Comp("Pin D").Plane("Top Plane"), b.Plane("Top Plane"), 20, 10, 30);
Asm.AngleLimit("Tab A swing", Asm.Comp("Tab A").Plane("Front Plane"), b.Plane("Front Plane"), 30, 0, 90);
"""

FILLET = r"""
AsmComp b = Asm.Comp("Base");
try { Asm.Coincident("Round on top", Asm.Comp("Tab F").Face("Tab round face"), b.Face("Base top")); } catch (__ScriptFail e) { print("refused: " + e.Message); }
// the same face mated outside the library, as a user might in SOLIDWORKS
IAssemblyDoc asm = (IAssemblyDoc)doc;
IConcentricMateFeatureData d = (IConcentricMateFeatureData)asm.CreateMateData((int)SolidWorks.Interop.swconst.swMateType_e.swMateCONCENTRIC);
d.EntitiesToMate = new DispatchWrapper[] { new DispatchWrapper(Asm.Comp("Tab F").Face("Tab round face").Entity), new DispatchWrapper(b.Face("Hole wall").Entity) };
d.MateAlignment = 2;
IFeature f = asm.CreateMate(d) as IFeature; f.Name = "Round in hole"; doc.EditRebuild3();
print("raw mate " + f.Name);
"""


def code(s):
    return s.replace("__BASE__", BASE).replace("__TAB__", TAB).replace("__PIN__", PIN)


STEPS = [("sw_session", {"action": "load_host"}), ("expect_error", False)]
for path, build, said in ((BASE, BASE_BUILD, "named base faces"), (TAB, TAB_BUILD, "named tab faces"), (PIN, PIN_BUILD, "named pin faces")):
    STEPS += [("sw_session", {"action": "new", "kind": "part"}),
              ("sw_exec", {"code": build, "render": False}), ("expect", said),
              ("sw_session", {"action": "save_as", "path": path, "overwrite": True}), ("expect_error", False),
              ("sw_session", {"action": "close", "name": path, "discard": True})]
STEPS += [
    ("sw_session", {"action": "new", "kind": "assembly"}),
    ("sw_session", {"action": "save_as", "path": ASM, "overwrite": True}),
    ("expect_error", False),
    ("sw_exec", {"code": code(INSERT), "render": False}),
    ("expect_error", False),

    ("sw_exec", {"code": MATES, "render": False}),
    ("expect_error", False),
    ("expect", "Mate 'Tab W centred': width, Tab W face 'Tab left' to Base face 'Base left'."),
    ("expect", "Tab W x 0"),
    ("expect", "Mate 'Tab PC on base': profile center, Tab PC face 'Tab bottom' to Base face 'Base top'. Tab PC is fully placed."),
    ("expect", "refused: Asm.Symmetric 'Planes symmetric': SOLIDWORKS makes no symmetric mate from two component planes (PROBES P99)"),
    ("expect", "Mate 'Tabs symmetric': symmetric, Tab S1 face 'Tab right' to Tab S2 face 'Tab left'."),
    ("expect", "about Base Right Plane."),
    ("expect", "S1 x -30, S2 x 30"),
    ("expect", "refused: Asm.Tangent 'Flat tangent': a tangent mate takes a cylindrical face"),
    ("expect", "Mate 'Pin T on base': tangent, Pin T face 'Pin side' to Base face 'Base top'."),
    ("expect", "Mate 'Pin P upright': perpendicular, Pin P Top Plane to Base Right Plane."),
    ("expect", "Mate 'Pin C in hole': locked concentric, Pin C face 'Pin side' to Base face 'Hole wall'. Pin C is not fully placed yet: it still slides along Y."),
    ("expect", "refused: Asm.DistanceLimit 'Bad travel': give 0 <= min < max and min <= mm <= max (mm 40, min 10, max 30)"),
    ("expect", "Mate 'Pin D travel': distance limit 20 mm (range 10 to 30 mm), Pin D Top Plane to Base Top Plane."),
    ("expect", "Mate 'Tab A swing': angle limit 30 deg (range 0 to 90 deg), Tab A Front Plane to Base Front Plane."),

    ("sw_exec", {"code": FACES, "render": False}),
    ("expect_error", False),
    ("expect", "Pin V before: y axis -1"),
    ("expect", "Pin U y axis 1, Pin V y axis -1"),
    ("expect", "Mate 'Tab G over base': distance 5 mm, Tab G face 'Tab bottom' to Base face 'Base top'. Tab G is not fully placed yet: it still slides along X and Z and turns about Y."),
    ("expect", "The two ends look at each other across the gap (opposed)."),
    ("expect", "Tab G y 15, y axis 1"),
    ("expect", "Both faces look the same way (flush). For one part seated on the other, face on face, pass flip: true."),
    ("expect", "Tab H y 10, y axis 1"),
    ("expect", "Pin D reads fully placed in SOLIDWORKS, but it moves within the limit mate 'Pin D travel' (range 10 to 30 mm): it still slides along Y"),
    ("sw_inspect", {"sections": ["components"]}),
    ("expect", "but it moves within the limit mate 'Pin D travel' (range 10 to 30 mm)"),

    ("sw_exec", {"code": FILLET, "render": False}),
    ("expect_error", False),
    ("expect", "refused: Asm.Coincident: the first entity (Tab F face 'Tab round face') is a face of a fillet ('Tab round')"),
    ("expect", "raw mate Round in hole"),
    ("sw_check", {"action": "health"}),
    ("expect", "ERROR A4 mate 'Round in hole': its end on Tab F"),
    ("expect", "is a face of a fillet ('Tab round')"),

    ("sw_session", {"action": "close", "name": ASM, "discard": True}),
]
