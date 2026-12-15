# Phase 1 probe: closing a chain of CreateLine calls, merging points with sgMERGEPOINTS, and toggles 584/585/440/642/520.
# Scratch part p06_merge.SLDPRT (new, never the user's).
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, MEMBERS, RESTORE_STEP

PART = WORK + r"\p06_merge.SLDPRT"
if os.path.exists(PART):
    os.remove(PART)

CODE = r'''
foreach (int t in new int[] { 440, 520, 584, 585, 642, 693 }) print("toggle " + t + " = " + app.GetUserPreferenceToggle(t));
app.SetUserPreferenceToggle(10, false); app.SetUserPreferenceToggle(100, false); app.SetUserPreferenceToggle(101, true);
ISketchManager sm = doc.SketchManager; ISketch sk = OpenOn("Front Plane"); sm.AddToDB = true; sm.AutoInference = false;
double a = 0.02, b = 0.01;
ISketchLine l1 = (ISketchLine)sm.CreateLine(-a, -b, 0, a, -b, 0), l2 = (ISketchLine)sm.CreateLine(a, -b, 0, a, b, 0), l3 = (ISketchLine)sm.CreateLine(a, b, 0, -a, b, 0), l4 = (ISketchLine)sm.CreateLine(-a, b, 0, -a, -b, 0);
print("closed chain: " + Pts(sk)); print("   " + Rels(sk));
ISketchPoint s1 = (ISketchPoint)l1.GetStartPoint2(), e4 = (ISketchPoint)l4.GetEndPoint2(); print("l1 start id " + Ids(s1.GetID()) + ", l4 end id " + Ids(e4.GetID()) + ", same object " + object.ReferenceEquals(s1, e4));
doc.ClearSelection2(true); print("select " + s1.Select4(true, null) + " " + e4.Select4(true, null)); doc.SketchAddConstraints("sgMERGEPOINTS"); doc.ClearSelection2(true);
print("after merge: " + Pts(sk)); print("   " + Rels(sk));
print("l1 start now " + Ids(((ISketchPoint)l1.GetStartPoint2()).GetID()) + ", l4 end now " + Ids(((ISketchPoint)l4.GetEndPoint2()).GetID()));
try { print("old s1 handle X " + s1.X + " id " + Ids(s1.GetID())); } catch (Exception e) { print("old s1 handle: " + e.GetType().Name); }
try { print("old e4 handle X " + e4.X + " id " + Ids(e4.GetID())); } catch (Exception e) { print("old e4 handle: " + e.GetType().Name); }
// diagonal from l1 start to l2 end (not consecutive), then merge its end with l2's end
ISketchLine dg = (ISketchLine)sm.CreateLine(-a, -b, 0, a, b, 0); ((ISketchSegment)dg).ConstructionGeometry = true; print("diagonal: " + Pts(sk));
doc.ClearSelection2(true); ((ISketchPoint)dg.GetStartPoint2()).Select4(true, null); ((ISketchPoint)l1.GetStartPoint2()).Select4(true, null); doc.SketchAddConstraints("sgMERGEPOINTS");
doc.ClearSelection2(true); ((ISketchPoint)dg.GetEndPoint2()).Select4(true, null); ((ISketchPoint)l2.GetEndPoint2()).Select4(true, null); doc.SketchAddConstraints("sgMERGEPOINTS"); doc.ClearSelection2(true);
print("diagonal merged: " + Pts(sk)); print("   " + Rels(sk)); print("   " + Segs(sk));
sm.AddToDB = false; sm.AutoInference = true; IFeature f = CloseSk(); f.Name = "Merge probe"; print("status " + ((ISketch)f.GetSpecificFeature2()).GetConstrainedStatus());
'''
STEPS = [
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART}),
    ("sw_exec", {"code": CODE, "members": MEMBERS, "timeout_s": 60}),
    RESTORE_STEP,
    ("sw_session", {"action": "save"}),
]
