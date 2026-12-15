// sw_render: images of the active document from SOLIDWORKS' own renderer, plus window screenshots for sw_dialog. sketch: and dimensions:
// (docs/DESIGN.md D7) show named sketches and feature dimensions, normal to the first sketch; no sketch is ever opened from here.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using SolidWorks.Interop.sldworks;
using SwMcp.Shared;

namespace SwMcp
{
    public static class Shots
    {
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);

        public static byte[] Png(Bitmap b) { using (MemoryStream ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); return ms.ToArray(); } }

        public static byte[] Window(int pid)
        {
            IntPtr h; try { using (System.Diagnostics.Process pr = System.Diagnostics.Process.GetProcessById(pid)) h = pr.MainWindowHandle; } catch { return null; }
            RECT r; if (h == IntPtr.Zero || IsIconic(h) || !GetWindowRect(h, out r)) return null;
            Rectangle scr = System.Windows.Forms.SystemInformation.VirtualScreen;
            int l = Math.Max(r.L, scr.Left), t = Math.Max(r.T, scr.Top), w = Math.Min(r.R, scr.Right) - l, ht = Math.Min(r.B, scr.Bottom) - t;
            if (w < 50 || ht < 50) return null;
            using (Bitmap b = new Bitmap(w, ht))
            {
                using (Graphics g = Graphics.FromImage(b)) g.CopyFromScreen(l, t, 0, 0, new Size(w, ht));
                if (w <= 1568) return Png(b);
                int nh = (int)(ht * 1568.0 / w);
                using (Bitmap s = new Bitmap(1568, nh)) { using (Graphics g = Graphics.FromImage(s)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.DrawImage(b, 0, 0, 1568, nh); } return Png(s); }
            }
        }

        // Bounding box of everything that differs from the top-left pixel.
        public static Rectangle InkBox(Bitmap b)
        {
            BitmapData d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                byte[] px = new byte[d.Stride * b.Height]; Marshal.Copy(d.Scan0, px, 0, px.Length);
                int b0 = px[0], g0 = px[1], r0 = px[2], minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
                for (int y = 0; y < b.Height; y++)
                {
                    int row = y * d.Stride;
                    for (int x = 0; x < b.Width; x++)
                    {
                        int i = row + x * 3;
                        if (Math.Abs(px[i] - b0) + Math.Abs(px[i + 1] - g0) + Math.Abs(px[i + 2] - r0) > 24) { if (x < minX) minX = x; if (x > maxX) maxX = x; if (y < minY) minY = y; if (y > maxY) maxY = y; }
                    }
                }
                return maxX < 0 ? Rectangle.Empty : Rectangle.FromLTRB(minX, minY, maxX + 1, maxY + 1);
            }
            finally { b.UnlockBits(d); }
        }

        // Share of sampled pixels that differ from the top-left pixel: near zero means an empty picture.
        public static double Ink(Bitmap b)
        {
            Color c0 = b.GetPixel(0, 0); int n = 0, ink = 0;
            for (int y = 0; y < b.Height; y += 3) for (int x = 0; x < b.Width; x += 3)
            {
                Color c = b.GetPixel(x, y); n++;
                if (Math.Abs(c.R - c0.R) + Math.Abs(c.G - c0.G) + Math.Abs(c.B - c0.B) > 24) ink++;
            }
            return n == 0 ? 0 : 100.0 * ink / n;
        }
    }

    public static partial class Tools
    {
        static readonly Dictionary<string, int> ViewIds = MakeViews();
        static Dictionary<string, int> MakeViews()
        {
            Dictionary<string, int> d = new Dictionary<string, int>();
            d["front"] = 1; d["back"] = 2; d["left"] = 3; d["right"] = 4; d["top"] = 5; d["bottom"] = 6; d["iso"] = 7; d["isometric"] = 7; d["trimetric"] = 8; d["dimetric"] = 9; return d;
        }

        // D7: relation glyphs on the sketches shown (document toggle swViewSketchRelations). Set false if P22 finds that SaveBMP of a
        // closed sketch draws no glyphs or draws them badly.
        const bool RenderRelationGlyphs = true;

        static ToolResult Render(Dictionary<string, object> a)
        {
            ISldWorks app = Sw.App; IModelDoc2 doc = Sw.RequireDoc(); int type = doc.GetType(); bool drawing = type == 3;
            List<string> views = A.L(a, "views"); for (int i = 0; i < views.Count; i++) views[i] = views[i].ToLowerInvariant().TrimStart('*');
            bool viewsGiven = views.Count > 0;
            if (views.Count == 0 || drawing) { views.Clear(); views.Add(drawing ? "current" : "iso"); }
            foreach (string v in views) if (v != "current" && !ViewIds.ContainsKey(v)) return ToolResult.Error("Unknown view '" + v + "'. Use iso, front, back, left, right, top, bottom, trimetric, dimetric or current.");
            bool sheet = views.Count > 1 && A.S(a, "layout", "sheet") != "separate";
            int w = Math.Max(200, Math.Min(4000, A.I(a, "width", sheet ? 780 : 1400))), h = Math.Max(150, Math.Min(4000, A.I(a, "height", sheet ? 585 : 1050)));
            string zoomFeature = A.S(a, "zoom_feature", ""); double[] zoomBox = A.Doubles(a, "zoom_box"); bool clean = A.B(a, "clean", true);
            if (zoomBox != null && zoomBox.Length != 6) return ToolResult.Error("zoom_box needs six numbers in mm: x1, y1, z1, x2, y2, z2.");
            // F1 (P15): the standard views follow the part's up axis; up "y" or "z" overrides it.
            string upArg = A.S(a, "up", "").Trim().TrimStart('+').ToLowerInvariant();
            if (upArg != "" && upArg != "y" && upArg != "z") return ToolResult.Error("up must be \"y\" or \"z\", not '" + A.S(a, "up", "") + "'. Nothing was rendered.");
            // F2: section {plane, offset, reverse}: a display-only section view for the pictures, removed afterwards (P15b).
            IFeature secPlane = null; double secOff = 0; bool secRev = false; object secArg; a.TryGetValue("section", out secArg);
            if (secArg != null)
            {
                Dictionary<string, object> sec = secArg as Dictionary<string, object>;
                if (sec == null) return ToolResult.Error("section needs an object: {\"plane\": \"Front Plane\", \"offset\": 5} (offset in mm from the plane, reverse to keep the other side). Nothing was rendered.");
                if (drawing) return ToolResult.Error("section works on parts and assemblies; the active document is a drawing. Nothing was rendered.");
                string pn = A.S(sec, "plane", "Front Plane").Trim(); string pl = pn.ToLowerInvariant();
                if (pl == "front" || pl == "top" || pl == "right") pn = char.ToUpperInvariant(pn.Trim()[0]) + pl.Substring(1) + " Plane";
                Measure.Walk(doc, delegate(IFeature f, int d) { if (secPlane == null && string.Equals(f.Name, pn, StringComparison.OrdinalIgnoreCase)) secPlane = f; });
                if (secPlane == null) return ToolResult.Error("section: no plane named '" + pn + "'. Use Front Plane, Top Plane, Right Plane or a reference plane's name. Nothing was rendered.");
                if (secPlane.GetTypeName2() != "RefPlane") return ToolResult.Error("section: '" + secPlane.Name + "' is a " + secPlane.GetTypeName2() + ", not a plane. Nothing was rendered.");
                secOff = A.D(sec, "offset", 0); secRev = A.B(sec, "reverse", false);
            }
            IFeature zf = null;
            if (zoomFeature != "")
            {
                Measure.Walk(doc, delegate(IFeature f, int d) { if (zf == null && string.Equals(f.Name, zoomFeature, StringComparison.OrdinalIgnoreCase)) zf = f; });
                if (zf == null) return ToolResult.Error("No feature named '" + zoomFeature + "'.");
            }

            // Issue 17: where the PNG files go, checked before anything is rendered.
            string outDir, outStem; bool outAuto, outGiven; List<string> outMissing = new List<string>();
            string outBad = RenderOut(a, doc, views, sheet, out outDir, out outStem, out outAuto, out outGiven, outMissing);
            if (outBad != null) return ToolResult.Error(outBad);

            // D7: sketch: one name or a list (names match loosely, as in sw_inspect); dimensions: feature dimensions shown
            List<string> skNames = A.L(a, "sketch"); bool showDims = A.B(a, "dimensions", false); List<IFeature> sketches = new List<IFeature>();
            if (skNames.Count > 0)
            {
                if (type != 1) return ToolResult.Error("sketch: works on parts only; the active document is " + (drawing ? "a drawing" : "an assembly") + ". Nothing was rendered.");
                if (zf != null || zoomBox != null) return ToolResult.Error("sketch: zooms to the sketches and the part itself; leave out zoom_feature and zoom_box. Nothing was rendered.");
                HashSet<int> ids = new HashSet<int>();
                foreach (string n in skNames)
                {
                    string err; IFeature f = FindOne(doc, n, true, out err);
                    if (f == null) return ToolResult.Error(err + " Nothing was rendered.");
                    if (ids.Add(IdOf(f))) sketches.Add(f);
                }
            }
            // X7: components: the named top-level components of an assembly shown and every other one hidden, for these pictures only
            List<string> compNames = A.L(a, "components"); List<IComponent2> compTop = new List<IComponent2>(), compShow = new List<IComponent2>();
            if (compNames.Count > 0)
            {
                if (type != 2) return ToolResult.Error("components: works on assemblies only; the active document is " + (drawing ? "a drawing" : "a part") + " (a part's own pictures need no components). Nothing was rendered.");
                string cerr = RenderComponents(doc, compNames, compTop, compShow);
                if (cerr != null) return ToolResult.Error(cerr + " Nothing was rendered.");
            }
            bool compMode = compShow.Count > 0;
            List<KeyValuePair<IComponent2, bool>> compChanged = new List<KeyValuePair<IComponent2, bool>>(); List<string> compFailed = new List<string>();
            bool putBackFailed = false; Exception putBackFault = null;   // finding 5: a visibility the finally could not put back, and the error it raised
            bool sketchMode = sketches.Count > 0; string normalNote = null;
            if (sketchMode && !viewsGiven) { views.Clear(); views.Add(NormalView(sketches[0], out normalNote)); sheet = false; }
            ISketch openSk = null; try { openSk = OpenSketch.Of(doc); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }

            bool dirtyBefore = doc.GetSaveFlag();
            IModelView mv = doc.ActiveView as IModelView; object orient = null, trans = null; double scale = 0;
            try { if (mv != null) { scale = mv.Scale2; trans = mv.Translation3; if (!drawing) orient = mv.Orientation3; } } catch { }
            int docUp = 0; try { if (mv != null && !drawing) docUp = mv.UpAxisFlyout; } catch { }
            string upWhy = null, up = drawing ? "y" : RenderUp(doc, upArg, docUp, out upWhy);
            bool sectionOn = false; string sectionNote = null;
            int oldAppearance = -1, oldColor = -1; bool oldHide = false, hideSet = false, shadowSet = false; double oldAnim = -1;
            List<KeyValuePair<int, bool>> toggles = new List<KeyValuePair<int, bool>>(); List<string> missing = new List<string>();
            List<KeyValuePair<IFeature, bool>> shownHidden = new List<KeyValuePair<IFeature, bool>>(); List<string> notShown = new List<string>();
            double[] skBox = null; string dirtiedBy = null;   // the first step after which the document read as changed (P22 reads it)
            List<Bitmap> shots = new List<Bitmap>(); StringBuilder note = new StringBuilder(); string tmp = Path.Combine(Path.GetTempPath(), "sw-mcp-render-" + Guid.NewGuid().ToString("N") + ".bmp");
            try
            {
                if (clean && !drawing)
                {
                    // background appearance and colour: recorded in pref-restore.txt before they change, so a crash or an exit mid-render
                    // leaves them to be put back at the next call (as Light.cs does); both read before either is set
                    try
                    {
                        int ap = app.GetUserPreferenceIntegerValue(305), col = app.GetUserPreferenceIntegerValue(99);
                        Prefs.Remember("i", 305, ap.ToString(CultureInfo.InvariantCulture)); Prefs.Remember("i", 99, col.ToString(CultureInfo.InvariantCulture));
                        oldAppearance = ap; oldColor = col;
                        app.SetUserPreferenceIntegerValue(305, 0); app.SetUserPreferenceIntegerValue(99, 0xFFFFFF);
                    }
                    catch { }
                    // toggle 198 hides all types, sketches too: a sketch render hides planes, axes and origins one by one instead (D7, P22)
                    if (!sketchMode) { try { oldHide = doc.GetUserPreferenceToggle(198); if (!oldHide) { doc.SetUserPreferenceToggle(198, true); hideSet = true; } } catch { } }
                    try { if (app.GetUserPreferenceToggle(131)) { Prefs.Remember("t", 131, "1"); app.SetUserPreferenceToggle(131, false); shadowSet = true; } } catch { }
                    Dirt(doc, dirtyBefore, ref dirtiedBy, "the clean-render settings (background, toggle 198, shadows)");
                }
                if (sketchMode)
                {
                    DocToggle(doc, 198, false, toggles, null, null);
                    DocToggleNamed(doc, false, toggles, missing, "planes", "swDisplayPlanes");
                    DocToggleNamed(doc, false, toggles, missing, "axes", "swDisplayAxes");
                    DocToggleNamed(doc, false, toggles, missing, "temporary axes", "swDisplayTemporaryAxes");
                    DocToggleNamed(doc, false, toggles, missing, "origins", "swDisplayOrigins");
                    DocToggleNamed(doc, false, toggles, missing, "coordinate systems", "swDisplayCoordSystems", "swDisplayCoordinateSystems");
                    DocToggleNamed(doc, false, toggles, missing, "reference points", "swDisplayReferencePoints", "swDisplayPoints");
                    DocToggle(doc, 664, false, toggles, missing, "sketch planes");       // swDisplaySketchPlanes
                    DocToggle(doc, 196, true, toggles, missing, "sketches");             // swDisplaySketches
                    if (RenderRelationGlyphs) DocToggle(doc, 229, true, toggles, missing, "sketch relations");   // swViewSketchRelations
                    DocToggle(doc, 616, true, toggles, missing, "sketch dimensions");    // swHideShowSketchDimensions
                    Dirt(doc, dirtyBefore, ref dirtiedBy, "the sketch display settings (planes, axes, origins, sketches, relations, sketch dimensions)");
                }
                if (sketchMode || showDims)
                {
                    DocToggleNamed(doc, true, toggles, missing, "feature dimensions", "swDisplayFeatureDimensions", "swShowFeatureDimensions");
                    DocToggleNamed(doc, true, toggles, missing, "annotations", "swDisplayAnnotations", "swDisplayAllAnnotations");
                    Dirt(doc, dirtyBefore, ref dirtiedBy, "showing feature dimensions and annotations");
                }
                if (sketchMode)
                {
                    // the named sketches shown, hidden ones included, and every other sketch hidden, for this picture only. Hiding needs the
                    // sketch selected (IModelDoc2.BlankSketch); never while a sketch is open for editing (4.11), and the sketch is never opened.
                    if (openSk == null) ShowOnly(doc, sketches, shownHidden, notShown);
                    Dirt(doc, dirtyBefore, ref dirtiedBy, "showing and hiding sketches (UnblankSketch, BlankSketch)");
                    skBox = SketchZoomBox(doc, sketches);
                }
                if (compMode)
                {
                    // IComponent2.Visible per component (hide/show in the display state, nothing suppressed or saved); put back in the finally.
                    ShowOnlyComponents(compTop, compShow, compChanged, compFailed);
                    Dirt(doc, dirtyBefore, ref dirtiedBy, "hiding and showing components");
                    try { doc.GraphicsRedraw2(); } catch (Exception e) { if (Sw.LooksDead(e)) throw; }
                }
                try { double v = app.GetUserPreferenceDoubleValue(38); if (v != 0) { Prefs.Remember("d", 38, v.ToString("R", CultureInfo.InvariantCulture)); app.SetUserPreferenceDoubleValue(38, 0); oldAnim = v; } } catch { }
                // SaveBMP keeps the vertical field of view and spans the whole window width, so render wide and cut out what is wanted.
                double aspect = 3.0, cx = 0.5, leftFrac = 0;
                try { int[] vb = mv.GetVisibleBox() as int[]; if (vb != null && vb.Length == 4 && vb[3] > vb[1]) { aspect = (vb[2] + 1.0) / (vb[3] - vb[1]); cx = (vb[0] + vb[2]) / 2.0 / (vb[2] + 1.0); leftFrac = vb[0] / (vb[2] + 1.0); } } catch { }
                if (drawing) { aspect = (double)w / h; cx = 0.5; leftFrac = 0; }
                bool zoomed = zf != null || zoomBox != null;
                if (secPlane != null)
                {
                    IModelViewManager vm = doc.ModelViewManager;
                    // A section the user already has on is theirs: it is neither replaced nor removed afterwards.
                    SectionViewData had = null; try { had = vm.GetSectionViewData(""); } catch (Exception e) { if (Sw.LooksDead(e)) throw; }
                    IFeature hadPlane = null; try { hadPlane = had == null ? null : had.FirstPlane as IFeature; } catch { }
                    SectionViewData sd = hadPlane != null ? null : vm.CreateSectionViewData();
                    if (hadPlane != null) sectionNote = "Section: the document already shows a section view (on '" + hadPlane.Name + "'), so the pictures show it as it is; sw_render neither replaces nor removes it. ";
                    else if (sd == null) sectionNote = "Section: CreateSectionViewData returned nothing, so the pictures are not sectioned. ";
                    else
                    {
                        sd.FirstPlane = secPlane; sd.FirstOffset = secOff / 1000.0; sd.FirstReverseDirection = secRev; sd.ShowSectionCap = true;
                        sectionOn = vm.CreateSectionView(sd);
                        sectionNote = sectionOn ? "Section on '" + secPlane.Name + "' at " + Measure.N(secOff) + " mm" + (secRev ? ", other side kept" : "") + " (a display section for these pictures only; removed afterwards). "
                            : "Section: CreateSectionView refused '" + secPlane.Name + "' at " + Measure.N(secOff) + " mm, so the pictures are not sectioned. ";
                    }
                    Dirt(doc, dirtyBefore, ref dirtiedBy, "the section view");
                }
                // Views normal to a sketch are named in Y-up terms (NormalView), so they are never turned to Z up.
                string viewUp = sketchMode && !viewsGiven ? "y" : up;
                foreach (string v in views)
                {
                    if (v == "normal") NormalTo(doc, sketches[0], ref normalNote);
                    else if (v != "current" && !drawing) { doc.ShowNamedView2("", ViewIds[v]); if (viewUp != (docUp == 1 ? "z" : "y") && mv != null) TurnUp(app, mv, viewUp == "z"); }
                    if (zf != null) { zf.Select2(false, 0); doc.ViewZoomToSelection(); doc.ClearSelection2(true); try { if (mv != null) mv.ZoomByFactor(0.7); } catch { } }
                    else if (zoomBox != null) doc.ViewZoomTo2(zoomBox[0] / 1000, zoomBox[1] / 1000, zoomBox[2] / 1000, zoomBox[3] / 1000, zoomBox[4] / 1000, zoomBox[5] / 1000);
                    else if (skBox != null) doc.ViewZoomTo2(skBox[0] / 1000, skBox[1] / 1000, skBox[2] / 1000, skBox[3] / 1000, skBox[4] / 1000, skBox[5] / 1000);
                    else if (v != "current" || drawing) doc.ViewZoomtofit2();
                    Dirt(doc, dirtyBefore, ref dirtiedBy, "turning and zooming the view");
                    string axes = v != "current" && !drawing && mv != null ? ViewAxes(mv) : "";
                    if (File.Exists(tmp)) File.Delete(tmp);
                    int imgH = Math.Min(2400, (int)(h * 1.3)), imgW = Math.Min(7200, (int)(imgH * aspect));
                    bool ok = doc.SaveBMP(tmp, imgW, imgH);
                    Dirt(doc, dirtyBefore, ref dirtiedBy, "SaveBMP");
                    string label = v == "normal" ? "normal to " + sketches[0].Name : v; int inkW = 0, inkH = 0;
                    if (!ok || !File.Exists(tmp)) { note.Append(label + ": SaveBMP failed. "); continue; }
                    Bitmap cell;
                    using (Bitmap raw = new Bitmap(tmp))
                    {
                        Rectangle inkRaw = Shots.InkBox(raw); inkW = inkRaw.Width; inkH = inkRaw.Height;
                        RectangleF crop; int outW = w, outH = h; double cellAspect = (double)w / h;
                        if (v == "current" && !zoomed && !drawing) { float x0 = (float)(leftFrac * raw.Width); crop = new RectangleF(x0, 0, raw.Width - x0, raw.Height); outH = Math.Max(50, (int)(w * crop.Height / crop.Width)); }
                        else if (zoomed) { float cw = (float)(raw.Height * cellAspect); crop = new RectangleF((float)(cx * raw.Width - cw / 2), 0, cw, raw.Height); }
                        else
                        {
                            Rectangle ink = Shots.InkBox(raw);
                            if (ink.Width <= 0) { float cw = (float)(raw.Height * cellAspect); crop = new RectangleF((float)(cx * raw.Width - cw / 2), 0, cw, raw.Height); }
                            else
                            {
                                float pad = Math.Max(ink.Width, ink.Height) * 0.06f + 4; float bw = ink.Width + 2 * pad, bh = ink.Height + 2 * pad;
                                if (bw / bh < cellAspect) bw = (float)(bh * cellAspect); else bh = (float)(bw / cellAspect);
                                crop = new RectangleF(ink.X + ink.Width / 2f - bw / 2, ink.Y + ink.Height / 2f - bh / 2, bw, bh);
                            }
                        }
                        cell = new Bitmap(outW, outH, PixelFormat.Format24bppRgb);
                        using (Graphics g = Graphics.FromImage(cell))
                        {
                            g.Clear(raw.GetPixel(0, 0)); g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                            float k = outW / crop.Width; g.DrawImage(raw, new RectangleF(-crop.X * k, -crop.Y * k, raw.Width * k, raw.Height * k));
                        }
                    }
                    double inkShare = Shots.Ink(cell);
                    // F1: what is up and right in the picture, and the model's width to height in it (ink box of the full render).
                    string shape = !zoomed && clean && inkW > 0 && inkH > 0 ? ", " + Measure.N(Math.Round((double)inkW / inkH, 2)) + " wide : 1 tall" : "";
                    if (zoomed) note.Append(label + axes + (inkShare < 0.05 ? ": EMPTY PICTURE (nothing visible). " : ": ok. ")); else note.Append(label + axes + ": " + inkShare.ToString("0.0") + "% of the picture is model" + shape + (inkShare < 0.05 ? " (EMPTY PICTURE: nothing visible in this view)" : "") + ". ");
                    cell.Tag = label; shots.Add(cell);
                }
            }
            finally
            {
                if (sectionOn) { try { doc.ModelViewManager.RemoveSectionView(); } catch (Exception e) { if (Sw.LooksDead(e)) throw; } }
                // X7: every component's visibility as it was, in reverse order. A ServerFault on one is caught here so the rest of the
                // finally still runs (the other components, sketches, toggles, view, temp file; review 2026-12-12, finding 5).
                for (int i = compChanged.Count - 1; i >= 0; i--)
                {
                    int r = 0;
                    try { r = SetComponentShown(compChanged[i].Key, !compChanged[i].Value); } catch (Exception e) { if (Sw.LooksDead(e)) throw; if (putBackFault == null) putBackFault = e; r = 0; }
                    if (r != 1) { putBackFailed = true; compFailed.Add("put back the visibility of '" + CompName(compChanged[i].Key) + "' (it may still be " + (compChanged[i].Value ? "shown" : "hidden") + ")"); }
                }
                if (compChanged.Count > 0) Dirt(doc, dirtyBefore, ref dirtiedBy, "putting component visibility back");
                // sketch visibility first (it selects), then the document toggles in reverse order, then the rest as before
                for (int i = shownHidden.Count - 1; i >= 0; i--)
                {
                    bool ok = false;
                    try { ok = SetSketchShown(doc, shownHidden[i].Key, !shownHidden[i].Value); } catch (Exception e) { if (Sw.LooksDead(e)) throw; if (putBackFault == null) putBackFault = e; }
                    if (!ok) { putBackFailed = true; notShown.Add("put back the visibility of '" + NameOf(shownHidden[i].Key) + "' (it may still be " + (shownHidden[i].Value ? "shown" : "hidden") + ")"); }
                }
                try { doc.ClearSelection2(true); } catch { }
                Dirt(doc, dirtyBefore, ref dirtiedBy, "putting sketch visibility back");
                for (int i = toggles.Count - 1; i >= 0; i--) { try { doc.SetUserPreferenceToggle(toggles[i].Key, toggles[i].Value); } catch { } }
                try { if (hideSet) doc.SetUserPreferenceToggle(198, oldHide); } catch { }
                Dirt(doc, dirtyBefore, ref dirtiedBy, "putting the display settings back");
                if (shadowSet) Prefs.PutBack(app, "t", 131, "1");
                if (oldAnim >= 0) Prefs.PutBack(app, "d", 38, oldAnim.ToString("R", CultureInfo.InvariantCulture));
                if (oldAppearance >= 0) { Prefs.PutBack(app, "i", 305, oldAppearance.ToString(CultureInfo.InvariantCulture)); Prefs.PutBack(app, "i", 99, oldColor.ToString(CultureInfo.InvariantCulture)); }
                try { if (mv != null) { if (orient != null) mv.Orientation3 = (MathTransform)orient; if (scale > 0) mv.Scale2 = scale; if (trans != null) mv.Translation3 = (MathVector)trans; doc.GraphicsRedraw2(); } } catch { }
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
            // the error text carries RPC_E_SERVERFAULT when SOLIDWORKS raised one, so change tracking stops reading this session (Changes.Faulted)
            string putBackNote = !putBackFailed ? "" : "WARNING: not everything this picture changed could be put back (listed in this result)" + (putBackFault != null ? "; SOLIDWORKS raised an error doing it: " + Sw.Describe(putBackFault) : "") + ". Tell the user. ";
            if (shots.Count == 0)
            {
                List<string> nb = new List<string>(compFailed); nb.AddRange(notShown);
                return ToolResult.Error("No image was produced. " + note + (putBackFailed ? " Could not " + string.Join(", ", nb.ToArray()) + ". " + putBackNote : ""));
            }
            ToolResult res = new ToolResult();
            string head = doc.GetTitle() + (zf != null ? ", zoomed to " + zf.Name : zoomBox != null ? ", zoomed to the given box" : "") + ". " +
                (upWhy != null && views.Exists(x => x != "current" && x != "normal") && !(sketchMode && !viewsGiven) ? "Views with " + upWhy + ". " : "") + (sectionNote ?? "") + note;
            if (sketchMode) head += SketchRenderNote(sketches, normalNote, openSk, shownHidden, notShown, skBox);
            if (compMode) head += ComponentRenderNote(compTop, compShow, compChanged, compFailed);
            if (sketchMode || showDims) head += "Feature dimensions shown" + (sketchMode ? ", with the sketches' own dimensions" + (RenderRelationGlyphs ? " and relations" : "") : "") + ". ";
            if (missing.Count > 0) head += "Display settings this SOLIDWORKS did not take, left as they were: " + string.Join(", ", missing.ToArray()) + ". ";
            head += putBackNote;
            if (!dirtyBefore && doc.GetSaveFlag())
            {
                // BlankSketch and UnblankSketch always mark a part changed, even when the visibility is put back (P22, 2026-12-11). A part
                // or assembly this server made, clean before the picture, is saved again so the picture leaves no unsaved change behind;
                // on any other document nothing is saved and the note says why it reads changed. A components render (X7) never saves the
                // assembly, nor does a render whose put-back failed. An assembly is saved only as sw_session save would save it: not while
                // a user's document it uses has unsaved changes, which the save may write too (review 2026-12-12, finding 6).
                string p0 = ""; try { p0 = doc.GetPathName(); } catch { }
                bool resaved = false, userDirty = false;
                if (p0 != "" && Session.IsCreated(doc) && !drawing && !compMode && !putBackFailed)
                {
                    userDirty = type == 2 && Session.DirtyUserReferences(app, doc) != null;
                    int e0 = 0, w0 = 0;
                    if (!userDirty) { try { resaved = doc.Save3(1, ref e0, ref w0) && !doc.GetSaveFlag(); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; } }
                }
                string what = type == 2 ? "assembly" : "part";
                head += resaved ? "Saved the " + what + " again after the picture: " + (dirtiedBy ?? "the display settings") + " marks a " + what + " changed even when put back; nothing else changed. "
                    : compMode ? "Note: rendering marked the assembly as changed (" + (dirtiedBy ?? "the display settings") + "; component visibility is put back and no geometry was touched); it was not saved. "
                    : "Note: rendering marked the document as changed (view settings only; no geometry was touched" + (dirtiedBy != null ? "; first by " + dirtiedBy : "") + ")." +
                      (userDirty ? " It was not saved again: open documents it uses that this server did not create have unsaved changes, and saving the assembly may write them too. " : "");
            }
            List<byte[]> pngs = new List<byte[]>(); List<string> pngLabels = new List<string>();
            if (sheet)
            {
                int cols = 2, rows = (shots.Count + 1) / 2;
                using (Bitmap s = new Bitmap(cols * w, rows * h))
                {
                    using (Graphics g = Graphics.FromImage(s))
                    {
                        g.Clear(Color.White);
                        using (Font font = new Font("Segoe UI", 13, FontStyle.Bold)) using (Pen pen = new Pen(Color.FromArgb(200, 200, 200)))
                            for (int i = 0; i < shots.Count; i++)
                            {
                                int x = (i % cols) * w, y = (i / cols) * h; g.DrawImage(shots[i], x, y, w, h); g.DrawRectangle(pen, x, y, w - 1, h - 1);
                                g.DrawString(((string)shots[i].Tag).ToUpperInvariant(), font, Brushes.Black, x + 8, y + 6);
                            }
                    }
                    pngs.Add(Shots.Png(s)); pngLabels.Add("sheet");
                }
            }
            else foreach (Bitmap b in shots) { pngs.Add(Shots.Png(b)); pngLabels.Add((string)b.Tag); }
            foreach (Bitmap b in shots) b.Dispose();
            bool writeFailed;
            res.Text(head.TrimEnd() + "\n" + RenderWrite(pngs, pngLabels, outDir, outStem, outAuto, outMissing, out writeFailed));
            if ((writeFailed && outGiven) || putBackFailed) res.IsError = true;
            foreach (byte[] png in pngs) res.Image(png, "image/png");
            return res;
        }

        // ---- issue 17: the PNG files beside the images in the result
        // Default: <work>\renders\<document>_<yyyyMMdd-HHmmss>[_<view>].png, never over an earlier file. save_to: a .png file (several
        // separate views add _<view>) or a folder (ending in \, or existing), inside the work folder or the project folder; missing
        // folders there are created, and nothing is written at the project folder's root itself. A given file name replaces only a file this server wrote or one in the work folder (as sw_export). Returns the
        // refusal, or null.
        static string RenderOut(Dictionary<string, object> a, IModelDoc2 doc, List<string> views, bool sheet, out string dir, out string stem, out bool auto, out bool given, List<string> missing)
        {
            dir = null; stem = null; auto = true; given = false;
            string arg = A.S(a, "save_to", "").Trim().Trim('"').Trim();
            string title = ""; try { title = doc.GetTitle(); } catch { }
            string autoStem = RenderFileSafe(RenderNoExt(title)) + "_" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            if (arg == "") { dir = Path.Combine(Session.WorkDir, "renders"); stem = autoStem; }
            else
            {
                given = true;
                string where = " in the work folder " + Session.WorkDir + " or the project folder " + HostConfig.ProjectRoot;
                if (!Path.IsPathRooted(arg)) return "save_to needs a full path: a .png file or a folder (ending in \\)" + where + ". Nothing was rendered.";
                string full;
                try { full = Path.GetFullPath(arg); } catch (Exception e) { return "save_to " + arg + " is not a usable path (" + e.Message + "). Nothing was rendered."; }
                bool isDir = arg.EndsWith("\\") || arg.EndsWith("/") || Directory.Exists(full);
                if (isDir) { dir = full; stem = autoStem; }
                else
                {
                    if (!string.Equals(Path.GetExtension(full), ".png", StringComparison.OrdinalIgnoreCase))
                        return "save_to must be a .png file or a folder ending in \\, not " + Path.GetFileName(full) + ". Nothing was rendered.";
                    dir = Path.GetDirectoryName(full); stem = Path.GetFileNameWithoutExtension(full); auto = false;
                }
                while (dir.Length > 3 && (dir.EndsWith("\\") || dir.EndsWith("/"))) dir = dir.Substring(0, dir.Length - 1);
                string probe = Path.Combine(dir, "x.png");
                bool inProjects = HostConfig.ProjectRelative(probe) != null;
                if (!inProjects && !Session.InWorkDir(probe))
                    return "save_to writes only" + where + ", not " + full + ". Nothing was rendered.";
                // nothing is written at the project folder's root itself, as deliver (review 2026-12-12): dir is the drive root when the trim above stops at three characters
                if (inProjects && HostConfig.ProjectRelative(dir) == "") return "save_to writes into a project's folder inside the project folder, such as " + HostConfig.ProjectRoot + "<project>\\, never at its root itself. Nothing was rendered.";
                if (inProjects) { string why = HostConfig.ProjectRootReady(); if (why != null) return why + ", so save_to cannot write there. Nothing was rendered."; }
                if (!auto)
                    foreach (string v in (sheet || views.Count <= 1 ? new List<string> { null } : views))
                    {
                        string f = Path.Combine(dir, stem + (v == null ? "" : "_" + RenderFileSafe(v)) + ".png");
                        if (File.Exists(f) && !Session.Created.Contains(f) && !Session.InWorkDir(f))
                            return "File exists and was not written by this server: " + f + ". Choose another name. Nothing was rendered.";
                    }
            }
            string bad = Session.MissingFolders(dir, true, missing);
            return bad == null ? null : bad + " Nothing was rendered.";
        }

        // Writes the files and returns the line for the result: their paths.
        static string RenderWrite(List<byte[]> pngs, List<string> labels, string dir, string stem, bool auto, List<string> missing, out bool failed)
        {
            failed = false; List<string> written = new List<string>(), made = new List<string>();
            try
            {
                Session.MakeFolders(missing, made);
                for (int i = 0; i < pngs.Count; i++)
                {
                    string name = stem + (pngs.Count > 1 ? "_" + RenderFileSafe(labels[i]) : "");
                    string f = Path.Combine(dir, name + ".png");
                    if (auto) for (int k = 2; File.Exists(f); k++) f = Path.Combine(dir, name + "_" + k + ".png");
                    else if (File.Exists(f) && !Session.Created.Contains(f) && !Session.InWorkDir(f)) throw new IOException(f + " exists and was not written by this server");
                    File.WriteAllBytes(f, pngs[i]);
                    if (!Session.InWorkDir(f)) Session.Created.Add(f);
                    written.Add(f);
                }
            }
            catch (Exception e)
            {
                failed = true;
                return "IMAGE FILE NOT WRITTEN: " + e.Message + "." + (written.Count > 0 ? " Written before that: " + string.Join("; ", written.ToArray()) + "." : "") + Session.FoldersMadeText(made) + " The images below are complete.";
            }
            return (written.Count == 1 ? "Image file: " : "Image files: ") + string.Join("; ", written.ToArray()) + "." + Session.FoldersMadeText(made);
        }

        static string RenderNoExt(string title)
        {
            string t = (title ?? "").Trim(); string e = Path.GetExtension(t).ToLowerInvariant();
            return e == ".sldprt" || e == ".sldasm" || e == ".slddrw" ? t.Substring(0, t.Length - e.Length) : t;
        }

        static string RenderFileSafe(string s)
        {
            StringBuilder b = new StringBuilder();
            foreach (char c in (s ?? "")) b.Append(Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 || c == ' ' ? '_' : c);
            string r = b.ToString().Trim('_', '.'); return r == "" ? "render" : r;
        }

        // ---- D7 helpers
        // F1: the up axis the standard views follow. up given: that one. Else the Z axis of the part's coordinate system 'Print'
        // (Part.Start: model +Y or +Z), else SOLIDWORKS' own view setting for the document (IModelView.UpAxisFlyout: 0 Y up, 1 Z up).
        static string RenderUp(IModelDoc2 doc, string given, int docUp, out string why)
        {
            if (given != "") { why = given.ToUpperInvariant() + " up (asked)"; return given; }
            string print = "";
            if (doc.GetType() == 1)
            {
                print = "no 'Print' coordinate system";
                IPartDoc pd = doc as IPartDoc; if (pd != null && pd.FeatureByName("Print") != null)
                {
                    print = "'Print' has neither model +Y nor +Z up";
                    try
                    {
                        double[] ax = WithLib(doc, new StringBuilder(), delegate { return SwLib.Part.Axes(doc, "Print"); });
                        if (Math.Abs(ax[8] - 1) < 1e-6) { why = "Z up, from coordinate system 'Print'"; return "z"; }
                        if (Math.Abs(ax[7] - 1) < 1e-6) { why = "Y up, from coordinate system 'Print'"; return "y"; }
                    }
                    catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; print = "'Print' could not be read"; }
                }
            }
            why = docUp == 1 ? "Z up, SOLIDWORKS' view setting for this document" + (print != "" ? " (" + print + ")" : "")
                : "Y up, SOLIDWORKS' default" + (print != "" ? " (" + print + ")" : "");
            return docUp == 1 ? "z" : "y";
        }

        // " [up +Y, right +X]": the model directions up and to the right in the picture (columns 1 and 0 of Orientation3's rotation,
        // whose rows are the model axes in view space); nothing for an oblique view (iso, trimetric, dimetric).
        static string ViewAxes(IModelView mv)
        {
            try
            {
                double[] d = (double[])((MathTransform)mv.Orientation3).ArrayData;
                string up = SwLib.SkXf.AxisName(new double[] { Math.Round(d[1], 6), Math.Round(d[4], 6), Math.Round(d[7], 6) });
                string right = SwLib.SkXf.AxisName(new double[] { Math.Round(d[0], 6), Math.Round(d[3], 6), Math.Round(d[6], 6) });
                return up.StartsWith("(") || right.StartsWith("(") ? "" : " [up " + up + ", right " + right + "]";
            }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; return ""; }
        }

        // P15 (2026-12-12): SOLIDWORKS' Z-up standard views are its Y-up ones turned by C, rows (0 0 1), (1 0 0), (0 1 0), applied to
        // the rows of IModelView.Orientation3 (read under UpAxisFlyout 0 and 1: front, top, right and iso all agree). Setting
        // Orientation3 leaves the document unchanged; setting UpAxisFlyout marks it changed, so the render turns the view instead.
        static void TurnUp(ISldWorks app, IModelView mv, bool toZ)
        {
            double[] d = (double[])((MathTransform)mv.Orientation3).ArrayData; double[] n = (double[])d.Clone();
            double[] c = toZ ? new double[] { 0, 0, 1, 1, 0, 0, 0, 1, 0 } : new double[] { 0, 1, 0, 0, 0, 1, 1, 0, 0 };
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) { double x = 0; for (int k = 0; k < 3; k++) x += c[i * 3 + k] * d[k * 3 + j]; n[i * 3 + j] = x; }
            mv.Orientation3 = (MathTransform)((IMathUtility)app.GetMathUtility()).CreateTransform(n);
        }

        // The standard view that looks straight at a sketch on a principal plane; "normal" for any other plane (NormalTo then turns to it).
        static string NormalView(IFeature skf, out string how)
        {
            how = null; ISketch sk = null; bool is3d = false;
            try { sk = skf.GetSpecificFeature2() as ISketch; if (sk != null) is3d = sk.Is3D(); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
            if (sk == null || is3d) { how = "'" + skf.Name + "' is a 3D sketch, so the view is isometric"; return "iso"; }
            double[] n;
            try { n = new SwLib.SkXf(sk).Axis(2); }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; how = "the plane of '" + skf.Name + "' could not be read, so the view is isometric"; return "iso"; }
            string[] pos = { "right", "top", "front" }, neg = { "left", "bottom", "back" };
            for (int i = 0; i < 3; i++) if (Math.Abs(Math.Abs(n[i]) - 1) < 1e-6) { how = "normal to '" + skf.Name + "' (" + (n[i] > 0 ? pos[i] : neg[i]) + " view)"; return n[i] > 0 ? pos[i] : neg[i]; }
            return "normal";
        }

        // An oblique sketch plane: the named view *Normal To with the sketch selected (P22 checks it); isometric when that fails.
        static void NormalTo(IModelDoc2 doc, IFeature skf, ref string how)
        {
            bool done = false;
            try { doc.ClearSelection2(true); if (skf.Select2(false, 0)) { doc.ShowNamedView2("*Normal To", -1); done = true; } }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
            try { doc.ClearSelection2(true); } catch { }
            if (done) { how = "normal to '" + skf.Name + "' (an oblique plane: view *Normal To)"; return; }
            doc.ShowNamedView2("", 7); how = "'" + skf.Name + "' lies on an oblique plane and the view could not be turned normal to it, so the view is isometric";
        }

        static void Dirt(IModelDoc2 doc, bool before, ref string by, string what)
        {
            if (before || by != null) return;
            try { if (doc.GetSaveFlag()) by = what; } catch { }
        }

        static int ToggleId(params string[] names)
        {
            foreach (string n in names)
            {
                try { return Convert.ToInt32(Enum.Parse(typeof(SolidWorks.Interop.swconst.swUserPreferenceToggle_e), n), CultureInfo.InvariantCulture); }
                catch { }
            }
            return -1;
        }

        static void DocToggleNamed(IModelDoc2 doc, bool want, List<KeyValuePair<int, bool>> undo, List<string> missing, string what, params string[] names)
        {
            int id = ToggleId(names);
            if (id < 0) { missing.Add(what + " (" + names[0] + " not in this API)"); return; }
            DocToggle(doc, id, want, undo, missing, what);
        }

        // Sets a document display toggle for this render and keeps the old value for the finally; what goes into missing when the value
        // does not take at document level.
        static void DocToggle(IModelDoc2 doc, int id, bool want, List<KeyValuePair<int, bool>> undo, List<string> missing, string what)
        {
            try
            {
                bool was = doc.GetUserPreferenceToggle(id); if (was == want) return;
                doc.SetUserPreferenceToggle(id, want); undo.Add(new KeyValuePair<int, bool>(id, was));
                if (doc.GetUserPreferenceToggle(id) != want && missing != null) missing.Add(what);
            }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; if (missing != null) missing.Add(what); }
        }

        // swVisibilityState_e's hidden value, by name (lib/Track.cs reads it the same way); 1 when the enum cannot be read.
        static int hiddenState = int.MinValue;
        static int HiddenState()
        {
            if (hiddenState != int.MinValue) return hiddenState;
            int v = 1;
            try
            {
                Type t = typeof(SolidWorks.Interop.swconst.swUserPreferenceToggle_e).Assembly.GetType("SolidWorks.Interop.swconst.swVisibilityState_e");
                if (t != null) v = Convert.ToInt32(Enum.Parse(t, "swVisibilityStateHide"), CultureInfo.InvariantCulture);
            }
            catch { }
            hiddenState = v; return v;
        }

        // IFeature.Visible (late bound): 1 hidden, 0 shown, -1 unreadable.
        static int SketchHidden(IFeature f)
        {
            object v = LateGet(f, "Visible"); if (v == null) return -1;
            try { return Convert.ToInt32(v, CultureInfo.InvariantCulture) == HiddenState() ? 1 : 0; } catch { return -1; }
        }

        // IModelDoc2.UnblankSketch / BlankSketch on the selected sketch (late bound; P22 records whether they mark the document changed).
        static bool SetSketchShown(IModelDoc2 doc, IFeature f, bool show)
        {
            try
            {
                doc.ClearSelection2(true);
                if (!f.Select2(false, 0)) return false;
                LateCall(doc, show ? "UnblankSketch" : "BlankSketch");
                doc.ClearSelection2(true);
                int now = SketchHidden(f); return now < 0 || (now == 0) == show;
            }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; try { doc.ClearSelection2(true); } catch { } return false; }
        }

        // The named sketches shown and every other sketch hidden; changed records each change (sketch, shown now) for the finally.
        static void ShowOnly(IModelDoc2 doc, List<IFeature> named, List<KeyValuePair<IFeature, bool>> changed, List<string> failed)
        {
            HashSet<int> want = new HashSet<int>(); foreach (IFeature nf in named) want.Add(IdOf(nf));
            List<IFeature> all = new List<IFeature>();
            Measure.Walk(doc, delegate(IFeature wf, int depth) { if (IsSketchType(TypeOf(wf))) all.Add(wf); });
            foreach (IFeature f in all)
            {
                bool show = want.Contains(IdOf(f)); int hidden = SketchHidden(f);
                if (hidden < 0 || (hidden == 0) == show) continue;
                if (SetSketchShown(doc, f, show)) changed.Add(new KeyValuePair<IFeature, bool>(f, show));
                else failed.Add((show ? "show '" : "hide '") + NameOf(f) + "'");
            }
            try { doc.ClearSelection2(true); } catch { }
        }

        // The union of the sketches' extents and the part's solid bodies (model mm), padded 8 %; null when nothing could be read.
        static double[] SketchZoomBox(IModelDoc2 doc, List<IFeature> sketches)
        {
            double[] u = { double.MaxValue, double.MaxValue, double.MaxValue, double.MinValue, double.MinValue, double.MinValue }; bool any = false;
            foreach (IFeature f in sketches) { double[] b = SketchExtent(f); if (b != null) { Grow(u, b); any = true; } }
            try { double[] pb = WithLib(doc, new StringBuilder(), delegate { return SwLib.Expect.BoxOf(); }); if (pb != null) { Grow(u, pb); any = true; } }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
            if (!any) return null;
            double pad = Math.Max(2.0, 0.08 * Math.Max(u[3] - u[0], Math.Max(u[4] - u[1], u[5] - u[2])));
            for (int i = 0; i < 3; i++) { u[i] -= pad; u[i + 3] += pad; }
            return u;
        }

        static void Grow(double[] u, double[] b)
        {
            for (int i = 0; i < 3; i++) { u[i] = Math.Min(u[i], Math.Min(b[i], b[i + 3])); u[i + 3] = Math.Max(u[i + 3], Math.Max(b[i], b[i + 3])); }
        }

        // A sketch's points and arc extents in model mm, as a box; null when it has none or cannot be read.
        internal static double[] SketchExtent(IFeature f)   // also Light.FeatureBox (P33)
        {
            try
            {
                ISketch sk = f.GetSpecificFeature2() as ISketch; if (sk == null) return null;
                bool is3d = sk.Is3D(); SwLib.SkXf x = is3d ? null : new SwLib.SkXf(sk);
                double[] u = { double.MaxValue, double.MaxValue, double.MaxValue, double.MinValue, double.MinValue, double.MinValue }; bool any = false;
                object[] pts = sk.GetSketchPoints2() as object[];
                if (pts != null) foreach (object o in pts)
                {
                    ISketchPoint p = o as ISketchPoint; if (p == null) continue;
                    double[] m = is3d ? new double[] { p.X * 1000, p.Y * 1000, p.Z * 1000 } : x.ToModel(p.X * 1000, p.Y * 1000);
                    Grow(u, new double[] { m[0], m[1], m[2], m[0], m[1], m[2] }); any = true;
                }
                object[] segs = sk.GetSketchSegments() as object[];
                if (!is3d && segs != null) foreach (object o in segs)
                {
                    ISketchSegment s = o as ISketchSegment; if (s == null || s.GetType() != 1) continue;
                    ISketchArc arc = (ISketchArc)s; ISketchPoint c = (ISketchPoint)arc.GetCenterPoint2(); double r = arc.GetRadius() * 1000, cx = c.X * 1000, cy = c.Y * 1000;
                    foreach (double[] q in new double[][] { x.ToModel(cx - r, cy - r), x.ToModel(cx + r, cy + r), x.ToModel(cx - r, cy + r), x.ToModel(cx + r, cy - r) })
                    { Grow(u, new double[] { q[0], q[1], q[2], q[0], q[1], q[2] }); any = true; }
                }
                return any ? u : null;
            }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; return null; }
        }

        static string SketchRenderNote(List<IFeature> sketches, string normalNote, ISketch openSk, List<KeyValuePair<IFeature, bool>> changed, List<string> failed, double[] box)
        {
            List<string> names = new List<string>(); foreach (IFeature f in sketches) names.Add("'" + f.Name + "'");
            StringBuilder b = new StringBuilder((sketches.Count == 1 ? "Sketch " : "Sketches ") + string.Join(", ", names.ToArray()));
            if (normalNote != null) b.Append(", " + normalNote);
            b.Append(box != null ? ", zoomed to the sketches and the part. " : ". ");
            if (openSk != null)
            {
                string on = "?"; try { on = ((IFeature)openSk).Name; } catch { }
                b.Append("A sketch is open for editing ('" + on + "'): no sketch was shown or hidden, so sketches appear as they are on screen. ");
            }
            List<string> shown = new List<string>(); int hid = 0;
            foreach (KeyValuePair<IFeature, bool> c in changed) { if (c.Value) shown.Add("'" + c.Key.Name + "'"); else hid++; }
            if (shown.Count > 0) b.Append("Shown for this picture (hidden in the part): " + string.Join(", ", shown.ToArray()) + ". ");
            if (hid > 0) b.Append("Hidden for this picture: " + hid + (hid == 1 ? " other sketch. " : " other sketches. "));
            if (changed.Count > 0) b.Append("Sketch visibility was put back afterwards. ");
            if (failed.Count > 0) b.Append("Could not " + string.Join(", ", failed.ToArray()) + " (the picture shows them as they are). ");
            return b.ToString();
        }

        // ---- X7 helpers: components shown and hidden for a picture
        // The top-level components (IAssemblyDoc.GetComponents(true), P70) into top, and those named in names into show, matched as
        // sketches are (M2: case, spaces and underscores ignored; the instance number may be left out, Pin for Pin-1). The refusal, or null.
        static string RenderComponents(IModelDoc2 doc, List<string> names, List<IComponent2> top, List<IComponent2> show)
        {
            object[] cs = ((IAssemblyDoc)doc).GetComponents(true) as object[];
            if (cs != null) foreach (object o in cs) { IComponent2 c = o as IComponent2; if (c != null) top.Add(c); }
            List<string> all = new List<string>(); foreach (IComponent2 c in top) all.Add(CompName(c));
            if (top.Count == 0) return "components: " + doc.GetTitle() + " has no components to show.";
            foreach (string n in names)
            {
                string want = Fold(n); List<IComponent2> hit = new List<IComponent2>();
                foreach (IComponent2 c in top) if (Fold(CompName(c)) == want) hit.Add(c);
                if (hit.Count == 0) foreach (IComponent2 c in top) if (Fold(System.Text.RegularExpressions.Regex.Replace(CompName(c), @"-\d+$", "")) == want) hit.Add(c);
                if (hit.Count == 0) return "components: no top-level component of " + doc.GetTitle() + " is named '" + n + "' (case, spaces and underscores are ignored). Its components: " + string.Join(", ", all.ToArray()) + ".";
                if (hit.Count > 1) { List<string> hn = new List<string>(); foreach (IComponent2 c in hit) hn.Add(CompName(c)); return "components: '" + n + "' matches " + hit.Count + " components: " + string.Join(", ", hn.ToArray()) + ". Give the full instance name."; }
                if (!show.Contains(hit[0])) show.Add(hit[0]);
            }
            return null;
        }

        static string CompName(IComponent2 c) { try { return c.Name2 ?? "?"; } catch { return "?"; } }

        // IComponent2.Visible, late bound as a sketch's Visible is (swComponentVisibilityState_e, read by name: swComponentHidden 0,
        // swComponentVisible 1 when the enum cannot be read): 1 hidden, 0 shown, -1 unreadable.
        static int[] compStates;
        static int[] CompStates()
        {
            if (compStates != null) return compStates;
            int hid = 0, vis = 1;
            try
            {
                Type t = typeof(SolidWorks.Interop.swconst.swUserPreferenceToggle_e).Assembly.GetType("SolidWorks.Interop.swconst.swComponentVisibilityState_e");
                if (t != null) { hid = Convert.ToInt32(Enum.Parse(t, "swComponentHidden"), CultureInfo.InvariantCulture); vis = Convert.ToInt32(Enum.Parse(t, "swComponentVisible"), CultureInfo.InvariantCulture); }
            }
            catch { }
            compStates = new int[] { hid, vis }; return compStates;
        }
        static int ComponentHidden(IComponent2 c)
        {
            object v = LateGet(c, "Visible"); if (v == null) return -1;
            try { int s = Convert.ToInt32(v, CultureInfo.InvariantCulture); return s == CompStates()[0] ? 1 : s == CompStates()[1] ? 0 : -1; } catch { return -1; }
        }
        // 1: set and read back as asked; -1: set, but it does not read back so (it may have changed, so it is put back all the same);
        // 0: SOLIDWORKS refused the set (nothing changed).
        static int SetComponentShown(IComponent2 c, bool show)
        {
            try { c.Visible = show ? CompStates()[1] : CompStates()[0]; }   // IComponent2.Visible : int { get; set; } (sw_api_docs 2026-12-12)
            catch (Exception e)
            {
                Exception x = e is System.Reflection.TargetInvocationException && e.InnerException != null ? e.InnerException : e;
                if (Sw.LooksDead(x) || Sw.ServerFault(x)) throw x;
                return 0;
            }
            int now = ComponentHidden(c); return now >= 0 && (now == 0) == show ? 1 : -1;
        }

        // The named components shown and every other unsuppressed top-level one hidden; changed records each change (component, shown
        // now) for the finally. A component whose visibility cannot be read is left alone, so nothing is changed that cannot be put back.
        static void ShowOnlyComponents(List<IComponent2> top, List<IComponent2> show, List<KeyValuePair<IComponent2, bool>> changed, List<string> failed)
        {
            foreach (IComponent2 c in top)
            {
                bool want = show.Contains(c), sup = false; try { sup = c.IsSuppressed(); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
                if (sup) { if (want) failed.Add("show '" + CompName(c) + "' (it is suppressed)"); continue; }
                int hidden = ComponentHidden(c);
                if (hidden < 0) { failed.Add((want ? "show '" : "hide '") + CompName(c) + "' (its visibility could not be read)"); continue; }
                if ((hidden == 0) == want) continue;
                int r = SetComponentShown(c, want);
                if (r != 0) changed.Add(new KeyValuePair<IComponent2, bool>(c, want));
                if (r != 1) failed.Add((want ? "show '" : "hide '") + CompName(c) + "'");
            }
        }

        static string ComponentRenderNote(List<IComponent2> top, List<IComponent2> show, List<KeyValuePair<IComponent2, bool>> changed, List<string> failed)
        {
            List<string> shown = new List<string>(), hidden = new List<string>();
            foreach (IComponent2 c in show) shown.Add(CompName(c));
            foreach (IComponent2 c in top) if (!show.Contains(c)) hidden.Add(CompName(c));
            string hid = hidden.Count == 0 ? "none" : hidden.Count <= 12 ? string.Join(", ", hidden.ToArray()) : string.Join(", ", hidden.GetRange(0, 12).ToArray()) + " and " + (hidden.Count - 12) + " more";
            StringBuilder b = new StringBuilder("Shown for this picture: " + string.Join(", ", shown.ToArray()) + "; hidden for this picture: " + hid + ". ");
            if (changed.Count > 0) b.Append("Component visibility was put back afterwards; the assembly was not saved. ");
            if (failed.Count > 0) b.Append("Could not " + string.Join(", ", failed.ToArray()) + " (the picture shows them as they are). ");
            return b.ToString();
        }
    }
}
