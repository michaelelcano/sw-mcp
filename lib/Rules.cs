// Health of a part against the modeling rules (docs/DESIGN.md section 5, E1): what the library enforces when the assistant builds, read back
// from a saved part, including one the user edited. Read-only: it never selects, opens a sketch or edits anything, so sw-mcp.exe runs it
// out of process (sw_check health, src/CheckHealth.cs) and a script runs it through Expect.Healthy (lib/Expect.cs). Each finding is
// ERROR, NOTE or INFO, names the sketch, feature or dimension, and says the fix. The soft sketch notes (R7, R10, R19, R20, R22, R23) are
// the checks of lib/SkIntent.cs and Sk.Notes, copied onto a read-only model of a closed sketch (the Sk handles need an open sketch).
// Members whose names could not be checked against this install's interop are called late-bound (Late), so a wrong name costs one
// check and never the build. C# 5.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    // One line of the health report.
    public class RuleFinding
    {
        public string Level;    // ERROR, NOTE or INFO
        public string Rule;     // R1 ... R25, or rebuild, equations, bodies, configurations, suppressed
        public string Subject;  // sketch 'Base profile', feature 'Plate', dimension D1@Fillet1, part
        public string Feature;  // the sketch or feature it is about (the feature filter matches it); null for the whole part
        public string Text;     // what is wrong, a sentence
        public string Fix;      // what to do, a sentence; null when nothing is needed
        public string Line() { return Level + " " + Rule + " " + Subject + ": " + Text + (string.IsNullOrEmpty(Fix) ? "" : " Fix: " + Fix); }
        public override string ToString() { return Line(); }
    }

    public class HealthReport
    {
        public string Title = "", Config = "", Filter;
        public int Sketches, Features, SolidBodies, Parameters, Equations;
        public int FilterMatches;                           // sketches and features whose name contains Filter
        public List<RuleFinding> Findings = new List<RuleFinding>();
        public List<string> Checked = new List<string>();   // verbose: what was looked at
        public int Errors { get { return Findings.Count(f => f.Level == "ERROR"); } }
        public int Notes { get { return Findings.Count(f => f.Level == "NOTE"); } }
        public int Infos { get { return Findings.Count(f => f.Level == "INFO"); } }
        // docs/DESIGN.md section 5, verbatim form.
        public string Verdict { get { return Errors > 0 ? "HEALTH: " + Errors + " errors" : "HEALTH: clean (" + Notes + " notes, " + Infos + " info)"; } }

        public List<string> Lines(bool verbose)
        {
            List<string> o = new List<string>();
            o.Add("Health of '" + Title + "'" + (Config != "" ? " (configuration " + Config + ")" : "") + ": " + Sketches + (Sketches == 1 ? " sketch, " : " sketches, ") + Features +
                (Features == 1 ? " feature, " : " features, ") + SolidBodies + (SolidBodies == 1 ? " solid body, " : " solid bodies, ") + Parameters + " parameters, " + Equations + " equations" +
                (Filter != null ? "; only findings on names containing '" + Filter + "'" + (FilterMatches == 0 ? " (no sketch or feature name contains it)" : " (" + FilterMatches + " match)") : "") + ".");
            foreach (string lv in new string[] { "ERROR", "NOTE", "INFO" })
                foreach (RuleFinding f in Findings) if (f.Level == lv) o.Add(f.Line());
            if (verbose)
            {
                o.Add("Checked:");
                foreach (string c in Checked) o.Add("  " + c);
                o.Add("Not checked by sw_check health: R8, R11, R13, R15, R16 (guidance for building, not readable from a part), R18 and R21 (planned), R26 and R27 (sheet metal: Sm.Check() in an sw_exec script checks them), R28 and R34 (mates: sw_check health on the assembly), R29 (about the server's own content, not a part).");
            }
            o.Add(Verdict);
            return o;
        }
        public string Text(bool verbose) { return string.Join("\n", Lines(verbose).ToArray()); }
    }

    // A closed sketch read back, in sketch mm (2D) for the soft rules.
    internal class HcPt { public string Id; public double X, Y; public int Status = 3; public bool IsOrigin; }
    internal class HcSeg
    {
        public string Id; public int Kind;          // 0 line, 1 arc, 2 circle, 3 other
        public bool Construction; public int Status = 3;
        public HcPt Start, End, Center; public double Radius; public bool Ccw = true;
        public bool IsHorizontal { get { return Kind == 0 && Math.Abs(End.Y - Start.Y) < 1e-9; } }
        public bool IsVertical { get { return Kind == 0 && Math.Abs(End.X - Start.X) < 1e-9; } }
        public double Diameter { get { return 2 * Radius; } }
    }
    internal class HcDim
    {
        public string Name, Short, Owner;            // "hole_d", "hole_d@Hole profile", "Hole profile"
        public double Value = double.NaN; public bool IsAngle, IsCount;
        public int Kind = -1;                        // as SkDim.Kind: 0 aligned, length or angle, 1 horizontal, 2 vertical, 3 diameter, 4 radius
        public object[] Ents;                        // HcPt, HcSeg, or the id string of an entity outside the sketch
        public string Link;                          // right-hand side of the equation that drives it
        public bool Driven;                          // a reference dimension
        public string Measures;
    }
    internal class HcRel { public int Type; public List<object> Ents = new List<object>(); public List<string> Ids = new List<string>(); public string Key; }
    internal class HcSketch
    {
        public IFeature F; public ISketch S; public string Name; public bool Is3D; public int Status = 1;
        public Dictionary<string, HcPt> Pts = new Dictionary<string, HcPt>();
        public List<HcSeg> Segs = new List<HcSeg>();
        public List<HcDim> Dims = new List<HcDim>();
        public List<HcRel> Rels = new List<HcRel>();
        public HcPt Origin;
        public string Plane = "?"; public List<IFeature> Users = new List<IFeature>();
    }

    public static partial class Rules
    {
        static readonly Regex DefaultDim = new Regex(@"^(D|RD)\d+$", RegexOptions.CultureInvariant);
        static readonly Regex AutoDim = new Regex(@"^auto_\d+$", RegexOptions.CultureInvariant);
        // R22, as lib/SkIntent.cs
        static readonly Regex GenericName = new Regex(@"^(d|dim|dimension|len|length|dist|distance|val|value|size|tmp|temp|test|new|x|y|z|w|h|r|a|l|t|n|ang|angle|rad|radius|dia|diameter)\d*$", RegexOptions.CultureInvariant);
        static readonly Regex EqNames = new Regex("\"([^\"]+)\"");
        static readonly HashSet<string> DiaTokens = new HashSet<string> { "d", "dia", "diam", "diameter" };
        static readonly HashSet<string> RadTokens = new HashSet<string> { "r", "rad", "radius" };
        static readonly HashSet<string> AngTokens = new HashSet<string> { "ang", "angle", "deg" };

        // One feature of the tree, sub-features included, in tree order.
        internal class Entry { public IFeature F; public string Name = "?", Type = ""; public int Depth; public bool Suppressed, ParentSuppressed; }

        // An absorbed sketch comes twice: in the top-level order, before its feature, and as that feature's sub-feature. It is listed once;
        // ParentSuppressed is set when any feature that owns it is suppressed, so one suppression gives one INFO.
        internal static List<Entry> Walk(IModelDoc2 doc)
        {
            List<Entry> r = new List<Entry>(); Dictionary<int, Entry> seen = new Dictionary<int, Entry>();
            IFeature f = doc.FirstFeature() as IFeature; int guard = 0;
            while (f != null && guard++ < 20000) { AddEntry(f, 0, false, r, seen); f = f.GetNextFeature() as IFeature; }
            return r;
        }
        static void AddEntry(IFeature f, int depth, bool parentSuppressed, List<Entry> r, Dictionary<int, Entry> seen)
        {
            int id = 0; try { id = f.GetID(); } catch { }
            Entry had; if (id != 0 && seen.TryGetValue(id, out had)) { if (parentSuppressed) had.ParentSuppressed = true; return; }
            Entry e = new Entry(); e.F = f; e.Depth = depth; e.ParentSuppressed = parentSuppressed; if (id != 0) seen[id] = e;
            try { e.Name = f.Name; } catch { } try { e.Type = f.GetTypeName2() ?? ""; } catch { }
            try { e.Suppressed = f.IsSuppressed(); } catch { } // in the active configuration
            r.Add(e);
            if (Hidden(e.Type) && e.Type != "FtrFolder") return; // system folders (bodies, equations, lights, annotations): nothing to check inside
            IFeature c = null; try { c = f.GetFirstSubFeature() as IFeature; } catch { }
            int guard = 0;
            while (c != null && guard++ < 5000) { AddEntry(c, depth + 1, e.Suppressed || parentSuppressed, r, seen); try { c = c.GetNextSubFeature() as IFeature; } catch { c = null; } }
        }

        internal static bool Hidden(string type)
        {
            return type.EndsWith("Folder", StringComparison.Ordinal) || type == "DetailCabinet" || type == "AmbientLight" || type == "DirectionLight" || type == "SpotLight" || type == "PointLight";
        }
        internal static bool IsSketch(string type) { return type == "ProfileFeature" || type == "3DProfileFeature"; }

        // A member called through IDispatch; null when the object does not have it.
        internal static object Late(object o, string member, bool property, params object[] args)
        {
            if (o == null) return null;
            try { return o.GetType().InvokeMember(member, property ? BindingFlags.GetProperty : BindingFlags.InvokeMethod, null, o, args.Length == 0 ? null : args); }
            catch { return null; }
        }

        // Custom property names of the part (file level).
        internal static List<string> PropNames(IModelDoc2 doc)
        {
            List<string> r = new List<string>();
            try { ICustomPropertyManager pm = doc.Extension.get_CustomPropertyManager(""); string[] n = pm == null ? null : pm.GetNames() as string[]; if (n != null) r.AddRange(n); } catch { }
            return r;
        }
        internal static string Prop(IModelDoc2 doc, string name)
        {
            try
            {
                ICustomPropertyManager pm = doc.Extension.get_CustomPropertyManager(""); if (pm == null) return null;
                string val, res; bool was; pm.Get5(name, false, out val, out res, out was);
                return string.IsNullOrEmpty(val) ? null : val;
            }
            catch { return null; }
        }
        // Sketches recorded as rough sketches (R24), by name.
        internal static HashSet<string> RoughSketches(IModelDoc2 doc)
        {
            HashSet<string> r = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string n in PropNames(doc)) if (n.StartsWith("swmcp_rough:", StringComparison.OrdinalIgnoreCase)) r.Add(n.Substring(12));
            return r;
        }

        // ------------------------------------------------------------------------------------------------ the check
        // The rules on the part (doc, default the active document). feature: keep only findings about sketches, features and dimensions
        // whose name contains this text; findings about the whole part stay.
        public static HealthReport Check(IModelDoc2 doc = null, string feature = null)
        {
            if (doc == null) doc = Ctx.Model();
            if (doc.GetType() != 1) Ctx.Fail("the health check works on parts; '" + doc.GetTitle() + "' is not a part");
            HealthReport r = new HealthReport();
            r.Title = doc.GetTitle(); r.Filter = string.IsNullOrEmpty(feature) ? null : feature;
            try { IConfiguration c = doc.ConfigurationManager.ActiveConfiguration; if (c != null) r.Config = c.Name; } catch { }

            Dictionary<string, string> links = SkRead.Links(doc);
            Dictionary<string, double> lengths = null, angles = null;
            try { lengths = Par.Globals(0); angles = Par.Globals(1); r.Parameters = ParRead.List().Count; } catch { }
            HashSet<string> rough = RoughSketches(doc);
            List<Entry> tree = Walk(doc);
            // Hole Wizard's own sketches (its 3D position sketch and its profile sketch, with a Fixed point and dimensions named from the
            // hole spec): SOLIDWORKS makes and sizes them, so the sketch rules do not apply (T4 live, 2026-12-11).
            HashSet<string> wizard = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Entry e in tree)
            {
                if (e.Type != "HoleWzd") continue;
                try { IFeature sub = e.F.GetFirstSubFeature() as IFeature; while (sub != null) { if (IsSketch(sub.GetTypeName2())) wizard.Add(sub.Name); sub = sub.GetNextSubFeature() as IFeature; } } catch { }
            }

            // every dimension once, with the feature or sketch it belongs to (an extrude lists its sketch's dimensions too, PROBES P9)
            Dictionary<string, HcDim> dims = new Dictionary<string, HcDim>();
            foreach (Entry e in tree) if (!Hidden(e.Type) && !wizard.Contains(e.Name)) ReadDims(e.F, dims, links);

            HashSet<string> r3 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // sketches with an R3 error (their rebuild error folds in)
            foreach (Entry e in tree)
            {
                if (Hidden(e.Type)) continue;
                bool sketch = IsSketch(e.Type), isRough = sketch && rough.Contains(e.Name);
                string subject = (sketch ? "sketch '" : "feature '") + e.Name + "'";
                if (sketch) r.Sketches++; else if (e.Type != "OriginProfileFeature" && !(e.Type == "RefPlane" && e.Depth == 0 && (e.Name == "Front Plane" || e.Name == "Top Plane" || e.Name == "Right Plane"))) r.Features++;
                if (r.Filter != null && e.Name.IndexOf(r.Filter, StringComparison.OrdinalIgnoreCase) >= 0) r.FilterMatches++;
                if (sketch && wizard.Contains(e.Name))
                {
                    Add(r, "INFO", "wizard", subject, e.Name, "is Hole Wizard's own sketch: SOLIDWORKS makes and sizes it from the hole spec, so the sketch rules do not apply.", null);
                    continue;
                }
                if (e.Suppressed && !e.ParentSuppressed)
                    Add(r, "INFO", "suppressed", subject, e.Name, "is suppressed" + (r.Config != "" ? " in configuration " + r.Config : "") + ", so nothing below checks it.", null);
                // R14: purpose names (a rough sketch keeps its own name, R24)
                if (!isRough && Sk.DefaultFeatureName.IsMatch(e.Name))
                    Add(r, "NOTE", "R14", subject, e.Name, "has the SOLIDWORKS default name.", "give it a name that says its purpose: in an sw_exec script, Feat(\"" + e.Name + "\").Name = \"<purpose>\" (equations follow a rename).");
                if (e.Suppressed || e.ParentSuppressed) continue;
                // R5: references to other documents
                int ext = 0; object n = Late(e.F, "ListExternalFileReferencesCount", false); if (n != null) { try { ext = Convert.ToInt32(n, CultureInfo.InvariantCulture); } catch { } }
                int inContext = 0;
                if (sketch) { try { ISketch sk = e.F.GetSpecificFeature2() as ISketch; if (sk != null) inContext = sk.RelationManager.GetRelationsCount(4); } catch { } } // 4: defined in context
                // A part saved from a master's body (Cab.Assemble, W5) refers to the master on purpose: its waiver 'top-down: <master>'
                // on the feature that carries the reference turns the ERROR into a NOTE.
                string topDown = (ext > 0 || inContext > 0) ? SkRead.Waiver(doc, e.Name) : null;
                if (topDown != null && topDown.StartsWith("top-down:", StringComparison.OrdinalIgnoreCase))
                    Add(r, "NOTE", "R5", subject, e.Name, "refers to another document on purpose. Waived: " + topDown + ".", null);
                else if (ext > 0 || inContext > 0)
                    Add(r, "ERROR", "R5", subject, e.Name, "refers to another document (" + (ext > 0 ? ext + " external reference(s)" : "") + (ext > 0 && inContext > 0 ? ", " : "") +
                        (inContext > 0 ? inContext + " relation(s) defined in context" : "") + "): it changes when that document changes, or breaks when it moves.",
                        "build that geometry from this part's own datums (origin, base planes, its own faces), or break or lock the references in SOLIDWORKS (External References) if a frozen copy is meant.");
                if (sketch) CheckSketch(doc, e, isRough, dims, lengths, angles, r, r3);
                else if (dims.Values.Any(d => string.Equals(d.Owner, e.Name, StringComparison.OrdinalIgnoreCase)))
                    r.Checked.Add("feature '" + e.Name + "' [" + e.Type + "]: " + string.Join(", ", dims.Values.Where(d => string.Equals(d.Owner, e.Name, StringComparison.OrdinalIgnoreCase)).Select(d => DimText(d)).ToArray()));
            }

            // R24: a swmcp_rough property whose sketch is gone or was renamed (the sketch then gets every sketch rule again)
            foreach (string kn in rough)
            {
                if (tree.Any(x => IsSketch(x.Type) && string.Equals(x.Name, kn, StringComparison.OrdinalIgnoreCase))) continue;
                Add(r, "NOTE", "R24", "property 'swmcp_rough:" + kn + "'", kn, "names no sketch in the part: the rough sketch '" + kn + "' was renamed or deleted, so nothing is kept as drawn under that name.",
                    "if it was renamed, Rough.Keep(\"<its name now>\", \"<purpose>\") records it again; otherwise delete the property swmcp_rough:" + kn + " (File > Properties > Custom).");
            }

            // R6, R12, R17 on every dimension
            HashSet<string> suppressedOwners = new HashSet<string>(tree.Where(x => x.Suppressed || x.ParentSuppressed).Select(x => x.Name), StringComparer.OrdinalIgnoreCase);
            Dictionary<string, List<string>> driven = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (HcDim d in dims.Values)
            {
                if (suppressedOwners.Contains(d.Owner)) continue;
                bool ownerIsSketch = tree.Any(x => IsSketch(x.Type) && string.Equals(x.Name, d.Owner, StringComparison.OrdinalIgnoreCase));
                string subj = "dimension " + d.Short;
                if (AutoDim.IsMatch(d.Name))
                    Add(r, "ERROR", "R17", subj, d.Owner, "carries an automatic-dimension name (" + DimText(d) + "): nothing in a part comes from automatic dimensioning.",
                        ownerIsSketch ? "in an sw_exec script open the sketch (Sk.Edit(\"" + d.Owner + "\")), delete it (s.DeleteDim(\"" + d.Name + "\")), then add the relation or named dimension that states what it held; Close lists what is free."
                                      : "rename it for its purpose: ((IDimension)doc.Parameter(\"" + d.Short + "\")).Name = \"<purpose>\" in an sw_exec script.");
                if (rough.Contains(d.Owner)) continue;
                if (d.Driven) { List<string> l; if (!driven.TryGetValue(d.Owner, out l)) driven[d.Owner] = l = new List<string>(); l.Add(d.Name + " = " + Ctx.N(d.Value) + Unit(d)); continue; }
                if (DefaultDim.IsMatch(d.Name))
                    Add(r, "NOTE", "R6", subj, d.Owner, "has a default name (" + DimText(d) + ").",
                        "name it for what it controls: ((IDimension)doc.Parameter(\"" + d.Short + "\")).Name = \"<purpose>\" in an sw_exec script (equations that use it follow the rename).");
            }
            foreach (KeyValuePair<string, List<string>> kv in driven)
            {
                if (wizard.Contains(kv.Key)) continue;   // Hole Wizard reports its own sizes as driven, though they hold the hole (P69, T1)
                bool sk = tree.Any(x => IsSketch(x.Type) && string.Equals(x.Name, kv.Key, StringComparison.OrdinalIgnoreCase));
                Add(r, "INFO", "R12", (sk ? "sketch '" : "feature '") + kv.Key + "'", kv.Key, "has driven (reference) dimensions, which report a size and hold nothing: " + string.Join(", ", kv.Value.ToArray()) + ".", null);
            }

            Rebuild(doc, r, r3);
            EquationChecks(doc, r, suppressedOwners);
            PartChecks(doc, r);
            HashSet<string> refSkip = new HashSet<string>(rough, StringComparer.OrdinalIgnoreCase); refSkip.UnionWith(wizard);
            RefChecks(doc, r, tree, refSkip);   // R30 to R33 (lib/RulesRefs.cs)

            if (r.Filter != null) r.Findings.RemoveAll(f => f.Feature != null && f.Feature.IndexOf(r.Filter, StringComparison.OrdinalIgnoreCase) < 0);
            return r;
        }

        static void Add(HealthReport r, string level, string rule, string subject, string feature, string text, string fix)
        {
            RuleFinding f = new RuleFinding(); f.Level = level; f.Rule = rule; f.Subject = subject; f.Feature = feature; f.Text = text; f.Fix = fix; r.Findings.Add(f);
        }

        static string Unit(HcDim d) { return d.IsCount ? "" : d.IsAngle ? " deg" : " mm"; }
        static string DimText(HcDim d)
        {
            return d.Name + " = " + Ctx.N(d.Value) + Unit(d) + (d.Measures != null ? ", " + d.Measures : "") + (d.Link != null ? ", = " + d.Link.Trim() : d.Driven ? ", driven" : "");
        }

        // ------------------------------------------------------------------------------------------------ reading
        static void ReadDims(IFeature f, Dictionary<string, HcDim> dims, Dictionary<string, string> links)
        {
            IDisplayDimension dd = null; try { dd = f.GetFirstDisplayDimension() as IDisplayDimension; } catch { }
            int guard = 0;
            while (dd != null && guard++ < 5000)
            {
                try
                {
                    IDimension d = dd.GetDimension2(0);
                    if (d != null)
                    {
                        string sn = SkRead.ShortName(d.FullName), key = sn.ToLowerInvariant();
                        if (!dims.ContainsKey(key))
                        {
                            HcDim h = new HcDim(); h.Short = sn; int at = sn.IndexOf('@');
                            h.Name = at > 0 ? sn.Substring(0, at) : sn; h.Owner = at > 0 ? sn.Substring(at + 1) : f.Name;
                            bool ang; h.Value = SkRead.DimValue(d, dd, out ang); h.IsAngle = ang;
                            int pt = 0; try { pt = d.GetType(); } catch { } h.IsCount = pt == 2;
                            int ty = 0; try { ty = dd.Type2; } catch { }
                            h.Kind = ty == 2 || ty == 3 ? 0 : ty == 11 ? 1 : ty == 12 ? 2 : ty == 6 ? 3 : ty == 5 ? 4 : -1;
                            string link; links.TryGetValue(key, out link); h.Link = link;
                            bool refd = false; try { refd = d.IsReference(); } catch { }
                            int drv = 0; try { drv = d.DrivenState; } catch { }
                            h.Driven = link == null && (refd || drv == 1); // a linked dimension also reads DrivenState 1 (PROBES P8)
                            dims[key] = h;
                        }
                    }
                }
                catch { }
                try { dd = f.GetNextDisplayDimension(dd) as IDisplayDimension; } catch { dd = null; }
            }
        }

        static HcPt Pt(HcSketch h, ISketchPoint p)
        {
            string id = SkRead.PtId(p); HcPt q;
            if (!h.Pts.TryGetValue(id, out q)) { q = new HcPt(); q.Id = id; h.Pts[id] = q; }
            try { q.X = p.X * 1000; q.Y = p.Y * 1000; } catch { }
            try { q.Status = p.Status; } catch { }
            return q;
        }

        static object Map(HcSketch h, string id, Dictionary<string, HcSeg> segs)
        {
            if (id == "origin") return h.Origin;
            HcPt p; if (h.Pts.TryGetValue(id, out p)) return p;
            HcSeg s; if (segs.TryGetValue(id, out s)) return s;
            return id;
        }
        static string IdOf(object e) { HcPt p = e as HcPt; if (p != null) return p.Id; HcSeg s = e as HcSeg; if (s != null) return s.Id; return Convert.ToString(e); }

        internal static HcSketch ReadSketch(IModelDoc2 doc, IFeature f, Dictionary<string, HcDim> dims)
        {
            HcSketch h = new HcSketch(); h.F = f; h.Name = f.Name;
            h.Origin = new HcPt(); h.Origin.Id = "origin"; h.Origin.IsOrigin = true;
            ISketch sk = f.GetSpecificFeature2() as ISketch; h.S = sk; if (sk == null) return h;
            try { h.Is3D = sk.Is3D(); } catch { }
            try { h.Status = sk.GetConstrainedStatus(); } catch { }
            if (!h.Is3D) { try { double[] o = new SkXf(sk).FromModel(0, 0, 0); h.Origin.X = o[0]; h.Origin.Y = o[1]; } catch { } }
            object[] pts = null; try { pts = sk.GetSketchPoints2() as object[]; } catch { }
            if (pts != null) foreach (object po in pts) { ISketchPoint p = po as ISketchPoint; if (p != null) { try { Pt(h, p); } catch { } } }
            object[] segs = null; try { segs = sk.GetSketchSegments() as object[]; } catch { }
            if (segs != null) foreach (object so in segs)
            {
                ISketchSegment s = so as ISketchSegment; if (s == null) continue;
                HcSeg g = new HcSeg(); g.Kind = 3;
                try
                {
                    g.Id = SkRead.SegId(s); try { g.Construction = s.ConstructionGeometry; } catch { } try { g.Status = s.Status; } catch { }
                    int t = s.GetType();
                    if (t == 0) { ISketchLine l = (ISketchLine)s; g.Kind = 0; g.Start = Pt(h, (ISketchPoint)l.GetStartPoint2()); g.End = Pt(h, (ISketchPoint)l.GetEndPoint2()); }
                    else if (t == 1)
                    {
                        ISketchArc a = (ISketchArc)s; g.Center = Pt(h, (ISketchPoint)a.GetCenterPoint2()); g.Radius = a.GetRadius() * 1000;
                        if (a.IsCircle() == 1) g.Kind = 2;
                        else { g.Kind = 1; g.Start = Pt(h, (ISketchPoint)a.GetStartPoint2()); g.End = Pt(h, (ISketchPoint)a.GetEndPoint2()); try { g.Ccw = a.GetRotationDir() == 1; } catch { } }
                    }
                }
                catch { }
                // a segment that could not be read whole is kept by id only
                if (g.Kind == 0 && (g.Start == null || g.End == null) || (g.Kind == 1 || g.Kind == 2) && g.Center == null || g.Kind == 1 && (g.Start == null || g.End == null)) g.Kind = 3;
                if (g.Id != null) h.Segs.Add(g);
            }
            HashSet<string> own = new HashSet<string>(h.Pts.Keys); foreach (HcSeg g in h.Segs) own.Add(g.Id);
            Dictionary<string, HcSeg> segById = new Dictionary<string, HcSeg>(); foreach (HcSeg g in h.Segs) segById[g.Id] = g;
            Dictionary<string, HcSeg> lineByEnds = new Dictionary<string, HcSeg>();
            foreach (HcSeg g in h.Segs) if (g.Kind == 0) { lineByEnds[g.Start.Id + "|" + g.End.Id] = g; lineByEnds[g.End.Id + "|" + g.Start.Id] = g; }

            Dictionary<string, object[]> dimEnts = new Dictionary<string, object[]>();
            object[] rels = null; try { rels = sk.RelationManager.GetRelations(0) as object[]; } catch { }
            if (rels != null) foreach (object ro in rels)
            {
                ISketchRelation rl = ro as ISketchRelation; if (rl == null) continue;
                try
                {
                    object[] es = rl.GetEntities() as object[]; List<object> mapped = new List<object>(); List<string> ids = new List<string>();
                    IDisplayDimension rdd = null; try { rdd = rl.GetDisplayDimension() as IDisplayDimension; } catch { }
                    if (es != null) foreach (object e in es) ids.Add(SkRead.EntityId(e, own, f.Name));
                    if (rdd != null) SkRead.DatumIds(rdd, ids);   // a plane or axis, not a model edge (PROBES P76)
                    foreach (string id in ids) mapped.Add(Map(h, id, segById));
                    if (rdd != null) { IDimension rd = rdd.GetDimension2(0); if (rd != null) dimEnts[SkRead.ShortName(rd.FullName).ToLowerInvariant()] = mapped.ToArray(); continue; }
                    HcRel hr = new HcRel(); hr.Type = rl.GetRelationType(); hr.Ents = mapped; hr.Ids = ids; hr.Key = SkRead.RelKey(rl); h.Rels.Add(hr);
                }
                catch { }
            }

            foreach (HcDim d in dims.Values)
            {
                if (!string.Equals(d.Owner, f.Name, StringComparison.OrdinalIgnoreCase)) continue;
                object[] ents; dimEnts.TryGetValue(d.Short.ToLowerInvariant(), out ents);
                // SOLIDWORKS stores a line's length as the distance between its two end points
                if (ents != null && ents.Length == 2 && d.Kind == 0 && !d.IsAngle && ents[0] is HcPt && ents[1] is HcPt)
                {
                    HcSeg l; if (lineByEnds.TryGetValue(((HcPt)ents[0]).Id + "|" + ((HcPt)ents[1]).Id, out l)) ents = new object[] { l };
                }
                d.Ents = ents;
                if (ents != null && ents.Length > 0)
                {
                    string a = IdOf(ents[0]), b = ents.Length > 1 ? IdOf(ents[1]) : null;
                    d.Measures = d.Kind == 3 ? "diameter of " + a : d.Kind == 4 ? "radius of " + a : d.IsAngle ? "angle " + a + (b != null ? " to " + b : "") :
                        d.Kind == 1 ? "horizontal distance " + a + " to " + b : d.Kind == 2 ? "vertical distance " + a + " to " + b : b == null ? "length of " + a : "distance " + a + " to " + b;
                }
                h.Dims.Add(d);
            }

            try { object[] ps = f.GetParents() as object[]; if (ps != null) foreach (object x in ps) { IFeature pf = x as IFeature; if (pf == null) continue; string t = pf.GetTypeName2(); if (t == "OriginProfileFeature") continue; h.Plane = t == "RefPlane" ? pf.Name : "a face of " + pf.Name; break; } } catch { }
            try { object[] ch = f.GetChildren() as object[]; if (ch != null) foreach (object x in ch) { IFeature cf = x as IFeature; if (cf != null) h.Users.Add(cf); } } catch { }
            return h;
        }

        // ------------------------------------------------------------------------------------------------ one sketch
        static void CheckSketch(IModelDoc2 doc, Entry e, bool isRough, Dictionary<string, HcDim> dims, Dictionary<string, double> lengths, Dictionary<string, double> angles, HealthReport r, HashSet<string> r3)
        {
            HcSketch h = ReadSketch(doc, e.F, dims);
            string subj = "sketch '" + h.Name + "'", waiver = SkRead.Waiver(doc, h.Name);
            int st = h.Status;
            r.Checked.Add(subj + (h.Is3D ? " (3D)" : " on " + h.Plane) + ": " + SkRead.StatusName(st) + ", " + h.Segs.Count + " segments, " + h.Rels.Count + " relations, " + h.Dims.Count + " dimensions" +
                (h.Users.Count > 0 ? "; used by " + string.Join(", ", h.Users.Select(u => "'" + u.Name + "'").ToArray()) : "; not used by a feature") + (isRough ? "; rough sketch (R24)" : "") +
                (waiver != null ? "; waiver: " + waiver : ""));
            if (isRough)
            {
                // R24: kept as drawn (Rough.Keep writes swmcp_rough:<name> = "purpose ...; kept ...; was ...; fingerprint <hex>")
                string kept = Prop(doc, "swmcp_rough:" + h.Name) ?? "recorded";
                string since = "";
                Match fp = Regex.Match(kept, @"fingerprint ([0-9a-f]{16})");
                if (fp.Success)
                {
                    string now = null; try { now = SkRough.Fingerprint(doc, e.F); } catch { }
                    since = now == null ? "" : now == fp.Groups[1].Value ? " Unchanged since it was kept." : " It changed since it was kept (fingerprint now " + now + ").";
                }
                if (h.Users.Count > 0)
                    Add(r, "ERROR", "R24", subj, h.Name, "is a rough sketch kept as drawn (" + kept + ") but " + string.Join(", ", h.Users.Select(u => "'" + u.Name + "'").ToArray()) + (h.Users.Count == 1 ? " is" : " are") + " built from it: a rough sketch is a record of the user's drawing, not a profile." + since,
                        "draw the profile in a new sketch (Rough.Read(\"" + h.Name + "\"), s.Trace), point the feature at it, or, if the sketch is meant to be a real profile now, delete the property swmcp_rough:" + h.Name + " and define it (R1).");
                else
                    Add(r, "INFO", "R24", subj, h.Name, "is a rough sketch kept as drawn (" + kept + "); R1, R6, R14 and the sketch notes do not apply to it." + since, null);
            }

            // R1: fully defined
            if (!isRough && st == 2)
            {
                List<string> free = h.Pts.Values.Where(p => p.Status == 2).Select(p => p.Id).Concat(h.Segs.Where(s => s.Status == 2).Select(s => s.Id)).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
                string what = "is UNDER DEFINED" + (free.Count > 0 ? ": free " + string.Join(", ", free.Take(8).ToArray()) + (free.Count > 8 ? " and " + (free.Count - 8) + " more" : "") : "") + ".";
                bool waived = waiver != null && waiver.IndexOf("under-defined", StringComparison.OrdinalIgnoreCase) >= 0;
                if (waived) Add(r, "NOTE", "R1", subj, h.Name, what + " Waived: " + waiver + ".", "when the reason no longer holds, define it (Sk.Edit(\"" + h.Name + "\"), s.Missing(), the relations and named dimensions it lists) and close it without allowUnderDefined.");
                else Add(r, "ERROR", "R1", subj, h.Name, what, "in an sw_exec script open it (Sk.Edit(\"" + h.Name + "\")) and run s.Missing() to list each free degree of freedom, add the relation or named dimension that states the intent for each, then s.Close(); if it is meant to stay free, s.Close(allowUnderDefined: \"reason\") records a waiver.");
            }
            else if (!isRough && st == 7)
                Add(r, "NOTE", "R1", subj, h.Name, "has automatic solving switched off, so whether it is fully defined cannot be read.", "switch automatic solving back on for the sketch (Tools > Sketch Settings > Automatic Solve) and check again.");

            // R2: no Fixed relations
            List<HcRel> fixeds = h.Rels.Where(x => x.Type == 17).ToList();
            if (fixeds.Count > 0)
            {
                string on = string.Join(", ", fixeds.Select(x => string.Join(" ", x.Ids.ToArray())).ToArray());
                bool waived = waiver != null && waiver.IndexOf("fixed accepted", StringComparison.OrdinalIgnoreCase) >= 0;
                if (waived) Add(r, "NOTE", "R2", subj, h.Name, "has " + fixeds.Count + " Fixed relation(s) on " + on + ". Waived: " + waiver + ".", "when the reason no longer holds, locate those entities from the origin, a plane or model geometry instead.");
                else Add(r, "ERROR", "R2", subj, h.Name, "has " + fixeds.Count + " Fixed relation(s) on " + on + ": nothing says where those entities belong, so they stay put when the part changes.",
                    "in an Sk.Edit(\"" + h.Name + "\") script delete each (s.DeleteRelation(\"fixed\", s.Find(\"" + (fixeds[0].Ids.Count > 0 ? fixeds[0].Ids[0] : "id") + "\"))) and add the relation or named dimension that locates it from the origin, a base plane or model geometry; if Fixed is really meant, begin the sketch with allowFix: \"reason\".");
            }

            // R3: over-defined, unsolvable, dangling or broken
            int over = 0, dangling = 0, broken = 0; List<string> overText = new List<string>(), dangText = new List<string>();
            try
            {
                object[] ov = h.S == null ? null : h.S.RelationManager.GetRelations(2) as object[];
                if (ov != null) foreach (object x in ov) { if (DrivenDim(h, (ISketchRelation)x)) continue; over++; string k = SkRead.RelKey((ISketchRelation)x); HcRel m = h.Rels.FirstOrDefault(q => q.Key == k); if (m != null) overText.Add(SkRead.RelName(m.Type) + " " + string.Join(" ", m.Ids.ToArray())); }
                object[] dg = h.S == null ? null : h.S.RelationManager.GetRelations(1) as object[];
                if (dg != null) foreach (object x in dg) { dangling++; string k = SkRead.RelKey((ISketchRelation)x); HcRel m = h.Rels.FirstOrDefault(q => q.Key == k); if (m != null) dangText.Add(SkRead.RelName(m.Type) + " " + string.Join(" ", m.Ids.ToArray())); }
                if (h.S != null) broken = h.S.RelationManager.GetRelationsCount(6);
            }
            catch { }
            if (st >= 4 && st <= 6 || over > 0 || dangling > 0 || broken > 0)
            {
                List<string> parts = new List<string>();
                if (st >= 4 && st <= 6) parts.Add("is " + SkRead.StatusName(st));
                if (over > 0) parts.Add(over + " over-defining relation(s)" + (overText.Count > 0 ? " (" + string.Join("; ", overText.ToArray()) + ")" : ""));
                if (dangling > 0) parts.Add(dangling + " dangling relation(s)" + (dangText.Count > 0 ? " (" + string.Join("; ", dangText.ToArray()) + ")" : ""));
                if (broken > 0) parts.Add(broken + " broken relation(s)");
                Add(r, "ERROR", "R3", subj, h.Name, string.Join(", ", parts.ToArray()) + ".",
                    "in an Sk.Edit(\"" + h.Name + "\") script delete the relation or dimension that conflicts (sw_inspect sketch marks it OVER DEFINING or DANGLING; s.DeleteRelation, s.DeleteDim), then Close.");
                r3.Add(h.Name);
            }

            if (isRough) return;

            // R5: same-part references (INFO); the origin and the base planes are datums, not references
            List<string> refs = new List<string>();
            foreach (HcRel x in h.Rels) foreach (string id in x.Ids) if (SameRef(id)) refs.Add(SkRead.RelName(x.Type) + " to " + id);
            foreach (HcDim d in h.Dims) if (d.Ents != null) foreach (object o in d.Ents) { string id = o as string; if (id != null && SameRef(id)) refs.Add(d.Name + " to " + id); }
            refs = refs.Distinct().ToList();
            if (refs.Count > 0)
                Add(r, "INFO", "R5", subj, h.Name, "is located from other geometry of this part: " + string.Join("; ", refs.Take(6).ToArray()) + (refs.Count > 6 ? "; and " + (refs.Count - 6) + " more" : "") + ".", null);

            // R4: the profile suits its feature
            ProfileUse(h, r, subj);

            // R9: one purpose per sketch
            if (h.Segs.Count > 25) Add(r, "NOTE", "R9", subj, h.Name, "has " + h.Segs.Count + " segments.", "one purpose per sketch reads better: split it, one sketch per feature.");

            Notes(h, lengths, angles, r, subj);
        }

        // GetRelations(2) also lists a dimension SOLIDWORKS made driven because it was redundant, while the sketch reads under or fully
        // defined: a driven (reference) dimension holds nothing, so it over-defines nothing and is not counted (PROBES P76).
        static bool DrivenDim(HcSketch h, ISketchRelation x)
        {
            try
            {
                IDisplayDimension dd = x.GetDisplayDimension() as IDisplayDimension; if (dd == null) return false;
                IDimension d = dd.GetDimension2(0); if (d == null) return false;
                string sn = SkRead.ShortName(d.FullName).ToLowerInvariant();
                HcDim m = h.Dims.FirstOrDefault(q => q.Short != null && q.Short.ToLowerInvariant() == sn);
                return m != null ? m.Driven : d.IsReference();
            }
            catch { return false; }
        }

        static bool SameRef(string id) { return SkRead.IsOutside(id) && id != "origin" && !id.StartsWith("plane", StringComparison.Ordinal) && !id.StartsWith("axis", StringComparison.Ordinal); }

        static bool Thin(IFeature f)
        {
            try
            {
                object d = f.GetDefinition();
                IExtrudeFeatureData2 x = d as IExtrudeFeatureData2; if (x != null) return x.IsThinFeature();
                IRevolveFeatureData2 v = d as IRevolveFeatureData2; if (v != null) return v.IsThinFeature();
            }
            catch { }
            return false;
        }

        // R4 on the sketch's first extrude, cut or revolve (CheckFeatureUse as Close uses it, PROBES P13: 3 boss, 11 cut; a cut accepts an
        // open profile, a boss or revolve needs a closed one). Thin features take open profiles and are skipped.
        static void ProfileUse(HcSketch h, HealthReport r, string subj)
        {
            if (h.Is3D || h.S == null) return;
            IFeature user = null; int type = 0; bool needClosed = false; string what = null;
            foreach (IFeature u in h.Users)
            {
                string t = ""; try { t = u.GetTypeName2(); } catch { }
                if (t == "Extrusion" || t == "Boss") { type = 3; needClosed = true; what = "boss extrude"; }
                else if (t == "ICE" || t == "Cut") { type = 11; what = "cut extrude"; }
                // a revolve's axis is often a reference axis outside the sketch, which BASEREVOLVE (6) reports as NeedsAxis; the closed-contour
                // test of BOSSEXTRUDE (3) is the part that applies (t12's hub profile is closed with For(Sk.Use.Boss) for the same reason)
                else if (t == "Revolution" || t == "RevCut") { type = 3; needClosed = true; what = t == "RevCut" ? "revolve cut" : "revolve"; }
                else continue;
                if (Thin(u)) return;
                user = u; break;
            }
            if (user == null) return;
            int open = 0, closed = 0, res = -1;
            try { res = h.S.CheckFeatureUse(type, ref open, ref closed); } catch { return; }
            if (res == 0 && (!needClosed || closed > 0)) return;
            // CheckFeatureUse fills its open and closed counts only when it returns 0 (P34), so a failing result prints its name alone.
            string why = res != 0 ? res + ": " + SkRead.CheckUseName(res) : "0, but no closed contour; " + open + " open, " + closed + " closed contours";
            Add(r, "NOTE", "R4", subj, h.Name, "does not suit its " + what + " '" + user.Name + "' (CheckFeatureUse " + why + ").",
                "close the profile, or remove the crossing or stray entities (sw_inspect sketch lists them), so the feature uses exactly the contours it means.");
        }

        // ------------------------------------------------------------------------------------------------ the soft sketch notes
        static bool Same(HcPt a, HcPt b) { return a != null && b != null && (a.Id == b.Id || (Math.Abs(a.X - b.X) < 1e-6 && Math.Abs(a.Y - b.Y) < 1e-6 && !a.IsOrigin && !b.IsOrigin)); }
        static double[] Dir(HcSeg l) { double dx = l.End.X - l.Start.X, dy = l.End.Y - l.Start.Y, n = Math.Sqrt(dx * dx + dy * dy); return n < 1e-12 ? new double[] { 0, 0 } : new double[] { dx / n, dy / n }; }

        // The non-construction segment other than arc a that ends at p, and whether a is tangent to it there (as SkIntent.Neighbour).
        static HcSeg Neighbour(HcSketch h, HcSeg a, HcPt p, out bool tangent)
        {
            tangent = false;
            foreach (HcSeg s in h.Segs)
            {
                if (s == a || s.Construction) continue;
                if (s.Kind == 0 && (Same(s.Start, p) || Same(s.End, p)))
                {
                    double rx = p.X - a.Center.X, ry = p.Y - a.Center.Y, rn = Math.Sqrt(rx * rx + ry * ry); double[] d = Dir(s);
                    tangent = rn > 1e-9 && Math.Abs((rx * d[0] + ry * d[1]) / rn) < 1e-6; return s;
                }
                if (s.Kind == 1 && (Same(s.Start, p) || Same(s.End, p)))
                {
                    double ax = p.X - a.Center.X, ay = p.Y - a.Center.Y, bx = p.X - s.Center.X, by = p.Y - s.Center.Y;
                    double cr = ax * by - ay * bx, na = Math.Sqrt(ax * ax + ay * ay), nb = Math.Sqrt(bx * bx + by * by);
                    tangent = na > 1e-9 && nb > 1e-9 && Math.Abs(cr / (na * nb)) < 1e-6; return s;
                }
            }
            return null;
        }

        static List<double[]> ArcExtremes(HcSeg a)
        {
            List<double[]> r = new List<double[]> { new double[] { a.Start.X, a.Start.Y }, new double[] { a.End.X, a.End.Y } };
            double a1 = Math.Atan2(a.Start.Y - a.Center.Y, a.Start.X - a.Center.X), a2 = Math.Atan2(a.End.Y - a.Center.Y, a.End.X - a.Center.X);
            double lo = a.Ccw ? a1 : a2, sweep = a.Ccw ? a2 - a1 : a1 - a2; while (sweep <= 0) sweep += 2 * Math.PI;
            for (int k = 0; k < 4; k++)
            {
                double q = k * Math.PI / 2 - lo; while (q < 0) q += 2 * Math.PI; while (q >= 2 * Math.PI) q -= 2 * Math.PI;
                if (q < sweep - 1e-9) r.Add(new double[] { a.Center.X + a.Radius * Math.Cos(k * Math.PI / 2), a.Center.Y + a.Radius * Math.Sin(k * Math.PI / 2) });
            }
            return r;
        }

        static void Note(HealthReport r, string rule, string subj, string feature, string text, string fix) { Add(r, "NOTE", rule, subj, feature, text, fix); }

        static void Notes(HcSketch h, Dictionary<string, double> lengths, Dictionary<string, double> angles, HealthReport r, string subj)
        {
            string n0 = h.Name;
            List<HcDim> driving = h.Dims.Where(d => !d.Driven && !double.IsNaN(d.Value)).ToList();
            List<HcDim> free = driving.Where(d => d.Link == null).ToList();

            // R7 (a): the same size twice
            foreach (IGrouping<string, HcDim> g in free.Where(d => !d.IsCount).GroupBy(d => (d.IsAngle ? "a" : "l") + Ctx.N(d.Value)))
                if (g.Count() > 1)
                    Note(r, "R7", subj, n0, string.Join(" and ", g.Select(d => d.Name).ToArray()) + " are all " + Ctx.N(g.First().Value) + (g.First().IsAngle ? " deg" : " mm") + " and not linked.",
                        "if they are the same size by intent, make them one (Equal, or bind both to one parameter); if equal by coincidence, leave them.");
            // R7 (b): equal to a parameter but not bound to it
            if (lengths != null && angles != null && lengths.Count + angles.Count > 0)
                foreach (HcDim d in free)
                {
                    if (d.IsCount) continue;
                    Dictionary<string, double> pars = d.IsAngle ? angles : lengths;
                    string hit = pars.Where(kv => Math.Abs(kv.Value - d.Value) < 1e-6).Select(kv => kv.Key).FirstOrDefault();
                    if (hit != null) Note(r, "R7", "dimension " + d.Short, n0, d.Name + " (" + Ctx.N(d.Value) + Unit(d) + ") equals parameter '" + hit + "' but is not bound to it.",
                        "if it is that size by intent, bind it (sw_parameters bind, dimension " + d.Short + ", name " + hit + ") so it follows; if equal by coincidence, leave it.");
                }

            if (!h.Is3D)
            {
                List<HcSeg> arcs = h.Segs.Where(s => s.Kind == 1 && !s.Construction && s.Start != null && s.End != null && s.Center != null).ToList();
                // R10 (a): sketch fillets
                foreach (HcSeg a in arcs)
                {
                    bool t1, t2; HcSeg l1 = Neighbour(h, a, a.Start, out t1), l2 = Neighbour(h, a, a.End, out t2);
                    if (l1 == null || l2 == null || l1.Kind != 0 || l2.Kind != 0 || !t1 || !t2) continue;
                    double[] d1 = Dir(l1), d2 = Dir(l2); if (Math.Abs(d1[0] * d2[1] - d1[1] * d2[0]) < 1e-6) continue; // parallel: a slot end or a cap
                    Note(r, "R10", subj, n0, a.Id + " is a sketch fillet (" + Ctx.N(a.Radius) + " mm, tangent to " + l1.Id + " and " + l2.Id + ").",
                        "unless the round is the profile's own shape, draw a square corner and add a Fillet feature (Ft.Fillet), where a modeler looks for the radius.");
                }
                // R10 (b): three or more equal circles with no Equal relation and no shared parameter
                bool hasEqual = h.Rels.Any(x => x.Type == 14);
                foreach (IGrouping<string, HcSeg> g in h.Segs.Where(s => s.Kind == 2 && !s.Construction).GroupBy(cc => Ctx.N(cc.Diameter)))
                {
                    if (g.Count() < 3 || hasEqual) continue;
                    List<string> rhs = new List<string>();
                    foreach (HcSeg c in g) foreach (HcDim d in h.Dims) if (d.Link != null && d.Ents != null && d.Ents.Length == 1 && ReferenceEquals(d.Ents[0], c)) rhs.Add(d.Link.Trim().ToLowerInvariant());
                    if (rhs.GroupBy(x => x).Any(x => x.Count() > 1)) continue;
                    Note(r, "R10", subj, n0, g.Count() + " circles of " + g.Key + " mm with no Equal relation and no shared parameter.",
                        "draw one hole and pattern it (Ft.LinearPattern, Ft.CircularPattern), or tie the circles together (Equal, or one parameter).");
                }

                // R19: dimensions to a tangent point
                foreach (HcDim d in driving)
                {
                    if (d.Ents == null) continue;
                    foreach (object o in d.Ents)
                    {
                        HcPt p = o as HcPt; if (p == null || p.IsOrigin) continue;
                        foreach (HcSeg a in arcs)
                        {
                            if (!Same(a.Start, p) && !Same(a.End, p)) continue;
                            bool t; HcSeg nb = Neighbour(h, a, p, out t); if (nb == null || !t) continue;
                            Note(r, "R19", "dimension " + d.Short, n0, d.Name + " measures to " + p.Id + ", where arc " + a.Id + " meets " + nb.Id + " (a tangent point): it moves when the radius changes.",
                                "measure to the line itself or to the arc's centre.");
                            break;
                        }
                    }
                }

                // R20: centred on an origin axis but located from the origin to one side
                double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue;
                foreach (HcSeg s in h.Segs)
                {
                    if (s.Construction) continue;
                    if (s.Kind == 0) foreach (HcPt p in new HcPt[] { s.Start, s.End }) { x0 = Math.Min(x0, p.X); x1 = Math.Max(x1, p.X); y0 = Math.Min(y0, p.Y); y1 = Math.Max(y1, p.Y); }
                    if (s.Kind == 1 && s.Start != null && s.End != null) foreach (double[] p in ArcExtremes(s)) { x0 = Math.Min(x0, p[0]); x1 = Math.Max(x1, p[0]); y0 = Math.Min(y0, p[1]); y1 = Math.Max(y1, p[1]); }
                    if (s.Kind == 2) { x0 = Math.Min(x0, s.Center.X - s.Radius); x1 = Math.Max(x1, s.Center.X + s.Radius); y0 = Math.Min(y0, s.Center.Y - s.Radius); y1 = Math.Max(y1, s.Center.Y + s.Radius); }
                }
                if (x0 < x1)
                    foreach (HcDim d in free)
                    {
                        if (d.Ents == null || d.Ents.Length != 2 || d.IsAngle || d.Kind < 0 || d.Kind > 2) continue;
                        HcPt o0 = d.Ents[0] as HcPt, o1 = d.Ents[1] as HcPt;
                        object other = o0 != null && o0.IsOrigin ? d.Ents[1] : o1 != null && o1.IsOrigin ? d.Ents[0] : null;
                        if (other == null) continue;
                        for (int axis = 0; axis < 2; axis++)
                        {
                            if (axis == 0 && d.Kind == 2 || axis == 1 && d.Kind == 1) continue;
                            double lo = axis == 0 ? x0 : y0, hi = axis == 0 ? x1 : y1, o = axis == 0 ? h.Origin.X : h.Origin.Y;
                            if (Math.Abs((lo + hi) / 2 - o) > 1e-6 || hi - lo < 1e-6) continue;
                            double? at = null; HcPt p = other as HcPt; HcSeg l = other as HcSeg;
                            // an aligned dimension to a point measures along this axis only when the point is level with the origin across it
                            if (p != null && (d.Kind != 0 || Math.Abs(axis == 0 ? p.Y - h.Origin.Y : p.X - h.Origin.X) < 1e-6)) at = axis == 0 ? p.X : p.Y;
                            else if (l != null && l.Kind == 0 && (axis == 0 ? l.IsVertical : l.IsHorizontal)) at = axis == 0 ? l.Start.X : l.Start.Y;
                            if (at == null || Math.Abs(Math.Abs(at.Value - o) - (hi - lo) / 2) > 1e-6) continue;
                            Note(r, "R20", "dimension " + d.Short, n0, "'" + h.Name + "' is centred on the origin's " + (axis == 0 ? "vertical" : "horizontal") + " axis, but " + d.Name + " (" + Ctx.N(d.Value) +
                                " mm) locates it from the origin to one side, so changing its " + (axis == 0 ? "width" : "height") + " moves only that side.",
                                "if it is centred by intent, hold it centred (Midpoint of the origin on a line across it, a CenterRect centre on the origin, or Symmetric about a centre line) and delete " + d.Name + ".");
                        }
                    }
            }

            // R22: names that do not say what they control
            foreach (HcDim d in h.Dims)
            {
                string n = d.Name ?? ""; if (DefaultDim.IsMatch(n) || AutoDim.IsMatch(n)) continue; // R6 and R17 say those
                string[] tok = n.Split('_'); string last = tok[tok.Length - 1]; string ds = "dimension " + d.Short;
                const string fix = "rename it for its purpose: ((IDimension)doc.Parameter(\"{0}\")).Name = \"<purpose>\" in an sw_exec script.";
                if (GenericName.IsMatch(n)) { Note(r, "R22", ds, n0, n + " does not say what it controls (" + (d.Measures ?? Ctx.N(d.Value) + Unit(d)) + ").", string.Format(fix, d.Short) + " Such as hole_x, plate_w or slot_len."); continue; }
                if (d.Kind == 4 && DiaTokens.Contains(last)) Note(r, "R22", ds, n0, n + " is a radius (" + Ctx.N(d.Value) + " mm); a name ending in _" + last + " reads as a diameter.", string.Format(fix, d.Short));
                if (d.Kind == 3 && RadTokens.Contains(last)) Note(r, "R22", ds, n0, n + " is a diameter (" + Ctx.N(d.Value) + " mm); a name ending in _" + last + " reads as a radius.", string.Format(fix, d.Short));
                if (!d.IsAngle && !d.IsCount && d.Kind >= 0 && AngTokens.Contains(last)) Note(r, "R22", ds, n0, n + " is a length (" + Ctx.N(d.Value) + " mm); a name ending in _" + last + " reads as an angle.", string.Format(fix, d.Short));
            }

            // R23 (b): a sketch dimension driven by an equation of two or more parameters (the user's rule, 2026-12-15: no
            // equation-driven dimensions unless asked, or to reference a common dimension); one parameter, scaled or not, is a common dimension
            foreach (HcDim d in driving)
            {
                if (d.Link == null) continue;
                List<string> names = EqNames.Matches(d.Link).Cast<Match>().Select(m => m.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (names.Count < 2) continue;
                Note(r, "R23", "dimension " + d.Short, n0, d.Name + " (" + Ctx.N(d.Value) + Unit(d) + ") is driven by an equation of " + names.Count + " parameters: " + d.Link.Trim() + ".",
                    "dimension the size that was designed instead (a thickness, a gap, a pitch) as a plain value, or bind it to the one shared parameter it is; keep the equation only if the user asked for it.");
            }

            // R23 (a): values that look derived
            foreach (HcDim d in free)
            {
                if (d.IsCount) continue;
                double scale = d.IsAngle ? 100 : 1000, v = d.Value * scale;
                if (Math.Abs(v - Math.Round(v)) > 1e-6 * scale)
                    Note(r, "R23", "dimension " + d.Short, n0, d.Name + " = " + Ctx.N(d.Value) + (d.IsAngle ? " deg has more than 2 decimals" : " mm has more than 3 decimals") + " and no parameter.",
                        "if it comes from other sizes, dimension the size that was designed instead (a thickness, a gap, a pocket) so the value is a round design value; bind it only when it is a shared parameter's value; else round it.");
            }
        }

        // ------------------------------------------------------------------------------------------------ the part
        static string ErrorName(int code)
        {
            string n = null; try { n = Enum.GetName(typeof(SolidWorks.Interop.swconst.swFeatureError_e), code); } catch { }
            return n == null ? "error " + code : n.Replace("swFeatureError", "");
        }

        // Rebuild errors (ERROR) and warnings (NOTE) as SOLIDWORKS lists them in What's Wrong.
        static void Rebuild(IModelDoc2 doc, HealthReport r, HashSet<string> r3)
        {
            try
            {
                object feats, codes, warns;
                if (doc.Extension.GetWhatsWrongCount() <= 0 || !doc.Extension.GetWhatsWrong(out feats, out codes, out warns)) return;
                object[] fa = feats as object[]; int[] ca = codes as int[]; bool[] wa = warns as bool[];
                for (int i = 0; fa != null && i < fa.Length; i++)
                {
                    IFeature f = fa[i] as IFeature; string name = f != null ? f.Name : "?"; bool warn = wa != null && i < wa.Length && wa[i];
                    string code = ca != null && i < ca.Length ? ErrorName(ca[i]) : "?";
                    // What's Wrong can give the generic Unknown after a later call (t14, 2026-12-11: the edit's own read said
                    // CutNotIntersectModel, health right after said Unknown); the feature's own code is the specific one.
                    if (f != null && (code == "Unknown" || code == "?")) { try { bool w2; int own = f.GetErrorCode2(out w2); if (own != 0) { string n2 = ErrorName(own); if (n2 != "Unknown") code = n2; } } catch { } }
                    RuleFinding same = r.Findings.FirstOrDefault(x => x.Rule == "R3" && string.Equals(x.Feature, name, StringComparison.OrdinalIgnoreCase));
                    if (same != null && r3.Contains(name)) { same.Text = same.Text.TrimEnd('.') + "; its rebuild " + (warn ? "warning" : "error") + ": " + code + "."; continue; }
                    string subj = "feature '" + name + "'";
                    if (warn) Add(r, "NOTE", "rebuild", subj, name, "has a rebuild warning: " + code + ".", "read the warning on the feature (sw_inspect features shows it) and change what it points at.");
                    else Add(r, "ERROR", "rebuild", subj, name, "has a rebuild error: " + code + ".",
                        "find what changed under it (sw_inspect features depends: true): usually a parameter out of range (set it back with sw_parameters) or a face, edge or sketch it used that an edit removed.");
                }
            }
            catch { }
        }

        static string StripComment(string rhs)
        {
            bool q = false;
            for (int i = 0; i < rhs.Length; i++) { if (rhs[i] == '"') q = !q; else if (rhs[i] == '\'' && !q) return rhs.Substring(0, i).Trim(); }
            return rhs.Trim();
        }
        static bool Exists(IModelDoc2 doc, string dim) { try { return doc.Parameter(dim) != null; } catch { return false; } }
        // A dimension an equation names is gone when SOLIDWORKS cannot find it and its feature is not merely suppressed (a suppressed
        // feature's dimension may not be found by name, and its equation is fine).
        static bool Gone(IModelDoc2 doc, string dim, HashSet<string> suppressed)
        {
            if (Exists(doc, dim)) return false;
            int at = dim.IndexOf('@'); string owner = at > 0 ? dim.Substring(at + 1) : null;
            if (owner != null) { int at2 = owner.IndexOf('@'); if (at2 > 0) owner = owner.Substring(0, at2); }
            return owner == null || !suppressed.Contains(owner);
        }

        // Equations that name a dimension or variable that no longer exists (ERROR). IEquationMgr.Disabled is not read: it returns true
        // for every equation but the first on a part whose equations all drive it, and set_Disabled deletes the equation (PROBES P47).
        static void EquationChecks(IModelDoc2 doc, HealthReport r, HashSet<string> suppressed)
        {
            IEquationMgr em = null; try { em = doc.GetEquationMgr() as IEquationMgr; } catch { }
            if (em == null) return;
            int n = 0; try { n = em.GetCount(); } catch { }
            r.Equations = n;
            List<string> text = new List<string>(), lhs = new List<string>(), rhs = new List<string>();
            HashSet<string> globals = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < n; i++)
            {
                string q = null, l = null, rh = null; try { q = em.get_Equation(i); } catch { }
                if (q != null) Par.SplitEquation(q, out l, out rh);
                text.Add(q ?? "?"); lhs.Add(l); rhs.Add(rh == null ? null : StripComment(rh));
                bool g = false; try { g = em.get_GlobalVariable(i); } catch { }
                if (g && l != null) globals.Add(l);
            }
            for (int i = 0; i < n; i++)
            {
                List<string> missing = new List<string>();
                if (lhs[i] != null && lhs[i].IndexOf('@') > 0 && Gone(doc, lhs[i], suppressed)) missing.Add(lhs[i]);
                // A feature-state equation ("Slots" = IIF("slot_n" < 2, "suppressed", "unsuppressed"), Ft.SuppressWhen): its left side is a
                // feature, and "suppressed" / "unsuppressed" are SOLIDWORKS' state words, not names (T3 2026-12-12).
                bool state = lhs[i] != null && lhs[i].IndexOf('@') < 0 && !globals.Contains(lhs[i]);
                if (state && Sk.Feature(doc, lhs[i]) == null) missing.Add(lhs[i]);
                if (rhs[i] != null)
                    foreach (Match m in Regex.Matches(rhs[i], "\"([^\"]+)\""))
                    {
                        string nm = m.Groups[1].Value; if (nm.StartsWith("SW-", StringComparison.OrdinalIgnoreCase)) continue; // file properties (SW-Mass@part)
                        if (state && (string.Equals(nm, "suppressed", StringComparison.OrdinalIgnoreCase) || string.Equals(nm, "unsuppressed", StringComparison.OrdinalIgnoreCase))) continue;
                        if (nm.IndexOf('@') > 0 ? Gone(doc, nm, suppressed) : !globals.Contains(nm)) missing.Add(nm);
                    }
                if (missing.Count > 0)
                    Add(r, "ERROR", "equations", "part", null, "equation " + (i + 1) + " (" + text[i] + ") names " + string.Join(", ", missing.Distinct().ToArray()) + ", which no longer exist" + (missing.Count == 1 ? "s" : "") + ".",
                        "delete that equation (sw_parameters unbind with the dimension, or in an sw_exec script IEquationMgr.Delete), then rebuild; an edit that deletes a feature must first remove the equations that name it.");
            }
        }

        // Body count, configurations and reference bodies.
        static void PartChecks(IModelDoc2 doc, HealthReport r)
        {
            try
            {
                IPartDoc p = (IPartDoc)doc;
                object[] vis = p.GetBodies2(0, true) as object[], all = p.GetBodies2(0, false) as object[], sheets = p.GetBodies2(1, false) as object[];
                int nv = vis == null ? 0 : vis.Length, na = all == null ? 0 : all.Length, ns = sheets == null ? 0 : sheets.Length;
                r.SolidBodies = nv;
                if (nv != 1)
                {
                    List<string> names = new List<string>(); if (vis != null) foreach (object o in vis) { try { names.Add("'" + ((IBody2)o).Name + "'"); } catch { } }
                    Add(r, "INFO", "bodies", "part", null, (nv == 0 ? "has no visible solid body" : "has " + nv + " visible solid bodies (" + string.Join(", ", names.Take(8).ToArray()) + ")") + (na > nv ? " and " + (na - nv) + " hidden" : "") + ".", null);
                }
                if (ns > 0) Add(r, "INFO", "bodies", "part", null, "has " + ns + " surface " + (ns == 1 ? "body" : "bodies") + ".", null);
            }
            catch { }
            try
            {
                string[] cn = doc.GetConfigurationNames() as string[];
                if (cn != null && cn.Length > 1) Add(r, "INFO", "configurations", "part", null, "has " + cn.Length + " configurations (" + string.Join(", ", cn.Take(8).ToArray()) + "); this check read the active one" + (r.Config != "" ? ", '" + r.Config + "'" : "") + ".", null);
            }
            catch { }
            foreach (string n in PropNames(doc))
                if (n.StartsWith("swmcp_ref:", StringComparison.OrdinalIgnoreCase))
                    Add(r, "INFO", "R25", "reference body '" + n.Substring(10) + "'", n.Substring(10), "is a reference body (" + (Prop(doc, n) ?? "recorded") + "): left out of volume, box, exports and expectations.", null);
            r.Checked.Add("equations: " + r.Equations + "; configurations: " + Math.Max(1, ConfigCount(doc)) + "; visible solid bodies: " + r.SolidBodies);
        }
        static int ConfigCount(IModelDoc2 doc) { try { string[] cn = doc.GetConfigurationNames() as string[]; return cn == null ? 0 : cn.Length; } catch { return 0; } }
    }
}
