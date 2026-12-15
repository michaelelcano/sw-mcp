# P39 (docs/DESIGN.md section 6, Phase 5; N1, N2, R27): can this seat make sheet metal through the API, and how? It decides N1 and N2
# (lib/FtSheet.cs: Ft.BaseFlange, Ft.EdgeFlange, Ft.SketchedBend, Sm.Sync) and proves sheet metal is licensed on the Makers seat.
# Decides
#   - base flange: IFeatureManager.CreateDefinition(swFmBaseFlange) + Initialize + CreateFeature, from a closed profile (a plate) and
#     an open one (a formed channel, depth blind, then mid plane through ModifyDefinition); the obsolete InsertSheetMetalBaseFlange2
#     when the definition route fails;
#   - edge flange on a picked edge: CreateDefinition(swFmEdgeFlange) with the edge selected (mark 0, then 1) or given through the
#     definition (object[], DispatchWrapper[]); the obsolete InsertSheetMetalEdgeFlange2 last;
#   - sketched bend from a fully defined one-line sketch on the top face with a fixed face picked by a point: CreateDefinition
#     (swFmSketchBend) with the sketch and face selected under marks (0,0), (0,1), (0,4), (1,2); the obsolete InsertSheetMetal3dBend last;
#   - the type names (GetTypeName2) of every feature SOLIDWORKS adds, the Flat-Pattern's sub-features folded and flattened, and which
#     display dimensions each feature and sub-feature owns, in order (Ft.NameIn names them);
#   - thickness, radius and K written into the Sheet-Metal feature (ISheetMetalFeatureData.Thickness / BendRadius, K through
#     GetCustomBendAllowance / ICustomBendAllowance.Type + KFactor / SetCustomBendAllowance, then ModifyDefinition, without and with
#     AccessSelections), read back after a rebuild and after save, close and reopen (Sm.Write, Sm.Values);
#   - whether an equation on the thickness dimension ("<thick>@<owner>" = "sm_t") survives EditRebuild3 and ForceRebuild3, and the
#     reopen (4.5 pushes the values instead; this says whether linking would have worked).
# Signatures assumed, and why: none of the sheet-metal members is typed in lib/ or src/ yet, so every call is late bound (Late, GetP,
# SetP) and each try prints what it returned. The Initialize arguments (false, true, null, true, 2, true, 0.5, 0.0001, 0.0001) are
# the ones docs/PROBES.md P39 records from the help (without Initialize CreateFeature returns null); property names are tried in
# turn (SetFirst prints the one that took). The obsolete calls are built by parameter name from the interop's own MethodInfo (Build
# prints every argument), since their long argument lists are not in docs/. The sw_api_docs step prints the real signatures first.
# Scratch parts <work_dir>\probes\p39_plate.SLDPRT and p39_channel.SLDPRT (tests/host.py), new, never the user's; closed at the end
# discarding changes. SM_MEMBERS is shared with p40, p41 and p42.
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, RESTORE_STEP  # noqa: E402

PLATE = WORK + r"\p39_plate.SLDPRT"
CHANNEL = WORK + r"\p39_channel.SLDPRT"

DOCS = ("sw_api_docs", {"query": "IBaseFlangeFeatureData.*;IEdgeFlangeFeatureData.*;ISketchedBendFeatureData.*;ISheetMetalFeatureData.*;"
                        "ICustomBendAllowance.*;IOneBendFeatureData.*;IFlatPatternFeatureData.*;IFeatureManager.InsertSheetMetal*;"
                        "IFeatureManager.CreateDefinition;IFeatureManager.CreateFeature;IFeatureManager.CreateCustomBendAllowance;"
                        "enum:swFeatureNameID_e:*Flange*;enum:swFeatureNameID_e:*Bend*;enum:swFeatureNameID_e:*Sheet*;enum:*Flange*;"
                        "enum:*BendAllowance*;enum:*Position*;enum:*SMBendState*;IPartDoc.*Bend*;FlangeFeatureData;BendFeatureData",
                        "max_lines": 400})

# Late-bound helpers and the three feature builders, shared with p40, p41 and p42 (members of the script class; C# 5).
SM_MEMBERS = r'''
static string Msg(Exception x) { Exception e = x; while (e is System.Reflection.TargetInvocationException && e.InnerException != null) e = e.InnerException; return e.GetType().Name + ": " + e.Message; }
static object Late(object o, string m, params object[] args)
{
  if (o == null || o is string) return "threw: no object";
  try { return o.GetType().InvokeMember(m, System.Reflection.BindingFlags.InvokeMethod, null, o, args); }
  catch (Exception x) { return "threw " + Msg(x); }
}
static object GetP(object o, string p)
{
  if (o == null || o is string) return "threw: no object";
  try { return o.GetType().InvokeMember(p, System.Reflection.BindingFlags.GetProperty, null, o, null); }
  catch (Exception x) { return "threw " + Msg(x); }
}
static string SetP(object o, string p, object v)
{
  if (o == null || o is string) return "threw: no object";
  try { o.GetType().InvokeMember(p, System.Reflection.BindingFlags.SetProperty, null, o, new object[] { v }); return "ok"; }
  catch (Exception x) { return "threw " + Msg(x); }
}
static bool Threw(object r) { string s = r as string; return s != null && s.StartsWith("threw"); }
static bool Bad(object r) { return r == null || Threw(r); }
// The first property of names that takes v, as "Name = v", or what the last one said.
static string SetFirst(object d, object v, params string[] names)
{
  string last = "";
  foreach (string n in names) { string r = SetP(d, n, v); if (r == "ok") return n + " = " + Show(v); last = n + " " + r; }
  return "none of " + string.Join("/", names) + " took " + Show(v) + " (" + last + ")";
}
static string Show(object v)
{
  if (v == null) return "null";
  string s = v as string; if (s != null) return s.StartsWith("threw") ? s : "\"" + s + "\"";
  if (v is double) return ((double)v).ToString("R", CultureInfo.InvariantCulture);
  Array a = v as Array;
  if (a != null) { List<string> l = new List<string>(); int i = 0; foreach (object x in a) { if (i++ == 16) { l.Add("..."); break; } l.Add(Show(x)); } return "[" + a.Length + ": " + string.Join(", ", l.ToArray()) + "]"; }
  if (Marshal.IsComObject(v))
  {
    IFeature f = v as IFeature; if (f != null) return "feature '" + f.Name + "' [" + f.GetTypeName2() + "]";
    List<string> ifs = Ifaces(v); return "COM " + (ifs.Count == 0 ? "(none of the listed interfaces)" : string.Join("/", ifs.ToArray()));
  }
  return Convert.ToString(v, CultureInfo.InvariantCulture);
}
static Type Api(string n) { return typeof(IModelDoc2).Assembly.GetType("SolidWorks.Interop.sldworks." + n); }
static Type Enm(string n) { return typeof(swDocumentTypes_e).Assembly.GetType("SolidWorks.Interop.swconst." + n); }
static int EnumVal(string type, string member) { Type t = Enm(type); if (t == null) return int.MinValue; try { return Convert.ToInt32(Enum.Parse(t, member)); } catch { return int.MinValue; } }
static string EnumList(string type) { Type t = Enm(type); return t == null ? type + ": not in this interop" : type + ": " + string.Join(", ", Enum.GetNames(t).Select(x => x + " " + Convert.ToInt32(Enum.Parse(t, x))).ToArray()); }
static int KType() { int k = EnumVal("swBendAllowanceTypes_e", "swBendAllowanceKFactor"); return k == int.MinValue ? 2 : k; }
static string[] IfaceNames() { return new string[] { "IBaseFlangeFeatureData", "IEdgeFlangeFeatureData", "ISketchedBendFeatureData", "ISheetMetalFeatureData", "IFlatPatternFeatureData",
  "IOneBendFeatureData", "IBendsFeatureData", "ICustomBendAllowance", "IMiterFlangeFeatureData", "IHemFeatureData", "IJogFeatureData", "IBreakCornerFeatureData",
  "IExtrudeFeatureData2", "IFace2", "IEdge", "ISketch", "IBody2", "IFeature" }; }
static List<string> Ifaces(object o)
{
  List<string> r = new List<string>(); if (o == null || o is string) return r;
  foreach (string n in IfaceNames()) { Type t = Api(n); if (t != null && t.IsInstanceOfType(o)) r.Add(n); }
  return r;
}
// Every readable property of the interface on o, then its methods' signatures (only GetCustomBendAllowance is called).
static string Dump(object o, string iface)
{
  Type t = Api(iface); if (t == null) return iface + ": not in this interop";
  if (o == null || !t.IsInstanceOfType(o)) return iface + ": not supported by this object";
  List<string> l = new List<string>();
  foreach (System.Reflection.PropertyInfo p in t.GetProperties())
  {
    if (!p.CanRead || p.GetIndexParameters().Length > 0) { l.Add(p.Name + " (not read)"); continue; }
    object v; try { v = p.GetValue(o, null); } catch (Exception x) { v = "threw " + Msg(x); }
    l.Add(p.Name + (p.CanWrite ? "" : " (ro)") + " = " + Show(v));
  }
  foreach (System.Reflection.MethodInfo m in t.GetMethods())
  {
    if (m.IsSpecialName) continue;
    string sig = m.Name + "(" + string.Join(", ", m.GetParameters().Select(q => (q.ParameterType.IsByRef ? "ref " : "") + q.ParameterType.Name.TrimEnd('&') + " " + q.Name).ToArray()) + ") : " + m.ReturnType.Name;
    if (m.Name == "GetCustomBendAllowance") { object v; try { v = m.Invoke(o, null); } catch (Exception x) { v = "threw " + Msg(x); } sig += " = " + Show(v) + (Bad(v) ? "" : " {Type " + Show(GetP(v, "Type")) + ", KFactor " + Show(GetP(v, "KFactor")) + "}"); }
    l.Add(sig);
  }
  return iface + " {" + string.Join("; ", l.ToArray()) + "}";
}
static bool Noise(string t) { return t.EndsWith("Light") || t == "DetailCabinet" || t == "HistoryFolder" || t == "SensorFolder" || t == "MaterialFolder" || t == "EnvFolder" || t == "InkMarkupFolder" ||
  t == "CommentsFolder" || t == "FavoriteFolder" || t == "SelectionSetFolder" || t == "EqnFolder" || t == "DocsFolder" || t == "SurfaceBodyFolder"; }
static List<IFeature> Walk() { List<IFeature> r = new List<IFeature>(); for (IFeature f = doc.FirstFeature() as IFeature; f != null; f = f.GetNextFeature() as IFeature) WalkIn(f, 0, r); return r; }
static void WalkIn(IFeature f, int depth, List<IFeature> r)
{
  if (depth == 0 && Noise(f.GetTypeName2())) return; r.Add(f); if (depth >= 3) return;
  for (IFeature s = f.GetFirstSubFeature() as IFeature; s != null; s = s.GetNextSubFeature() as IFeature) WalkIn(s, depth + 1, r);
}
static string Tree()
{
  List<string> l = new List<string>();
  for (IFeature f = doc.FirstFeature() as IFeature; f != null; f = f.GetNextFeature() as IFeature) TreeIn(f, 0, l);
  return string.Join("\n", l.ToArray());
}
static void TreeIn(IFeature f, int depth, List<string> l)
{
  string t = f.GetTypeName2(); if (depth == 0 && (Noise(t) || t == "RefPlane" || t == "OriginProfileFeature")) return;
  bool sup = false; try { sup = f.IsSuppressed(); } catch { }
  l.Add("  " + new string(' ', depth * 2) + f.Name + " [" + t + "]" + (sup ? " SUPPRESSED" : ""));
  if (depth >= 3) return;
  for (IFeature s = f.GetFirstSubFeature() as IFeature; s != null; s = s.GetNextSubFeature() as IFeature) TreeIn(s, depth + 1, l);
}
static List<IFeature> AllOf(string type) { return Walk().Where(f => f.GetTypeName2() == type).GroupBy(f => f.Name).Select(g => g.First()).ToList(); }
static string Types() { return string.Join(", ", Walk().Select(f => f.GetTypeName2()).Distinct().ToArray()); }
static string Subs(IFeature f)
{
  List<string> l = new List<string>();
  for (IFeature s = f.GetFirstSubFeature() as IFeature; s != null; s = s.GetNextSubFeature() as IFeature) { bool sup = false; try { sup = s.IsSuppressed(); } catch { } l.Add("'" + s.Name + "' [" + s.GetTypeName2() + "]" + (sup ? " suppressed" : "")); }
  return l.Count == 0 ? "none" : string.Join(", ", l.ToArray());
}
// The display dimensions shown by f and by each sub-feature, in order, with their full names (the owner is after the @).
static string DimsOf(IFeature f)
{
  List<string> l = new List<string>(); List<IFeature> fs = new List<IFeature>(); fs.Add(f);
  for (IFeature s = f.GetFirstSubFeature() as IFeature; s != null; s = s.GetNextSubFeature() as IFeature) fs.Add(s);
  foreach (IFeature g in fs)
    for (object dd = g.GetFirstDisplayDimension(); dd != null; dd = g.GetNextDisplayDimension(dd))
    {
      IDimension d = ((IDisplayDimension)dd).GetDimension2(0); if (d == null) continue;
      double v = ((double[])d.GetSystemValue3(1, null))[0]; int k = d.GetType();
      l.Add("via '" + g.Name + "': " + d.FullName + " = " + (k == 0 ? R(v) + " mm" : k == 1 ? Math.Round(v * 180 / Math.PI, 4).ToString(CultureInfo.InvariantCulture) + " deg" : v.ToString(CultureInfo.InvariantCulture)) + " (type " + k + ", driven state " + d.DrivenState + ")");
    }
  return l.Count == 0 ? "none" : string.Join("; ", l.ToArray());
}
// Every feature but the start part's: type, suppression, definition interfaces, own dimensions, and a dump of its feature data.
static string Details(string tag)
{
  StringBuilder b = new StringBuilder(); HashSet<string> seen = new HashSet<string>();
  foreach (IFeature f in Walk())
  {
    string t = f.GetTypeName2();
    if (t == "RefPlane" || t == "OriginProfileFeature" || t == "ProfileFeature" || t == "SolidBodyFolder" || !seen.Add(f.Name)) continue;
    object d = null; try { d = f.GetDefinition(); } catch { }
    List<string> ifs = Ifaces(d); bool sup = false; try { sup = f.IsSuppressed(); } catch { }
    b.Append(tag + " '" + f.Name + "' [" + t + "]" + (sup ? " SUPPRESSED" : "") + ": definition " + (d == null ? "null" : ifs.Count == 0 ? "(none of the listed interfaces)" : string.Join("/", ifs.ToArray())) + "; dims " + DimsOf(f) + "\n");
    foreach (string i in ifs) if (i.EndsWith("FeatureData")) b.Append(tag + "   " + Dump(d, i) + "\n");
  }
  return b.ToString();
}
static string R(double metres) { return Math.Round(metres * 1000, 6).ToString(CultureInfo.InvariantCulture); }
static string Mm(object v) { return v is double ? R((double)v) + " mm" : Show(v); }
static double Vol()
{
  double v = 0; object[] bs = ((IPartDoc)doc).GetBodies2(0, true) as object[];
  if (bs != null) foreach (object o in bs) { double[] p = ((IBody2)o).GetMassProperties(1.0) as double[]; if (p != null && p.Length > 3) v += p[3]; }
  return Math.Round(v * 1e9, 3);
}
// The extreme point (mm) of all bodies along (dx, dy, dz).
static double[] Ext(double dx, double dy, double dz)
{
  double[] best = null; double bv = double.MinValue; object[] bs = ((IPartDoc)doc).GetBodies2(0, true) as object[];
  if (bs != null) foreach (object o in bs) { double x, y, z; if (!((IBody2)o).GetExtremePoint(dx, dy, dz, out x, out y, out z)) continue; double v = x * dx + y * dy + z * dz; if (v > bv) { bv = v; best = new double[] { x * 1000, y * 1000, z * 1000 }; } }
  return best ?? new double[] { double.NaN, double.NaN, double.NaN };
}
static string Box()
{
  object[] bs = ((IPartDoc)doc).GetBodies2(0, true) as object[]; if (bs == null) return "no bodies";
  double x0 = Ext(-1, 0, 0)[0], x1 = Ext(1, 0, 0)[0], y0 = Ext(0, -1, 0)[1], y1 = Ext(0, 1, 0)[1], z0 = Ext(0, 0, -1)[2], z1 = Ext(0, 0, 1)[2];
  Func<double, string> n = q => Math.Round(q, 4).ToString(CultureInfo.InvariantCulture);
  return "box X " + n(x0) + ".." + n(x1) + ", Y " + n(y0) + ".." + n(y1) + ", Z " + n(z0) + ".." + n(z1) + " mm (" + n(x1 - x0) + " x " + n(y1 - y0) + " x " + n(z1 - z0) + "), " +
    bs.Length + " bodies, IsSheetMetal " + string.Join("/", bs.Select(q => ((IBody2)q).IsSheetMetal().ToString()).ToArray()) + ", volume " + Vol() + " mm3";
}
// The Y (mm) of the largest planar face facing +Y (sign 1) or -Y (sign -1): the sheet's top or bottom face, flanges or not.
static double SheetY(int sign)
{
  IFace2 best = null; double ba = 0;
  foreach (IFace2 f in Pick.Faces(0, sign, 0)) { double a = f.GetArea(); if (a > ba) { ba = a; best = f; } }
  if (best == null) return double.NaN;
  double[] pp = ((ISurface)best.GetSurface()).PlaneParams as double[]; return pp[4] * 1000;
}
static SelectData Sd(int mark) { SelectData s = ((ISelectionMgr)doc.SelectionManager).CreateSelectData(); s.Mark = mark; return s; }
static bool SelFace(double[] at, int mark) { return doc.Extension.SelectByID2("", "FACE", at[0] / 1000, at[1] / 1000, at[2] / 1000, true, mark, null, 0); }
// K-factor into a definition: GetCustomBendAllowance (or IFeatureManager.CreateCustomBendAllowance), Type and KFactor, SetCustomBendAllowance.
static string SetKOn(object d, double k)
{
  object c = Late(d, "GetCustomBendAllowance"); string how = "GetCustomBendAllowance -> " + Show(c);
  if (Bad(c)) { c = Late(doc.FeatureManager, "CreateCustomBendAllowance"); how += ", CreateCustomBendAllowance -> " + Show(c); }
  if (Bad(c)) return how;
  how += ", Type was " + Show(GetP(c, "Type")) + " set " + KType() + " " + SetP(c, "Type", KType()) + ", KFactor was " + Show(GetP(c, "KFactor")) + " set " + k + " " + SetP(c, "KFactor", k);
  return how + ", SetCustomBendAllowance -> " + Show(Late(d, "SetCustomBendAllowance", c));
}
static string ReadOne(IFeature f)
{
  object d = f.GetDefinition(); object c = Late(d, "GetCustomBendAllowance"); if (Bad(c)) c = null;
  return "Thickness " + Mm(GetP(d, "Thickness")) + ", BendRadius " + Mm(GetP(d, "BendRadius")) + ", K type " + Show(GetP(c, "Type")) + ", KFactor " + Show(GetP(c, "KFactor"));
}
static string ReadSm(string tag) { List<IFeature> l = AllOf("SheetMetal"); return tag + " " + (l.Count == 0 ? "no feature of type SheetMetal; types in the tree: " + Types() : string.Join("; ", l.Select(f => "'" + f.Name + "' " + ReadOne(f)).ToArray())); }
static bool Took(IFeature f, double t, double r) { object d = f.GetDefinition(); object a = GetP(d, "Thickness"), b = GetP(d, "BendRadius"); return a is double && b is double && Math.Abs((double)a * 1000 - t) < 1e-6 && Math.Abs((double)b * 1000 - r) < 1e-6; }
// Thickness, radius and K into every SheetMetal feature by ModifyDefinition: first without AccessSelections, then with it.
static string WriteSm(double t, double r, double k)
{
  List<string> l = new List<string>();
  foreach (IFeature f in AllOf("SheetMetal"))
    for (int v = 0; v < 2; v++)
    {
      object d = f.GetDefinition(); object acc = v == 1 ? Late(d, "AccessSelections", doc, null) : (object)"not called";
      string s = SetFirst(d, t / 1000, "Thickness") + "; " + SetFirst(d, r / 1000, "BendRadius") + "; K: " + SetKOn(d, k);
      bool ok = false; string err = ""; try { ok = f.ModifyDefinition(d, doc, null); } catch (Exception x) { err = " threw " + Msg(x); }
      if (!ok && v == 1) Late(d, "ReleaseSelectionAccess");
      doc.EditRebuild3();
      l.Add("'" + f.Name + "' " + (v == 0 ? "without" : "with") + " AccessSelections (" + Show(acc) + "): " + s + "; ModifyDefinition " + ok + err + "; reads " + ReadOne(f));
      if (ok && Took(f, t, r)) break;
    }
  return l.Count == 0 ? "no SheetMetal feature; types: " + Types() : string.Join("\n  ", l.ToArray());
}
static string Eqs()
{
  IEquationMgr em = doc.GetEquationMgr() as IEquationMgr; if (em == null) return "no equation manager"; List<string> l = new List<string>();
  for (int i = 0; i < em.GetCount(); i++) l.Add(em.get_Equation(i) + " => " + em.get_Value(i).ToString("R", CultureInfo.InvariantCulture));
  return string.Join(" | ", l.ToArray());
}
static string DimValue(string full) { IDimension d = doc.Parameter(full) as IDimension; return d == null ? full + " not found" : full + " = " + R(((double[])d.GetSystemValue3(1, null))[0]) + " mm"; }
// Arguments for an obsolete Insert* call, by parameter name: the first hint whose key is in the lower-cased name, else false / 0 / "" / null.
static List<KeyValuePair<string, object>> H(params object[] kv) { List<KeyValuePair<string, object>> r = new List<KeyValuePair<string, object>>(); for (int i = 0; i + 1 < kv.Length; i += 2) r.Add(new KeyValuePair<string, object>((string)kv[i], kv[i + 1])); return r; }
static object[] Build(System.Reflection.MethodInfo m, List<KeyValuePair<string, object>> hints, out string log)
{
  List<object> a = new List<object>(); List<string> l = new List<string>();
  foreach (System.Reflection.ParameterInfo p in m.GetParameters())
  {
    string n = p.Name.ToLowerInvariant(); Type t = p.ParameterType; object v = null; bool hit = false;
    foreach (KeyValuePair<string, object> h in hints) if (n.Contains(h.Key)) { v = h.Value; hit = true; break; }
    if (!hit) v = t == typeof(bool) ? (object)false : t == typeof(double) ? (object)0.0 : t == typeof(int) ? (object)0 : t == typeof(short) ? (object)(short)0 : t == typeof(string) ? (object)"" : null;
    if (v != null && t != typeof(object) && !t.IsInstanceOfType(v)) { try { v = Convert.ChangeType(v, t, CultureInfo.InvariantCulture); } catch { } }
    a.Add(v); l.Add(t.Name + " " + p.Name + "=" + Show(v));
  }
  log = string.Join(", ", l.ToArray()); return a.ToArray();
}
static object Obsolete(string tag, string method, List<KeyValuePair<string, object>> hints)
{
  Type fmt = Api("IFeatureManager"); System.Reflection.MethodInfo m = fmt == null ? null : fmt.GetMethod(method);
  if (m == null) { print(tag + " " + method + ": not in this interop"); return null; }
  string log; object[] args = Build(m, hints, out log); print(tag + " " + method + "(" + log + ")");
  object r; try { r = m.Invoke(doc.FeatureManager, args); } catch (Exception x) { r = "threw " + Msg(x); }
  print(tag + " " + method + " -> " + Show(r)); return r;
}
// Base flange from the sketch: the definition route with three Initialize variants, then the obsolete call. t, r in mm; depth 0 for a
// closed profile; end 0 blind, 6 mid plane (swEndConditions_e).
static IFeature TryBaseFlange(string tag, string sketch, double t, double r, double k, double depth, int end)
{
  IFeatureManager fm = doc.FeatureManager; int id = EnumVal("swFeatureNameID_e", "swFmBaseFlange");
  print(tag + " swFeatureNameID_e.swFmBaseFlange = " + (id == int.MinValue ? "not in this interop" : id.ToString()));
  IFeature sk = Feat(sketch); if (sk == null) { print(tag + " no sketch '" + sketch + "'"); return null; }
  string[] how = { "Initialize(false, true, null, true, 2, true, 0.5, 0.0001, 0.0001)", "Initialize()", "no Initialize" };
  for (int v = 0; v < 3 && id != int.MinValue; v++)
  {
    doc.ClearSelection2(true); bool sel = sk.Select2(false, 0);
    object d = Late(fm, "CreateDefinition", id);
    print(tag + " try " + v + " (" + how[v] + "): sketch selected " + sel + ", CreateDefinition -> " + Show(d));
    if (Bad(d)) continue;
    object ini = v == 0 ? Late(d, "Initialize", false, true, null, true, 2, true, 0.5, 0.0001, 0.0001) : v == 1 ? Late(d, "Initialize") : (object)"not called";
    print(tag + "   Initialize -> " + Show(ini));
    print(tag + "   " + SetFirst(d, true, "OverrideDefaultSheetMetalParameters") + "; " + SetFirst(d, t / 1000, "Thickness") + "; " + SetFirst(d, r / 1000, "BendRadius") + "; K: " + SetKOn(d, k));
    if (depth > 0) print(tag + "   depth: " + SetFirst(d, end, "D1EndCondition", "EndCondition", "EndCondition1", "D1OffsetType") + "; " + SetFirst(d, depth / 1000, "D1OffsetDistance", "D1Depth", "Depth", "Depth1", "OffsetDistance"));
    doc.ClearSelection2(true); sk.Select2(false, 0);
    object made = Late(fm, "CreateFeature", d);
    print(tag + "   CreateFeature -> " + Show(made));
    IFeature f = made as IFeature;
    if (f != null) { print(tag + " WORKED: the definition route, try " + v + " (" + how[v] + ")"); return f; }
  }
  doc.ClearSelection2(true); sk.Select2(false, 0);
  object o = Obsolete(tag, "InsertSheetMetalBaseFlange2", H("usedefault", false, "allowancetype", KType(), "usereliefratio", true, "reliefratio", 0.5, "relieftype", 1, "relief", t / 2000,
    "ratio", 0.5, "thick", t / 1000, "radius", r / 1000, "allowance", k, "kfactor", k, "endcondition", end, "dist", depth / 1000, "depth", depth / 1000, "flip", false, "reverse", false, "merge", true));
  IFeature g = o as IFeature;
  print(tag + (g != null ? " WORKED: the obsolete InsertSheetMetalBaseFlange2" : " FAILED both routes: is sheet metal licensed on this seat? Insert > Sheet Metal > Base Flange by hand settles it"));
  return g;
}
// Edge flange on edge, len mm, ang deg, material inside, length from the outer virtual sharp.
static IFeature TryEdgeFlange(string tag, IEdge e, double len, double ang)
{
  IFeatureManager fm = doc.FeatureManager; int id = EnumVal("swFeatureNameID_e", "swFmEdgeFlange");
  int pos = EnumVal("swFlangePositionTypes_e", "swFlangePositionTypeMaterialInside"), fromType = EnumVal("swFlangeDimTypes_e", "swFlangeDimTypeOuterVirtualSharp"), blind = EnumVal("swFlangeOffsetTypes_e", "swFlangeOffsetBlind");
  print(tag + " enums (" + int.MinValue + " = not in this interop): swFmEdgeFlange " + id + ", swFlangePositionTypeMaterialInside " + pos + ", swFlangeDimTypeOuterVirtualSharp " + fromType + ", swFlangeOffsetBlind " + blind);
  string[] how = { "edge selected, mark 0", "Edges = object[], nothing selected", "Edges = DispatchWrapper[], nothing selected", "edge selected, mark 1" };
  for (int v = 0; v < 4 && id != int.MinValue; v++)
  {
    doc.ClearSelection2(true); bool sel = (v == 1 || v == 2) ? true : ((IEntity)e).Select4(false, Sd(v == 3 ? 1 : 0));
    object d = Late(fm, "CreateDefinition", id);
    print(tag + " try " + v + " (" + how[v] + "): selected " + sel + ", CreateDefinition -> " + Show(d));
    if (Bad(d)) continue;
    print(tag + "   Initialize() -> " + Show(Late(d, "Initialize")));
    if (v == 1) print(tag + "   " + SetFirst(d, new object[] { e }, "Edges", "FlangeEdges"));
    if (v == 2) print(tag + "   " + SetFirst(d, new DispatchWrapper[] { new DispatchWrapper(e) }, "Edges", "FlangeEdges"));
    print(tag + "   " + SetFirst(d, ang * Math.PI / 180, "BendAngle", "FlangeAngle", "Angle") + "; " + (blind != int.MinValue ? SetFirst(d, blind, "OffsetType", "FlangeOffsetType") : "no blind enum") + "; " +
      SetFirst(d, len / 1000, "OffsetDistance", "FlangeLength", "Length", "Distance") + "; " + (pos != int.MinValue ? SetFirst(d, pos, "PositionType", "FlangePositionType", "FlangePosition") : "no position enum") + "; " +
      (fromType != int.MinValue ? SetFirst(d, fromType, "OffsetDimType", "FlangeDimType", "DimType") : "no length-from enum"));
    object made = Late(fm, "CreateFeature", d);
    print(tag + "   CreateFeature -> " + Show(made));
    IFeature f = made as IFeature;
    if (f != null) { print(tag + " WORKED: the definition route, try " + v + " (" + how[v] + ")"); return f; }
  }
  doc.ClearSelection2(true); ((IEntity)e).Select4(false, null);
  object o = Obsolete(tag, "InsertSheetMetalEdgeFlange2", H("edge", new object[] { e }, "sketch", null, "usedefault", true, "angle", ang * Math.PI / 180, "position", pos == int.MinValue ? 1 : pos,
    "usereliefratio", true, "reliefratio", 0.5, "relieftype", 1, "relief", 0.0005, "ratio", 0.5, "length", len / 1000, "dist", len / 1000, "flip", false, "reverse", false));
  IFeature g = o as IFeature;
  print(tag + (g != null ? " WORKED: the obsolete InsertSheetMetalEdgeFlange2" : " FAILED both routes"));
  return g;
}
// Sketched bend along the one-line sketch, fixed side at the model point fixedAt (mm), ang deg, bend centreline.
static IFeature TrySketchedBend(string tag, string sketch, double[] fixedAt, double ang)
{
  IFeatureManager fm = doc.FeatureManager; int id = EnumVal("swFeatureNameID_e", "swFmSketchBend"); if (id == int.MinValue) id = EnumVal("swFeatureNameID_e", "swFmSketchedBend");
  int pos = EnumVal("swFlangePositionTypes_e", "swFlangePositionTypeBendCenterLine");
  print(tag + " enums: swFmSketchBend / swFmSketchedBend " + id + ", swFlangePositionTypeBendCenterLine " + pos + " (" + int.MinValue + " = not in this interop)");
  IFeature sk = Feat(sketch); if (sk == null) { print(tag + " no sketch '" + sketch + "'"); return null; }
  object ff = null; try { ff = Pick.FaceAt(fixedAt[0], fixedAt[1], fixedAt[2]); } catch (Exception x) { print(tag + " Pick.FaceAt threw " + Msg(x)); }
  int[][] marks = { new int[] { 0, 0 }, new int[] { 0, 1 }, new int[] { 0, 4 }, new int[] { 1, 2 } };
  for (int v = 0; v < marks.Length && id != int.MinValue; v++)
  {
    doc.ClearSelection2(true); bool s1 = sk.Select2(false, marks[v][0]), s2 = SelFace(fixedAt, marks[v][1]);
    object d = Late(fm, "CreateDefinition", id);
    print(tag + " try " + v + " (sketch mark " + marks[v][0] + ", fixed face mark " + marks[v][1] + "): selected " + s1 + "/" + s2 + ", CreateDefinition -> " + Show(d));
    if (Bad(d)) continue;
    print(tag + "   Initialize() -> " + Show(Late(d, "Initialize")));
    print(tag + "   " + SetFirst(d, ang * Math.PI / 180, "BendAngle", "Angle") + "; " + (pos != int.MinValue ? SetFirst(d, pos, "PositionType", "BendPosition", "Position") : "no position enum") + "; " + (ff != null ? SetFirst(d, ff, "FixedFace", "FixedFace2") : "no face"));
    object made = Late(fm, "CreateFeature", d);
    print(tag + "   CreateFeature -> " + Show(made));
    IFeature f = made as IFeature;
    if (f != null) { print(tag + " WORKED: the definition route, try " + v + " (sketch mark " + marks[v][0] + ", fixed face mark " + marks[v][1] + ")"); return f; }
  }
  doc.ClearSelection2(true); sk.Select2(false, 0); SelFace(fixedAt, 0);
  object o = Obsolete(tag, "InsertSheetMetal3dBend", H("usedefault", true, "angle", ang * Math.PI / 180, "position", pos == int.MinValue ? 1 : pos, "radius", 0.00635, "flip", false, "reverse", false));
  IFeature g = o as IFeature;
  print(tag + (g != null ? " WORKED: the obsolete InsertSheetMetal3dBend" : " FAILED both routes"));
  return g;
}
'''

# Kept apart from SM_MEMBERS: a members text that calls Sk.Begin is refused out of process (src/Exec.cs SketchCalls), and p41 reads
# its part out of process too.
SM_SKETCH = r'''
// A fully defined one-line sketch on the top face (y = yTop), along Z at x = xAt (mm), from z = -50 to 50, located from the origin.
static void BendLine(string name, double xAt, double yTop)
{
  string dn = name.ToLowerInvariant().Replace(' ', '_');   // P39: "Bend_line_x" was refused (dimension names are lower case)
  IFace2 top = Pick.FaceAt(0, yTop, 30);
  SkSketch b = Sk.Begin(top, name).For(Sk.Use.Any);
  double[] p = b.FromModel(xAt, yTop, -50), q = b.FromModel(xAt, yTop, 50);
  SkLine l = b.Line(p[0], p[1], q[0], q[1]);
  if (l.IsVertical) { b.Vertical(l); b.DistH(b.Origin, l.Start, dn + "_x"); b.DistV(b.Origin, l.Start, dn + "_z0"); }
  else { b.Horizontal(l); b.DistV(b.Origin, l.Start, dn + "_x"); b.DistH(b.Origin, l.Start, dn + "_z0"); }
  b.Length(l, dn + "_len");
  b.Close();
}
'''

# The plate: parameters, a 200 x 120 closed profile on the Top Plane, the base flange.
PLATE_BUILD = r'''
Par.Set("sm_t", 6.35, note: "P39 thickness, 1/4 in");
Par.Set("sm_r", 6.35, note: "P39 bend radius = t (placeholder, M10)");
Par.Expr("sm_k", "0.44", note: "P39 K-factor (placeholder, M10)");
Par.Set("plate_w", 200, note: "P39 plate width, along X");
Par.Set("plate_d", 120, note: "P39 plate depth, along Z");
SkSketch s = Sk.Begin("Top Plane", "Plate profile").For(Sk.Use.Any);
SkRect r = s.CenterRect(0, 0, 200, 120); s.Coincident(r.Center, s.Origin);
s.Length(r.Bottom, "plate_w", 200).Bind("plate_w"); s.Length(r.Left, "plate_d", 120).Bind("plate_d");
s.Close();
ISketch sk = (ISketch)Feat("Plate profile").GetSpecificFeature2(); int o = 0, c = 0, u = sk.CheckFeatureUse(22, ref o, ref c);
print("P39 CheckFeatureUse(22 SHEETMETAL_BASEFLANGE) on the closed profile: " + u + " (" + SkRead.CheckUseName(u) + "), open " + o + ", closed " + c);
try
{
  IFeature f = TryBaseFlange("P39 plate", "Plate profile", 6.35, 6.35, 0.44, 0, 0);
  if (f != null) { f.Name = "P39 plate"; print("P39 plate: " + Box()); }
}
catch (Exception x) { print("P39 plate threw " + Msg(x)); }
print("P39 tree after the base flange:\n" + Tree());
'''

PLATE_READ = r'''
try
{
  print(Details("P39 made:"));
  print(ReadSm("P39 as made:"));
  print("P39 write 4.7625 / 4 / 0.42:\n  " + WriteSm(4.7625, 4, 0.42));
  doc.EditRebuild3();
  print(ReadSm("P39 after the write and EditRebuild3:"));
  print("P39 " + Box() + " (Y size 4.7625 when the thickness took)");
}
catch (Exception x) { print("P39 read / write threw " + Msg(x)); }
'''

FLANGE = r'''
try
{
  double yTop = SheetY(1), yBot = SheetY(-1);
  print("P39 sheet Y " + yBot + " .. " + yTop + " mm");
  IEdge e = Pick.EdgeAt(100, yTop, 0);
  print("P39 flange edge: " + Pick.Describe(e));
  IFeature f = TryEdgeFlange("P39 flange", e, 50, 90);
  if (f != null) { f.Name = "P39 flange"; print("P39 flange: " + Box()); print(Details("P39 flange made:")); }
}
catch (Exception x) { print("P39 flange threw " + Msg(x)); }
print("P39 tree after the edge flange:\n" + Tree());
'''

BEND = r'''
try
{
  double yTop = SheetY(1);
  BendLine("Bend line", -60, yTop);
  ISketch sk = (ISketch)Feat("Bend line").GetSpecificFeature2();
  print("P39 bend line sketch: constrained status " + sk.GetConstrainedStatus() + " (3 = fully defined)");
  IFeature f = TrySketchedBend("P39 bend", "Bend line", new double[] { 0, yTop, 30 }, 30);
  if (f != null) { f.Name = "P39 bend"; print("P39 bend: " + Box()); print(Details("P39 bend made:")); }
}
catch (Exception x) { print("P39 sketched bend threw " + Msg(x)); }
print("P39 tree after the sketched bend:\n" + Tree());
'''

# The flat pattern: its sub-features folded and flattened, its data, then folded again in a finally.
FLAT = r'''
try
{
  List<IFeature> fps = AllOf("FlatPattern");
  print("P39 FlatPattern features: " + (fps.Count == 0 ? "none; types in the tree: " + Types() : string.Join(", ", fps.Select(q => "'" + q.Name + "' suppressed " + q.IsSuppressed()).ToArray())));
  foreach (IFeature fp in fps)
  {
    print("P39 folded, sub-features of '" + fp.Name + "': " + Subs(fp));
    bool was = fp.IsSuppressed(); double v0 = Vol();
    try
    {
      if (was) print("P39 unsuppress '" + fp.Name + "': SetSuppression2(1, 1, null) -> " + fp.SetSuppression2(1, 1, null));
      doc.EditRebuild3();
      print("P39 flattened (suppressed " + fp.IsSuppressed() + "): sub-features " + Subs(fp) + "; " + Box());
      object d = fp.GetDefinition(); foreach (string i in Ifaces(d)) print("P39 " + Dump(d, i));
      for (IFeature s = fp.GetFirstSubFeature() as IFeature; s != null; s = s.GetNextSubFeature() as IFeature)
      {
        object sd = null; try { sd = s.GetDefinition(); } catch { }
        print("P39 flat sub '" + s.Name + "' [" + s.GetTypeName2() + "]: definition " + string.Join("/", Ifaces(sd).ToArray()) + "; dims " + DimsOf(s));
      }
    }
    finally
    {
      if (was) { print("P39 suppress again: SetSuppression2(0, 1, null) -> " + fp.SetSuppression2(0, 1, null)); doc.EditRebuild3(); }
      print("P39 folded again: suppressed " + fp.IsSuppressed() + ", volume " + v0 + " -> " + Vol() + " mm3; " + Box());
    }
  }
}
catch (Exception x) { print("P39 flat pattern threw " + Msg(x)); }
'''

# An equation on the thickness dimension: does it survive the rebuilds (and, in the next steps, save and reopen)?
EQUATION = r'''
try
{
  print("P39 write back 6.35 / 6.35 / 0.44:\n  " + WriteSm(6.35, 6.35, 0.44));
  List<string> cands = new List<string>(); string target = null;
  foreach (IFeature f in Walk())
    for (object dd = f.GetFirstDisplayDimension(); dd != null; dd = f.GetNextDisplayDimension(dd))
    {
      IDimension dm = ((IDisplayDimension)dd).GetDimension2(0); if (dm == null || dm.GetType() != 0) continue;
      double v = ((double[])dm.GetSystemValue3(1, null))[0] * 1000; if (Math.Abs(v - 6.35) > 1e-6) continue;
      cands.Add(dm.FullName); if (target == null && dm.FullName.IndexOf("Thick", StringComparison.OrdinalIgnoreCase) >= 0) target = dm.FullName;
    }
  print("P39 6.35 mm dimensions: " + (cands.Count == 0 ? "none" : string.Join(", ", cands.Distinct().ToArray())) + "; thickness taken as " + (target ?? "none (no name holds Thick)"));
  if (target != null)
  {
    string how; try { Par.Bind(target, "sm_t"); how = "Par.Bind ok"; } catch (Exception x) { how = "Par.Bind threw " + Msg(x); }
    print("P39 " + how + "; equations: " + Eqs());
    Par.Expr("sm_t", "5");
    doc.EditRebuild3(); print("P39 sm_t = 5, EditRebuild3: " + ReadSm("") + "; " + DimValue(target) + "; " + Box());
    doc.ForceRebuild3(false); print("P39 ForceRebuild3: " + ReadSm("") + "; " + DimValue(target) + "; " + Box());
    print("P39 equations after: " + Eqs());
  }
}
catch (Exception x) { print("P39 equation threw " + Msg(x)); }
'''

REOPENED = r'''
try
{
  print(ReadSm("P39 after save, close and reopen:"));
  print("P39 equations after reopen: " + Eqs());
  print("P39 reopened: " + Box());
  print("P39 tree after reopen:\n" + Tree());
}
catch (Exception x) { print("P39 reopen read threw " + Msg(x)); }
'''

# The channel: an open U on the Front Plane, base flange 150 deep (blind), then mid plane through ModifyDefinition.
CHANNEL_BUILD = r'''
Par.Set("sm_t", 6.35, note: "P39 thickness"); Par.Set("sm_r", 6.35, note: "P39 radius"); Par.Expr("sm_k", "0.44", note: "P39 K");
SkSketch s = Sk.Begin("Front Plane", "Channel profile").For(Sk.Use.Any);
SkPath p = s.Path(-50, 60).LineTo(-50, 0).LineTo(50, 0).LineTo(50, 60);
SkLine[] ls = p.Lines;
s.Midpoint(s.Origin, ls[1]); s.Equal(ls[0], ls[2]);
s.Length(ls[1], "web_w", 100); s.Length(ls[0], "leg_h", 60);
s.Close();
ISketch sk = (ISketch)Feat("Channel profile").GetSpecificFeature2(); int o = 0, c = 0, u = sk.CheckFeatureUse(22, ref o, ref c);
print("P39 CheckFeatureUse(22) on the open profile: " + u + " (" + SkRead.CheckUseName(u) + "), open " + o + ", closed " + c + "; status " + sk.GetConstrainedStatus());
try
{
  IFeature f = TryBaseFlange("P39 channel", "Channel profile", 6.35, 6.35, 0.44, 150, 0);
  if (f != null)
  {
    f.Name = "P39 channel"; print("P39 channel blind 150: " + Box()); print(Details("P39 channel made:"));
    object d = f.GetDefinition();
    print("P39 channel to mid plane: " + SetFirst(d, 6, "D1EndCondition", "EndCondition", "EndCondition1", "D1OffsetType"));
    bool ok = false; try { ok = f.ModifyDefinition(d, doc, null); } catch (Exception x) { print("P39 ModifyDefinition threw " + Msg(x)); }
    doc.EditRebuild3(); print("P39 channel mid plane: ModifyDefinition " + ok + "; " + Box() + " (Z -75..75 when it took)");
  }
}
catch (Exception x) { print("P39 channel threw " + Msg(x)); }
print("P39 channel tree:\n" + Tree());
'''


def ex(code):
    return ("sw_exec", {"code": code, "members": SM_MEMBERS + SM_SKETCH, "render": False})


STEPS = [
    DOCS,
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PLATE, "overwrite": True}),
    ex(PLATE_BUILD), ("expect", "P39 plate"),
    ex(PLATE_READ),
    ex(FLANGE),
    ex(BEND),
    ex(FLAT), ("expect_not", "P39 folded again: suppressed False"),
    ex(EQUATION),
    ("sw_session", {"action": "save"}),
    ("sw_session", {"action": "close", "name": PLATE}),
    ("sw_session", {"action": "open", "path": PLATE}),
    ex(REOPENED),
    ("sw_session", {"action": "close", "name": PLATE, "discard": True}),
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": CHANNEL, "overwrite": True}),
    ex(CHANNEL_BUILD),
    ("sw_session", {"action": "close", "name": CHANNEL, "discard": True}),
    RESTORE_STEP,
]
