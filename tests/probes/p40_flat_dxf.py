# P40 (docs/DESIGN.md section 6, Phase 5; N3): what does IPartDoc.ExportToDWG2 write for a sheet-metal flat pattern, and on which
# layers? It decides N3's layer rewrite in lib/FtSheet.cs (Sm.FlatDxf, DxfFile.Rewrite) and the sw_export dxf_mode flat_pattern path.
# Decides
#   - the layers, linetypes and entity counts SOLIDWORKS writes for the outline, the hole and the bend lines of a two-bend part (one
#     flange up, one down, a 20 mm hole), and the header ($ACADVER, $INSUNITS, $MEASUREMENT, $EXTMIN / $EXTMAX);
#   - whether bend lines appear with options 5 (geometry + bend lines) as the preferences stand, only with the TrueType-font and
#     SOLIDWORKS-custom-line-style DXF options, only with the Bend-Lines sketch unsuppressed, or only while the part is flattened;
#     and what hiding (BlankSketch) the Bend-Lines sketch does;
#   - whether each DXF bend line matches a flat bend line (the Bend-Lines sketch, read flattened as P41 reads it) within 0.01 mm,
#     and in which frame: the sketch's own coordinates, or after one of the 8 axis swaps / mirrors and a shift onto the DXF extents
#     (Sm.FlatDxf tries the sketch frame and the box shift only);
#   - the DXF extents against the flat's box (N3's 1:1 check), and whether the Makers licence mark is TEXT / MTEXT, a block, or
#     geometry that widens the extents;
#   - the current sw_export dxf_mode flat_pattern result for the same part, for comparison.
# Signatures assumed, and why: ExportToDWG2(path, modelPath, 1 = swExportToDWG_ExportSheetMetal, true, null, false, false, options,
# null) is the call src/Export.cs already makes (typed), options bits 1 geometry and 4 bend lines (docs/PROBES.md P40). The DXF
# preferences are found by name (every swUserPreference*_e member containing Dxf is printed with its value); only
# swDxfOutputFonts and swDxfOutputLineStyles are changed, recorded first to %LOCALAPPDATA%\sw-mcp\p40-dxf-prefs.txt and put back by
# the last step even if a variant faults. The part is built with the library; p39's members (SM_MEMBERS) only read.
# Scratch part <work_dir>\probes\p40_part.SLDPRT and p40_v*.dxf beside it; closed at the end discarding changes.
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import WORK, RESTORE_STEP  # noqa: E402
from p39_sheet_metal import SM_MEMBERS, SM_SKETCH  # noqa: E402

PART = WORK + r"\p40_part.SLDPRT"
TOOL_DXF = WORK + r"\p40_tool.dxf"
VARIANTS = {
    1: "folded, options 1 (geometry only)",
    2: "folded, options 5 (geometry + bend lines), preferences as they are",
    3: "folded, options 5, TrueType fonts + SOLIDWORKS custom line styles (both 1)",
    4: "folded, options 5, AutoCAD fonts + AutoCAD line styles (both 0)",
    5: "folded, options 5, Bend-Lines sketch suppressed",
    6: "flattened (Flat-Pattern unsuppressed), options 5",
    7: "flattened, options 5, Bend-Lines sketch hidden (BlankSketch)",
    8: "flattened, options 5, Bend-Lines sketch unsuppressed explicitly",
}

DOCS = ("sw_api_docs", {"query": "IPartDoc.ExportToDWG2;IPartDoc.ExportFlatPatternView;enum:swExportToDWG_e;enum:swUserPreferenceIntegerValue_e:*Dxf*;"
                        "enum:swUserPreferenceToggle_e:*Dxf*;enum:swUserPreferenceStringValue_e:*Dxf*;enum:swUserPreferenceDoubleValue_e:*Dxf*;"
                        "ISldWorks.SetUserPreferenceIntegerValue;IModelDoc2.BlankSketch", "max_lines": 200})

P40_MEMBERS = r'''
class P40Flat { public List<double[]> Lines = new List<double[]>(); public List<int> Dirs = new List<int>(); public double MinX, MinY, MaxX, MaxY; public string Text = ""; }
class P40Ent { public string Type, Layer = "", LType = "", Text = "", Block = ""; public List<double> X = new List<double>(), Y = new List<double>(), X2 = new List<double>(), Y2 = new List<double>(); public double Rd, A0, A1; }
static string N(double v) { return Math.Round(v, 4).ToString(CultureInfo.InvariantCulture); }
static double[] Neg(double[] v) { return new double[] { -v[0], -v[1], -v[2] }; }
// The sketch under the flat pattern that holds bend lines (IsBendLine), else the one named Bend-Lines*.
static IFeature BendLinesOf(IFeature fp)
{
  if (fp == null) return null; IFeature named = null;
  for (IFeature s = fp.GetFirstSubFeature() as IFeature; s != null; s = s.GetNextSubFeature() as IFeature)
  {
    if (s.GetTypeName2() != "ProfileFeature") continue;
    if (named == null && s.Name.StartsWith("Bend-Lines")) named = s;
    ISketch sk = s.GetSpecificFeature2() as ISketch; object[] ss = sk == null ? null : sk.GetSketchSegments() as object[];
    if (ss != null) foreach (object o in ss) { ISketchSegment g = (ISketchSegment)o; if (g.GetType() == 0 && g.IsBendLine()) return s; }
  }
  return named;
}
// The flat's bend lines (sketch coordinates, mm) with their directions, and the flat's box in the same frame; folded again after.
static P40Flat FlatRead()
{
  P40Flat r = new P40Flat(); IFeature fp = AllOf("FlatPattern").FirstOrDefault(); if (fp == null) { r.Text = "no FlatPattern feature; types: " + Types(); return r; }
  bool was = fp.IsSuppressed();
  try
  {
    if (was) { fp.SetSuppression2(1, 1, null); doc.EditRebuild3(); }
    IFeature blf = BendLinesOf(fp); ISketch bl = blf == null ? null : blf.GetSpecificFeature2() as ISketch;
    if (bl == null) { r.Text = "no bend-line sketch under '" + fp.Name + "' (" + Subs(fp) + ")"; return r; }
    SkXf xf = new SkXf(bl);
    foreach (object o in (object[])bl.GetSketchSegments())
    {
      ISketchSegment g = (ISketchSegment)o; if (g.GetType() != 0 || !g.IsBendLine()) continue;
      ISketchLine l = (ISketchLine)g; ISketchPoint a = (ISketchPoint)l.GetStartPoint2(), b = (ISketchPoint)l.GetEndPoint2();
      r.Lines.Add(new double[] { a.X * 1000, a.Y * 1000, b.X * 1000, b.Y * 1000 }); r.Dirs.Add(l.GetBendLineDirection());
    }
    double[] ax = xf.Axis(0), ay = xf.Axis(1); r.MinX = r.MinY = double.MaxValue; r.MaxX = r.MaxY = double.MinValue;
    foreach (double[] dv in new double[][] { ax, ay, Neg(ax), Neg(ay) })
    {
      double[] p = Ext(dv[0], dv[1], dv[2]); double[] sp = xf.FromModel(p[0], p[1], p[2]);
      r.MinX = Math.Min(r.MinX, sp[0]); r.MaxX = Math.Max(r.MaxX, sp[0]); r.MinY = Math.Min(r.MinY, sp[1]); r.MaxY = Math.Max(r.MaxY, sp[1]);
    }
    r.Text = "'" + blf.Name + "' in '" + fp.Name + "': " + r.Lines.Count + " bend lines " + string.Join("; ", r.Lines.Select((q, i) => "(" + N(q[0]) + ", " + N(q[1]) + ")-(" + N(q[2]) + ", " + N(q[3]) + ") dir " + r.Dirs[i]).ToArray()) +
      "; flat box " + N(r.MinX) + ", " + N(r.MinY) + " .. " + N(r.MaxX) + ", " + N(r.MaxY) + " = " + N(r.MaxX - r.MinX) + " x " + N(r.MaxY - r.MinY) + " mm (sketch frame)";
  }
  finally { if (was) { fp.SetSuppression2(0, 1, null); doc.EditRebuild3(); } }
  return r;
}
static string Export(string path, int opts)
{
  if (File.Exists(path)) File.Delete(path);
  bool ok = false; string err = ""; try { ok = ((IPartDoc)doc).ExportToDWG2(path, doc.GetPathName(), 1, true, null, false, false, opts, null); } catch (Exception x) { err = " threw " + Msg(x); }
  return "ExportToDWG2(" + Path.GetFileName(path) + ", model, 1, true, null, false, false, " + opts + ", null) -> " + ok + err + ", file " + (File.Exists(path) ? new FileInfo(path).Length + " bytes" : "missing");
}
static void Grow(double[] box, P40Ent e)
{
  Action<double, double> add = (px, py) => { box[0] = Math.Min(box[0], px); box[1] = Math.Min(box[1], py); box[2] = Math.Max(box[2], px); box[3] = Math.Max(box[3], py); };
  if (e.Type == "TEXT" || e.Type == "MTEXT" || e.Type == "INSERT" || e.Type == "ATTRIB" || e.Type == "DIMENSION" || e.X.Count == 0 || e.Y.Count == 0) return;
  if (e.Type == "CIRCLE") { add(e.X[0] - e.Rd, e.Y[0] - e.Rd); add(e.X[0] + e.Rd, e.Y[0] + e.Rd); return; }
  if (e.Type == "ARC")
  {
    double a0 = e.A0, a1 = e.A1; if (a1 < a0) a1 += 360;
    add(e.X[0] + e.Rd * Math.Cos(a0 * Math.PI / 180), e.Y[0] + e.Rd * Math.Sin(a0 * Math.PI / 180)); add(e.X[0] + e.Rd * Math.Cos(a1 * Math.PI / 180), e.Y[0] + e.Rd * Math.Sin(a1 * Math.PI / 180));
    for (int q = 0; q <= 720; q += 90) if (q > a0 && q < a1) add(e.X[0] + e.Rd * Math.Cos(q * Math.PI / 180), e.Y[0] + e.Rd * Math.Sin(q * Math.PI / 180));
    return;
  }
  for (int i = 0; i < Math.Min(e.X.Count, e.Y.Count); i++) add(e.X[i], e.Y[i]);
  for (int i = 0; i < Math.Min(e.X2.Count, e.Y2.Count); i++) add(e.X2[i], e.Y2[i]);
}
static bool Near(double ax, double ay, double bx, double by) { return Math.Abs(ax - bx) <= 0.01 && Math.Abs(ay - by) <= 0.01; }
static string Hv(Dictionary<string, string> h, string k) { string v; return h.TryGetValue(k, out v) ? v : "(none)"; }
// What the ASCII DXF holds: header, layer and linetype tables, entities by type / layer / linetype, blocks, text, extents against the
// flat, and the flat's bend lines matched to LINEs under 8 axis maps (with and without a shift onto the DXF extents).
static string DxfReport(string tag, string path, P40Flat f)
{
  if (!File.Exists(path)) return tag + " no file " + path;
  string[] L = File.ReadAllLines(path);
  if (L.Length > 0 && L[0].StartsWith("AutoCAD Binary DXF")) return tag + " BINARY DXF (" + L.Length + " lines): set the DXF output to ASCII";
  List<int> C = new List<int>(); List<string> V = new List<string>();
  for (int i = 0; i + 1 < L.Length; i += 2) { int c; C.Add(int.TryParse(L[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out c) ? c : -999); V.Add(L[i + 1].Trim()); }
  string sec = "", block = "", hv = null, tab = null, tName = "", tCol = "", tLt = "";
  Dictionary<string, string> hdr = new Dictionary<string, string>(); List<string> layers = new List<string>(), ltypes = new List<string>(); List<P40Ent> ents = new List<P40Ent>(); P40Ent cur = null;
  for (int i = 0; i < C.Count; i++)
  {
    int c = C[i]; string v = V[i];
    if (c == 0)
    {
      if (cur != null) { ents.Add(cur); cur = null; }
      if (tab == "LAYER") layers.Add(tName + " (colour " + tCol + ", " + (tLt == "" ? "?" : tLt) + ")"); else if (tab == "LTYPE") ltypes.Add(tName);
      tab = null;
      if (v == "SECTION") { sec = i + 1 < C.Count && C[i + 1] == 2 ? V[i + 1] : ""; continue; }
      if (v == "ENDSEC") { sec = ""; continue; }
      if (sec == "TABLES") { if (v == "LAYER" || v == "LTYPE") { tab = v; tName = tCol = tLt = ""; } continue; }
      if (sec == "BLOCKS" && v == "BLOCK") { block = "?"; continue; }
      if (sec == "BLOCKS" && v == "ENDBLK") { block = ""; continue; }
      if (sec == "ENTITIES" || sec == "BLOCKS") { cur = new P40Ent(); cur.Type = v; cur.Block = sec == "BLOCKS" ? "block " + block : ""; }
      continue;
    }
    if (sec == "HEADER") { if (c == 9) hv = v; else if (hv != null) hdr[hv] = hdr.ContainsKey(hv) ? hdr[hv] + " " + v : v; continue; }
    if (tab != null) { if (c == 2) tName = v; else if (c == 62) tCol = v; else if (c == 6) tLt = v; continue; }
    if (sec == "BLOCKS" && block == "?" && cur == null && c == 2) { block = v; continue; }
    if (cur == null) continue;
    double d; bool num = double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d);
    if (c == 8) cur.Layer = v; else if (c == 6) cur.LType = v; else if (c == 1 || c == 3) cur.Text += v; else if (c == 2) cur.Text += "[" + v + "]";
    else if (num) { if (c == 10) cur.X.Add(d); else if (c == 20) cur.Y.Add(d); else if (c == 11) cur.X2.Add(d); else if (c == 21) cur.Y2.Add(d); else if (c == 40 && cur.Rd == 0) cur.Rd = d; else if (c == 50) cur.A0 = d; else if (c == 51) cur.A1 = d; }
  }
  if (cur != null) ents.Add(cur);
  List<P40Ent> model = ents.Where(q => q.Block == "").ToList();
  StringBuilder b = new StringBuilder();
  b.Append(tag + " header: $ACADVER " + Hv(hdr, "$ACADVER") + ", $INSUNITS " + Hv(hdr, "$INSUNITS") + ", $MEASUREMENT " + Hv(hdr, "$MEASUREMENT") + ", $EXTMIN " + Hv(hdr, "$EXTMIN") + ", $EXTMAX " + Hv(hdr, "$EXTMAX") + ", $HANDSEED " + Hv(hdr, "$HANDSEED") + "\n");
  b.Append(tag + " layers: " + string.Join("; ", layers.ToArray()) + "\n");
  b.Append(tag + " linetypes: " + string.Join(", ", ltypes.ToArray()) + "\n");
  b.Append(tag + " entities: " + string.Join(", ", model.GroupBy(q => q.Type + " on " + q.Layer + (q.LType != "" ? " (" + q.LType + ")" : "")).Select(g => g.Count() + " " + g.Key).ToArray()) + "\n");
  b.Append(tag + " blocks: " + string.Join(", ", ents.Where(q => q.Block != "").GroupBy(q => q.Block).Select(g => "'" + g.Key + "' " + string.Join("+", g.GroupBy(q => q.Type).Select(kk => kk.Count() + " " + kk.Key).ToArray())).ToArray()) + "\n");
  foreach (P40Ent e in model) if (e.Type == "TEXT" || e.Type == "MTEXT" || e.Type == "INSERT") b.Append(tag + " " + e.Type + " on " + e.Layer + ": '" + e.Text + "' at " + (e.X.Count > 0 && e.Y.Count > 0 ? N(e.X[0]) + ", " + N(e.Y[0]) : "?") + "\n");
  double[] box = { double.MaxValue, double.MaxValue, double.MinValue, double.MinValue };
  foreach (P40Ent e in model) Grow(box, e);
  double w = box[2] - box[0], hgt = box[3] - box[1], fw = f.MaxX - f.MinX, fh = f.MaxY - f.MinY;
  b.Append(tag + " extents " + N(box[0]) + ", " + N(box[1]) + " .. " + N(box[2]) + ", " + N(box[3]) + " = " + N(w) + " x " + N(hgt) + "; flat " + N(fw) + " x " + N(fh) +
    "; sorted difference " + N(Math.Max(w, hgt) - Math.Max(fw, fh)) + " / " + N(Math.Min(w, hgt) - Math.Min(fw, fh)) + " (0.01 is N3's limit)\n");
  List<P40Ent> lines = model.Where(q => q.Type == "LINE" && q.X.Count > 0 && q.Y.Count > 0 && q.X2.Count > 0 && q.Y2.Count > 0).ToList();
  b.Append(tag + " non-continuous LINEs: " + string.Join(", ", lines.Where(q => q.LType != "" && q.LType.ToUpperInvariant() != "CONTINUOUS" && q.LType.ToUpperInvariant() != "BYLAYER").GroupBy(q => q.Layer + " " + q.LType).Select(g => g.Count() + " on " + g.Key).ToArray()) + "\n");
  if (f.Lines.Count == 0) { b.Append(tag + " bend lines: the flat has none to match (" + f.Text + ")\n"); return b.ToString(); }
  int[][] T = { new int[] { 1, 0, 0, 1 }, new int[] { -1, 0, 0, 1 }, new int[] { 1, 0, 0, -1 }, new int[] { -1, 0, 0, -1 }, new int[] { 0, 1, 1, 0 }, new int[] { 0, -1, 1, 0 }, new int[] { 0, 1, -1, 0 }, new int[] { 0, -1, -1, 0 } };
  string best = "none matched"; int bestN = 0;
  for (int k = 0; k < T.Length; k++)
  {
    int[] t = T[k]; double mx = double.MaxValue, my = double.MaxValue;
    foreach (double a in new double[] { f.MinX, f.MaxX }) foreach (double c2 in new double[] { f.MinY, f.MaxY }) { mx = Math.Min(mx, t[0] * a + t[1] * c2); my = Math.Min(my, t[2] * a + t[3] * c2); }
    for (int sh = 0; sh < 2; sh++)
    {
      double sx = sh == 1 ? box[0] - mx : 0, sy = sh == 1 ? box[1] - my : 0; List<string> hits = new List<string>(); int n = 0;
      for (int j = 0; j < f.Lines.Count; j++)
      {
        double[] q4 = f.Lines[j];
        double ax = t[0] * q4[0] + t[1] * q4[1] + sx, ay = t[2] * q4[0] + t[3] * q4[1] + sy, bx = t[0] * q4[2] + t[1] * q4[3] + sx, by = t[2] * q4[2] + t[3] * q4[3] + sy;
        P40Ent m = lines.FirstOrDefault(q => (Near(q.X[0], q.Y[0], ax, ay) && Near(q.X2[0], q.Y2[0], bx, by)) || (Near(q.X[0], q.Y[0], bx, by) && Near(q.X2[0], q.Y2[0], ax, ay)));
        if (m != null) { n++; hits.Add("bend " + (j + 1) + " (dir " + f.Dirs[j] + ") = LINE on " + m.Layer + (m.LType != "" ? " (" + m.LType + ")" : "")); }
      }
      if (n > bestN) { bestN = n; best = "map " + k + " [" + string.Join(",", t.Select(q => q.ToString()).ToArray()) + "] " + (sh == 1 ? "shifted " + N(sx) + ", " + N(sy) : "unshifted") + ": " + n + " of " + f.Lines.Count + ": " + string.Join("; ", hits.ToArray()); }
    }
  }
  b.Append(tag + " bend lines matched within 0.01 mm: " + best + "\n");
  return b.ToString();
}
static string DxfPrefs()
{
  List<string> l = new List<string>();
  foreach (string tn in new string[] { "swUserPreferenceIntegerValue_e", "swUserPreferenceToggle_e", "swUserPreferenceStringValue_e", "swUserPreferenceDoubleValue_e" })
  {
    Type t = Enm(tn); if (t == null) { l.Add(tn + " not in this interop"); continue; }
    foreach (string n in Enum.GetNames(t))
    {
      if (n.IndexOf("dxf", StringComparison.OrdinalIgnoreCase) < 0) continue;
      int id = Convert.ToInt32(Enum.Parse(t, n)); object v;
      try { v = tn.Contains("Integer") ? (object)app.GetUserPreferenceIntegerValue(id) : tn.Contains("Toggle") ? (object)app.GetUserPreferenceToggle(id) : tn.Contains("String") ? (object)app.GetUserPreferenceStringValue(id) : (object)app.GetUserPreferenceDoubleValue(id); }
      catch (Exception x) { v = "threw " + Msg(x); }
      l.Add(n + " (" + id + ") = " + Show(v));
    }
  }
  return string.Join("; ", l.ToArray());
}
static string PrefFile() { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "sw-mcp", "p40-dxf-prefs.txt"); }
static int Pref(string name) { return EnumVal("swUserPreferenceIntegerValue_e", name); }
// One export variant (see VARIANTS in p40_flat_dxf.py); every change is put back in the finally.
static string RunVariant(int v, string what)
{
  string tag = "P40 v" + v, path = Path.Combine(Path.GetDirectoryName(doc.GetPathName()), "p40_v" + v + ".dxf");
  P40Flat f = FlatRead(); StringBuilder b = new StringBuilder(tag + " = " + what + "\n" + tag + " flat: " + f.Text + "\n");
  IFeature fp = AllOf("FlatPattern").FirstOrDefault(); int fonts = Pref("swDxfOutputFonts"), styles = Pref("swDxfOutputLineStyles");
  int f0 = fonts == int.MinValue ? 0 : app.GetUserPreferenceIntegerValue(fonts), s0 = styles == int.MinValue ? 0 : app.GetUserPreferenceIntegerValue(styles);
  bool flatWas = fp != null && fp.IsSuppressed(), blWas = false, blanked = false; IFeature bl = null;
  try
  {
    if (v == 3 || v == 4)
    {
      if (fonts == int.MinValue || styles == int.MinValue) b.Append(tag + " swDxfOutputFonts / swDxfOutputLineStyles not in this interop: variant is the same as v2\n");
      else { int want = v == 3 ? 1 : 0; app.SetUserPreferenceIntegerValue(fonts, want); app.SetUserPreferenceIntegerValue(styles, want); b.Append(tag + " fonts " + f0 + " -> " + app.GetUserPreferenceIntegerValue(fonts) + ", line styles " + s0 + " -> " + app.GetUserPreferenceIntegerValue(styles) + "\n"); }
    }
    if (v >= 6 && fp != null && flatWas) { b.Append(tag + " flatten: SetSuppression2(1) -> " + fp.SetSuppression2(1, 1, null) + "\n"); doc.EditRebuild3(); }
    if (v == 5 || v == 7 || v == 8) { bl = BendLinesOf(fp); if (bl != null) blWas = bl.IsSuppressed(); else b.Append(tag + " no Bend-Lines sketch under the flat pattern\n"); }
    if (v == 5 && bl != null) { b.Append(tag + " suppress '" + bl.Name + "' (suppressed " + blWas + "): " + bl.SetSuppression2(0, 1, null) + "\n"); doc.EditRebuild3(); }
    if (v == 8 && bl != null) { b.Append(tag + " unsuppress '" + bl.Name + "' (suppressed " + blWas + "): " + bl.SetSuppression2(1, 1, null) + "\n"); doc.EditRebuild3(); }
    if (v == 7 && bl != null) { doc.ClearSelection2(true); bool sel = bl.Select2(false, 0); doc.BlankSketch(); blanked = true; doc.ClearSelection2(true); b.Append(tag + " hide '" + bl.Name + "': selected " + sel + ", Visible now " + Show(GetP(bl, "Visible")) + "\n"); }
    b.Append(tag + " state at export: flat suppressed " + (fp == null ? "?" : fp.IsSuppressed().ToString()) + (bl != null ? ", '" + bl.Name + "' suppressed " + bl.IsSuppressed() : "") + "\n");
    b.Append(tag + " " + Export(path, v == 1 ? 1 : 5) + "\n");
  }
  finally
  {
    if (blanked) { doc.ClearSelection2(true); bl.Select2(false, 0); doc.UnblankSketch(); doc.ClearSelection2(true); }
    if (bl != null && bl.IsSuppressed() != blWas) { bl.SetSuppression2(blWas ? 0 : 1, 1, null); doc.EditRebuild3(); }
    if (fp != null && fp.IsSuppressed() != flatWas) { fp.SetSuppression2(flatWas ? 0 : 1, 1, null); doc.EditRebuild3(); }
    if (fonts != int.MinValue && styles != int.MinValue) { app.SetUserPreferenceIntegerValue(fonts, f0); app.SetUserPreferenceIntegerValue(styles, s0); }
  }
  b.Append(tag + " after: flat suppressed " + (fp == null ? "?" : fp.IsSuppressed().ToString()) + (bl != null ? ", '" + bl.Name + "' suppressed " + bl.IsSuppressed() : "") + "\n");
  b.Append(DxfReport(tag, path, f));
  return b.ToString();
}
'''

# A 200 x 120 x 6.35 plate, a 20 mm hole in the middle, a 50 mm flange up at x = +100 and a 40 mm flange down at x = -100, built
# with the library (lib/FtSheet.cs, t19a passed 2026-12-12); p39's late-bound builders could not make an edge flange.
BUILD = r'''
Par.Set("sm_t", 6.35, note: "P40 thickness"); Par.Expr("sm_r", "\"sm_t\"", note: "P40 radius"); Par.Expr("sm_k", "0.44", note: "P40 K");
SkSketch s = Sk.Begin("Top Plane", "Plate profile");
SkRect r = s.CenterRect(0, 0, 200, 120); s.Coincident(r.Center, s.Origin); s.Length(r.Bottom, "plate_w", 200); s.Length(r.Left, "plate_d", 120); s.Close();
Ft.BaseFlange("Plate", "Plate profile");
double yTop = SheetY(1);
SkSketch h = Sk.Begin(Pick.FaceAt(0, yTop, 30), "Hole sketch").For(Sk.Use.Cut);
SkCircle c = h.Circle(0, 0, 20); h.Coincident(c.Center, h.Origin); h.Dia(c, "hole_d", 20); h.Close();
Ft.Cut("Hole", "Hole sketch", Ft.ThroughAllBoth());
Par.Set("up_h", 50, note: "P40 flange up, from the outer virtual sharp"); Par.Set("down_h", 40, note: "P40 flange down, from the outer virtual sharp");
Ft.EdgeFlange("Flange up", Pick.EdgeAt(100, SheetY(1), 0), "up_h");
Ft.EdgeFlange("Flange down", Pick.EdgeAt(-100, SheetY(-1), 0), "down_h");
print("P40 built: " + Box());
print("P40 tree:\n" + Tree());
'''

RECORD_PREFS = r'''
int fonts = Pref("swDxfOutputFonts"), styles = Pref("swDxfOutputLineStyles");
print("P40 DXF preferences: " + DxfPrefs());
print("P40 swDxfOutputFonts = " + fonts + ", swDxfOutputLineStyles = " + styles + " (" + int.MinValue + " = not in this interop)");
string pf = PrefFile();
if (File.Exists(pf)) print("P40 kept the earlier record " + pf + ": " + File.ReadAllText(pf).Replace("\r\n", " "));
else if (fonts != int.MinValue && styles != int.MinValue)
{
  Directory.CreateDirectory(Path.GetDirectoryName(pf));
  File.WriteAllText(pf, fonts + " " + app.GetUserPreferenceIntegerValue(fonts) + "\r\n" + styles + " " + app.GetUserPreferenceIntegerValue(styles) + "\r\n");
  print("P40 recorded " + pf + ": " + File.ReadAllText(pf).Replace("\r\n", " "));
}
'''

RESTORE_PREFS = r'''
string pf = PrefFile();
if (!File.Exists(pf)) print("P40 no DXF preference record: nothing to put back");
else
{
  bool same = true;
  foreach (string l in File.ReadAllLines(pf))
  {
    string[] kv = l.Split(' '); int id, val; if (kv.Length != 2 || !int.TryParse(kv[0], out id) || !int.TryParse(kv[1], out val)) continue;
    if (app.GetUserPreferenceIntegerValue(id) != val) { app.SetUserPreferenceIntegerValue(id, val); print("P40 put preference " + id + " back to " + val); }
    if (app.GetUserPreferenceIntegerValue(id) != val) same = false;
  }
  if (same) { File.Delete(pf); print("P40 DXF preferences match the record; deleted " + pf); } else print("P40 kept " + pf + " for the next run");
}
'''

MEMBERS = SM_MEMBERS + P40_MEMBERS


def variant(v):
    code = 'try { print(RunVariant(%d, "%s")); } catch (Exception x) { print("P40 v%d threw " + Msg(x)); }' % (v, VARIANTS[v], v)
    return ("sw_exec", {"code": code, "members": MEMBERS, "render": False, "rebuild": False})


STEPS = [
    DOCS,
    ("sw_session", {"action": "new", "kind": "part"}),
    ("sw_session", {"action": "save_as", "path": PART, "overwrite": True}),
    ("sw_exec", {"code": BUILD, "members": MEMBERS + SM_SKETCH, "render": False}), ("expect", "P40 built"),
    ("sw_session", {"action": "save"}),
    ("sw_exec", {"code": RECORD_PREFS, "members": MEMBERS, "render": False}),
] + [variant(v) for v in sorted(VARIANTS)] + [
    ("sw_exec", {"code": RESTORE_PREFS, "members": MEMBERS, "render": False}), ("expect_not", "P40 kept"),
    ("note", "P40: the current sw_export flat-pattern path on the same part, for comparison with the variants above."),
    ("sw_export", {"path": TOOL_DXF, "dxf_mode": "flat_pattern", "bend_lines": True, "overwrite": True}),
    ("sw_session", {"action": "close", "name": PART, "discard": True}),
    RESTORE_STEP,
]
