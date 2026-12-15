# Phase 0 probes P3, P4, P5, P11, P12 (docs/DESIGN.md section 6): sketch coordinates, drawing modes, automatic relations,
# point and segment status, the origin as an entity, segment ids. Scratch part only; it is saved and closed at the end (p02 opens it
# again by path). The expect steps pin the results of 2026-12-11 (docs/PROBES.md P3 to P12 and "P1 sketch basics, rerun").
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, P01_PART as PART, MEMBERS, RECORD_STEP, RESTORE_STEP

if os.path.exists(PART):
    os.remove(PART)



# P12: sketch axes of the three base planes, and P5: the origin as an entity.
AXES = r'''
foreach (string pl in new string[] { "Front Plane", "Top Plane", "Right Plane" }) {
  ISketch sk = OpenOn(pl);
  double[] t = (double[])((MathTransform)sk.ModelToSketchTransform).ArrayData;
  // ArrayData: 9 rotation (rows), 3 translation, scale, 3 unused. Invert: model = R^T applied to sketch axes.
  print("{0}: R rows [{1:0.###} {2:0.###} {3:0.###}] [{4:0.###} {5:0.###} {6:0.###}] [{7:0.###} {8:0.###} {9:0.###}] t ({10:0.###},{11:0.###},{12:0.###}) scale {13}", pl, t[0], t[1], t[2], t[3], t[4], t[5], t[6], t[7], t[8], t[9], t[10], t[11], t[12]);
  // where do model unit vectors land in sketch coordinates?
  IMathUtility mu = (IMathUtility)app.GetMathUtility();
  foreach (double[] v in new double[][] { new double[] { 1, 0, 0 }, new double[] { 0, 1, 0 }, new double[] { 0, 0, 1 } }) {
    MathPoint p = (MathPoint)((MathPoint)mu.CreatePoint(v)).MultiplyTransform((MathTransform)sk.ModelToSketchTransform);
    double[] a = (double[])p.ArrayData; print("   model ({0},{1},{2}) -> sketch ({3:0.###},{4:0.###},{5:0.###})", v[0], v[1], v[2], a[0], a[1], a[2]); }
  if (pl == "Top Plane") {
    print("   empty sketch: " + St(sk) + "; " + Pts(sk));
    int n = 0; foreach (string nm in new string[] { "Point1@Origin", "Origin" }) foreach (string ty in new string[] { "EXTSKETCHPOINT", "SKETCHPOINT", "ORIGINFOLDER" }) {
      doc.ClearSelection2(true); bool ok = doc.Extension.SelectByID2(nm, ty, 0, 0, 0, false, 0, null, 0);
      object so = ok ? ((ISelectionMgr)doc.SelectionManager).GetSelectedObject6(1, -1) : null;
      print("   select {0} as {1}: {2}, seltype {3}, object {4}", nm, ty, ok, ok ? ((ISelectionMgr)doc.SelectionManager).GetSelectedObjectType3(1, -1) : -1, so == null ? "null" : (so is ISketchPoint ? "ISketchPoint t" + ((ISketchPoint)so).Type + " (" + ((ISketchPoint)so).X + "," + ((ISketchPoint)so).Y + ")" : so.GetType().Name)); n++; }
    doc.ClearSelection2(true);
  }
  CloseSk();
}
'''


def mode_script(label, add_to_db, infer, toggles_off):
    return r'''
ISketchManager sm = doc.SketchManager;
bool t9 = app.GetUserPreferenceToggle(9), t249 = app.GetUserPreferenceToggle(249); bool db0 = sm.AddToDB, inf0 = sm.AutoInference, dwa0 = sm.DisplayWhenAdded;
print("before: toggle9 SketchAutomaticRelations={0} toggle249 SketchInference={1} AddToDB={2} AutoInference={3} DisplayWhenAdded={4} AutoSolve={5}", t9, t249, db0, inf0, dwa0, sm.AutoSolve);
ISketch sk = OpenOn("Top Plane");
try {
  if (%(off)s) { app.SetUserPreferenceToggle(9, false); app.SetUserPreferenceToggle(249, false); }
  sm.AddToDB = %(db)s; sm.AutoInference = %(inf)s;
  print("mode %(label)s: AddToDB={0} AutoInference={1}", sm.AddToDB, sm.AutoInference);
  ISketchSegment a = sm.CreateLine(0, 0, 0, mm(40), 0, 0); print("line A (0,0)-(40,0): " + (a == null ? "NULL" : "ok") + "; " + St(sk));
  ISketchSegment b = sm.CreateLine(mm(40), 0, 0, mm(40), mm(20), 0); print("line B (40,0)-(40,20): " + (b == null ? "NULL" : "ok") + "; " + St(sk));
  object[] cr = sm.CreateCornerRectangle(mm(60), mm(5), 0, mm(100), mm(35), 0) as object[]; print("corner rect: " + (cr == null ? "NULL" : cr.Length + " segs") + "; " + St(sk));
  object[] ce = sm.CreateCenterRectangle(mm(150), mm(20), 0, mm(170), mm(35), 0) as object[]; print("center rect: " + (ce == null ? "NULL" : ce.Length + " segs") + "; " + St(sk));
  ISketchSlot sl = sm.CreateSketchSlot(0, 0, mm(8), mm(10), mm(60), 0, mm(40), mm(60), 0, 0, 0, 0, 1, false); print("slot: " + (sl == null ? "NULL" : "w " + sl.Width * 1000 + " len " + sl.Length * 1000) + "; " + St(sk));
  ISketchSegment c = sm.CreateCircleByRadius(mm(0), mm(90), 0, mm(5)); print("circle: " + (c == null ? "NULL" : "ok") + "; " + St(sk));
  object[] pg = sm.CreatePolygon(mm(80), mm(90), 0, mm(80), mm(100), 0, 6, true) as object[]; print("polygon: " + (pg == null ? "NULL" : pg.Length + " segs") + "; " + St(sk));
  ISketchPoint p = sm.CreatePoint(mm(120), mm(90), 0); print("point: " + (p == null ? "NULL" : "ok") + "; " + St(sk));
  print(Segs(sk)); print(Pts(sk));
} finally {
  sm.AddToDB = db0; sm.AutoInference = inf0;
  if (%(off)s) { app.SetUserPreferenceToggle(9, t9); app.SetUserPreferenceToggle(249, t249); }
}
IFeature f = CloseSk(); print("closed: " + f.Name + " [" + f.GetTypeName2() + "]");
ISketch ks = (ISketch)f.GetSpecificFeature2(); print("after close: " + St(ks)); print(Segs(ks));
f.Name = "Mode %(label)s";
''' % {"label": label, "db": "true" if add_to_db else "false", "inf": "true" if infer else "false", "off": "true" if toggles_off else "false"}


STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("capture", ("doc", r"New part from [^:]+: (.+?) \(part")),
    ("sw_session", {"action": "save_as", "path": PART}),
    ("expect", "The open document is now p01_sketch."),
    RECORD_STEP,  # toggles 9, 101 and 249 as this host has them, before mode 4 turns 9 and 249 off
    ("sw_exec", {"code": AXES, "members": MEMBERS}),
    ("expect", "Front Plane: R rows [1 0 0] [0 1 0] [0 0 1]"),  # P12
    ("expect", "Top Plane: R rows [1 0 0] [0 0 1] [0 -1 0]"),
    ("expect", "Right Plane: R rows [0 0 1] [0 1 0] [-1 0 0]"),
    ("expect", "empty sketch: status 2, 0 rel; 0 pts"),  # P5: the origin is not one of the sketch's points
    ("expect", "select Point1@Origin as EXTSKETCHPOINT: True, seltype 25, object ISketchPoint"),
    ("expect", "select Origin as EXTSKETCHPOINT: False"),
    ("expect", "Changed: nothing"),  # three empty sketches opened and closed leave nothing behind
    ("expect_not", "unsaved changes"),
    ("sw_session", {"action": "save"}),
    ("sw_exec", {"code": mode_script("1 default", False, True, False), "members": MEMBERS}),
    ("expect", "line A (0,0)-(40,0): ok; status 2, 2 rel: 9(2/2) 4(3)"),  # Coincident to the origin + Horizontal
    ("expect", "line B (40,0)-(40,20): ok; status 2, 3 rel: 9(2/2) 4(3) 5(3)"),
    ("expect", "28 pts:"),  # lines A and B share (40,0)
    ("expect", "Changed: new sketch 'Mode 1 default' on Top Plane: UNDER DEFINED, 25 segments, 5 closed contours, 1 open chain"),
    ("expect_not", "Checkpoint "),  # K1: no automatic checkpoint before the part's first feature
    ("sw_session", {"action": "save"}),
    ("sw_exec", {"code": mode_script("2 AddToDB", True, True, False), "members": MEMBERS}),
    ("expect", "line A (0,0)-(40,0): ok; status 2, 0 rel"),
    ("expect", "center rect: 6 segs; status 2, 12 rel: 9(2/3) 9(2/3) 9(2/2) 9(2/2)"),
    # the center rectangle and the slot snapped to Mode 1's points at the same place: references to another sketch
    ("expect", "now used by 'Mode 2 AddToDB'"),
    ("expect_re", r"^Checkpoint \d+ \(before sw_exec\)"),
    ("sw_session", {"action": "save"}),
    ("sw_exec", {"code": mode_script("3 AddToDB no inference", True, False, False), "members": MEMBERS}),
    ("expect", "line A (0,0)-(40,0): ok; status 2, 0 rel"),
    ("expect", "corner rect: 4 segs; status 2, 4 rel: 5(3) 4(3) 5(3) 4(3)"),
    ("expect", "center rect: 6 segs; status 2, 10 rel: 9(2/3) 9(2/3) 5(3) 4(3) 5(3) 4(3) 5(3) 4(3) 5(3) 4(3)"),
    ("expect", "circle: ok; status 2, 10 rel"),  # the slot added nothing
    ("expect", "polygon: 7 segs; status 2, 17 rel"),
    ("expect_not", "now used by"),  # builder mode refers to no other sketch
    ("expect_not", " s3 "),  # and nothing reads fully defined
    ("sw_session", {"action": "save"}),
    ("sw_exec", {"code": mode_script("4 toggles off", False, False, True), "members": MEMBERS}),
    ("expect", "before: toggle9 SketchAutomaticRelations=True toggle249 SketchInference=True AddToDB=False AutoInference=True"),
    ("expect", "center rect: 6 segs; status 2, 0 rel"),
    ("expect", "polygon: 7 segs; status 2, 7 rel: 6(3/4) 57(3/3) 57(3/3) 57(3/3) 57(3/3) 57(3/3) 57(3/3)"),  # the polygon keeps its own
    ("expect_not", "now used by"),
    ("sw_session", {"action": "save"}),
    ("sw_inspect", {"sections": ["features"]}),
    ("expect", "Mode 1 default [ProfileFeature] on Top Plane, UNDER DEFINED; used by 'Mode 2 AddToDB'"),
    ("expect", "Mode 3 AddToDB no inference [ProfileFeature] on Top Plane, UNDER DEFINED; not used by a feature"),
    ("expect", "Mode 4 toggles off [ProfileFeature] on Top Plane, UNDER DEFINED; not used by a feature"),
    RESTORE_STEP,
    ("expect", "toggles 9, 101 and 249 match the record"),  # DESIGN V1 done-when (e)
    ("expect_not", "TOGGLE 101 DIFFERS"),
    ("expect_not", "restored toggle"),
    ("sw_session", {"action": "close", "name": "p01_sketch"}),  # saved above; p02 opens it again by path
    ("expect_error", False),
    ("expect", "Closed p01_sketch"),
]
