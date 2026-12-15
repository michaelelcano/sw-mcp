// sw_parameters (docs/DESIGN.md B5; share, link, refresh and unlink: the equation file shared between parts, X5), the follow-a-link
// branch of sw_set_dimensions (B6) and the parameters section of sw_inspect (D3).
// The work is done by the modeling library's Par and ParRead (lib/Par.cs), run here out of process with the library's context set to
// this server's application and document: equation-table calls only, no selection and no sketch, so out of process is safe.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using SolidWorks.Interop.sldworks;

namespace SwMcp
{
    public static partial class Tools
    {
        // Runs library code against doc; Ctx.Print output goes to o.
        static T WithLib<T>(IModelDoc2 doc, StringBuilder o, Func<T> f)
        {
            SwLib.Ctx.Init(Sw.App, doc, o);
            try { return f(); } finally { SwLib.Ctx.Reset(); }
        }

        static List<string> ParameterLines(IModelDoc2 doc) { return WithLib(doc, new StringBuilder(), delegate { return SwLib.ParRead.Text(); }); }

        static ToolResult Parameters(Dictionary<string, object> a)
        {
            IModelDoc2 doc = Sw.RequireDoc();
            if (doc.GetType() == 3) return ToolResult.Error("The active document is a drawing; parameters belong to parts and assemblies. Activate the part with sw_session.");
            string action = A.S(a, "action", "list").Trim().ToLowerInvariant();
            if (action == "list") return new ToolResult().Text(string.Join("\n", ParameterLines(doc).ToArray()));
            string[] acts = { "set", "add", "rename", "delete", "bind", "unbind", "share", "link", "refresh", "unlink" };
            if (Array.IndexOf(acts, action) < 0) return ToolResult.Error("action must be one of list, set, add, rename, delete, bind, unbind, share, link, refresh, unlink.");
            string refuse = Session.UserFileRefusal(doc, a, "sw_parameters"); if (refuse != null) return ToolResult.Error(refuse);
            string name = A.S(a, "name", "").Trim().Trim('"'), dim = A.S(a, "dimension", "").Trim().Trim('"');
            // share / link: the equation file shared between parts (lib/ParShare.cs) and the parameters in it (none named: all)
            string path = A.S(a, "path", "").Trim(); string[] names = A.L(a, "names").ToArray();
            object vo; a.TryGetValue("value", out vo);

            // K3: set with a name that is no parameter but a dimension's own name (angle, for angle@End chamfer) or a full dimension name
            // sets that dimension as sw_set_dimensions does; a parameter wins over dimensions of the same name, and the answer says so.
            string k3 = null;
            if (action == "set" && name != "")
            {
                SwLib.ParInfo p0 = WithLib(doc, new StringBuilder(), delegate { return SwLib.ParRead.Get(name); });
                if (p0 == null && name.IndexOf('@') > 0)
                    return DimensionByParameters(a, name, vo, "'" + name + "' is a dimension's full name, not a parameter; sw_set_dimensions did the rest:");
                List<string> same = DimsNamed(doc, name);
                if (p0 == null && same.Count > 1) return ToolResult.Error("There is no parameter '" + name + "', and " + AmbiguousName(name, same));
                if (p0 == null && same.Count == 1)
                    return DimensionByParameters(a, same[0], vo, "No parameter is named '" + name + "'; it is the dimension " + same[0] + " (the only one with that name), and sw_set_dimensions did the rest:");
                if (p0 != null && same.Count > 0) k3 = "'" + name + "' is a parameter, which wins over the dimension" + (same.Count > 1 ? "s" : "") + " of the same name (" + string.Join(", ", same.ToArray()) + "): the parameter is set.";
            }

            Snap before = Measure.Take(doc); List<string> eqBefore = Measure.Equations(doc);
            // RestoreEquations puts the equation texts back but not the link to an equation file (share, link, unlink): kept here
            bool linkWas; string fileWas; LinkState(doc, out linkWas, out fileWas);
            // K1: a checkpoint first (checkpoint false skips it); K2: the D5a snapshot the light result compares with.
            SwLib.TrackSnap deepBefore = Light.Before(doc);
            CheckpointTaken cp = Session.AutoCheckpoint(doc, a, "sw_parameters", "before sw_parameters " + action + (name != "" ? " " + name : dim != "" ? " " + dim : "") + (vo != null && (action == "set" || action == "add") ? " = " + Convert.ToString(vo, CultureInfo.InvariantCulture) : ""), false, false, before, deepBefore);
            if (cp != null && cp.Refusal != null) return ToolResult.Error(cp.Refusal);
            // The rebuild-error dialog stays shut while this call rebuilds (P38); the user's setting is put back in finally.
            int quiet = Light.ErrorsOff(Sw.App); bool ok; Snap after;
            StringBuilder o = new StringBuilder(); string done;
            try
            {
                try
                {
                    done = WithLib(doc, o, delegate
                    {
                        switch (action)
                        {
                            case "set":
                            {
                                SwLib.ParInfo p = Need(name); string rhs = ValueRhs(vo, p.Kind, "set");
                                string old = p.Line(); SwLib.Par.Expr(p.Name, rhs);
                                return "Set " + p.Name + ": was " + old;
                            }
                            case "add":
                            {
                                if (name == "") SwLib.Ctx.Fail("name is required");
                                if (SwLib.ParRead.Get(name) != null) SwLib.Ctx.Fail("parameter " + name + " already exists: change it with action set");
                                string kind = A.S(a, "kind", "length").Trim().ToLowerInvariant();
                                if (kind != "length" && kind != "angle" && kind != "count" && kind != "number") SwLib.Ctx.Fail("kind must be length, angle, count or number");
                                SwLib.Par.Expr(name, ValueRhs(vo, kind, "add"), A.S(a, "note", null));
                                return "Added " + name;
                            }
                            case "rename":
                            {
                                Need(name); string nn = A.S(a, "new_name", "").Trim(); if (nn == "") SwLib.Ctx.Fail("new_name is required");
                                SwLib.Par.Rename(name, nn); name = nn; return null;
                            }
                            case "delete": Need(name); SwLib.Par.Delete(name); name = ""; return null;
                            case "bind":
                            {
                                if (dim == "") SwLib.Ctx.Fail("dimension is required (a full name such as depth@Base, from sw_inspect dimensions)");
                                string expr = vo != null ? Convert.ToString(vo, CultureInfo.InvariantCulture) : name;
                                if (string.IsNullOrEmpty(expr)) SwLib.Ctx.Fail("name (a parameter) or value (an expression) is required");
                                SwLib.Par.Bind(dim, expr, A.B(a, "replace", false));
                                return "Bound " + dim + " = " + SwLib.Par.Rhs(expr) + " (nothing moved: the expression equals the dimension)";
                            }
                            case "share":
                            case "link":
                            {
                                if (path == "") SwLib.Ctx.Fail("path is required: the full path of the equation file (.txt) in the project folder");
                                if (action == "share")
                                {
                                    List<string> made = new List<string>(); string why = ShareFileRefusal(path, made); if (why != null) SwLib.Ctx.Fail(why);
                                    SwLib.Par.ShareChecked(path, names);   // checked above with the work folder and share root, which a script's Par.Share cannot see
                                    try { string full = Path.GetFullPath(path.Trim()); if (!Session.InWorkDir(full)) Session.Created.Add(full); } catch { }
                                    if (made.Count > 0) SwLib.Ctx.Print(Session.FoldersMadeText(made).Trim());
                                }
                                else if (A.B(a, "take_over", false)) SwLib.Par.LinkTakeOver(path, names);
                                else SwLib.Par.Link(path, names);
                                return null;
                            }
                            case "refresh": SwLib.Par.Refresh(); return null;
                            case "unlink": SwLib.Par.Unlink(); return null;
                            default:
                            {
                                if (dim == "") SwLib.Ctx.Fail("dimension is required");
                                if (!SwLib.Par.Unbind(dim)) SwLib.Ctx.Fail(dim + " is not linked to anything");
                                return "Unbound " + dim + ": it keeps its value and is an ordinary driving dimension again";
                            }
                        }
                    });
                }
                catch (Exception e)
                {
                    if (!(e is SwLib.__ScriptFail)) throw;
                    string lb = LinkBack(doc, linkWas, fileWas);
                    string back = RestoreEquations(doc, eqBefore); if (lb != null) back = back == null ? lb : back + " " + lb;
                    Session.DropCheckpoint(cp);
                    return ToolResult.Error(e.Message + ". Nothing was changed." + (back != null ? " " + back : "") + (o.Length > 0 ? "\n" + o : ""));
                }

                ok = doc.EditRebuild3(); after = Measure.Take(doc);
                List<string> newProblems = new List<string>(); HashSet<string> bp = new HashSet<string>(before.Problems);
                foreach (string p in after.Problems) if (!bp.Contains(p) && p.StartsWith("ERROR")) newProblems.Add(p);
                if (newProblems.Count > 0 && A.B(a, "revert_on_error", true))
                {
                    string lb = LinkBack(doc, linkWas, fileWas);
                    string back = RestoreEquations(doc, eqBefore); if (lb != null) back = back == null ? lb : back + " " + lb;
                    doc.EditRebuild3(); Snap b2 = Measure.Take(doc);
                    // Put back as it was: the checkpoint holds nothing new and goes; otherwise it stays as the way back.
                    bool clean = b2.Problems.Count == before.Problems.Count && Math.Abs(b2.Volume - before.Volume) <= Measure.Floor(before.Volume);
                    if (clean) Session.DropCheckpoint(cp);
                    return ToolResult.Error("REVERTED. The change made the rebuild fail: " + string.Join("; ", newProblems.ToArray()) + "\n" + (done ?? o.ToString().Trim()) + "\n" + (back ?? "") +
                        " After putting the equations back: " + (b2.Problems.Count == 0 ? "no rebuild problems" : string.Join("; ", b2.Problems.ToArray())) + ", volume " + Measure.N(b2.Volume) + " mm3 (was " + Measure.N(before.Volume) + ")." +
                        (!clean && cp != null ? "\n" + cp.Line : ""));
                }
            }
            finally { Light.ErrorsBack(Sw.App, quiet); }
            StringBuilder r = new StringBuilder();
            if (k3 != null) r.Append(k3 + "\n");
            if (done != null) r.Append(done + "\n");
            if (o.Length > 0) r.Append(o.ToString().TrimEnd() + "\n");
            if (name != "")
            {
                SwLib.ParInfo now = WithLib(doc, new StringBuilder(), delegate { return SwLib.ParRead.Get(name); });
                if (now != null) r.Append("Now: " + now.Line() + "\n");
            }
            ToolResult res = new ToolResult().Text(r + Light.RebuildNote(ok, before, after) + Light.Result(doc, before, after, deepBefore, null, cp));
            Light.Picture(res, doc, a); // D5b's snapshot is written after the job (Changes.Around: sw_parameters is a tracked call)
            return res;
        }

        // K3: sw_parameters set on a dimension: sw_set_dimensions does the work (checkpoint, link refusal, revert, light result, image),
        // and note says how the name was read.
        static ToolResult DimensionByParameters(Dictionary<string, object> a, string full, object vo, string note)
        {
            if (vo == null) return ToolResult.Error("value is required for set. Nothing was changed.");
            Dictionary<string, object> values = new Dictionary<string, object>(); values[full] = vo;
            Dictionary<string, object> b = new Dictionary<string, object>(); b["values"] = values;
            foreach (string k in new string[] { "revert_on_error", "user_file_ok", "follow_link", "checkpoint", "render" }) { object x; if (a.TryGetValue(k, out x)) b[k] = x; }
            ToolResult r = SetDimensions(b);
            Dictionary<string, object> first = r.Content.Count > 0 ? r.Content[0] as Dictionary<string, object> : null;
            if (first != null && (first["type"] as string) == "text") first["text"] = note + "\n" + first["text"];
            else r.Content.Insert(0, new ToolResult().Text(note).Content[0]);
            return r;
        }

        // Whether the document's equations are linked to an equation file, and which (IEquationMgr.LinkToFile, FilePath).
        static void LinkState(IModelDoc2 doc, out bool linked, out string file)
        {
            linked = false; file = null;
            try { IEquationMgr em = doc.GetEquationMgr() as IEquationMgr; if (em != null) { linked = em.LinkToFile; file = em.FilePath; } } catch { }
        }

        // Where sw_parameters share may write the equation file (review 2026-12-12): in the work folder, or in a folder below the
        // engineering share's root (never the root itself; with no share configured, Z14, only the work folder); an existing file there
        // only when this server wrote it or it is in the work folder. Missing project folders are made the way deliver makes them, and
        // listed in made. null: allowed.
        static string ShareFileRefusal(string path, List<string> made)
        {
            string p; try { p = Path.GetFullPath(path.Trim()); } catch { return null; }   // Par.Share names a path it cannot use
            if (!p.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) return null;
            bool work = Session.InWorkDir(p); string rel = HostConfig.ShareRelative(p);
            if (!work && (rel == null || rel.IndexOf('\\') < 0))
                return HostConfig.HasShare ? "the equation file goes in a project folder on the engineering share (" + HostConfig.ShareRoot + "<folder>\\<project>.equations.txt) or in the work folder " + Session.WorkDir + ", not " + p
                    : "the equation file goes in the work folder " + Session.WorkDir + ", not " + p + "; " + HostConfig.NoShareRefusal("a file anywhere else");
            if (File.Exists(p) && !work && !Session.Created.Contains(p))
                return p + " exists and was not written by this server; sw_parameters share replaces only equation files it wrote. Give a new file name";
            List<string> missing = new List<string>(); string err = Session.MissingFolders(Path.GetDirectoryName(p), true, missing);
            if (err != null) return err;
            Session.MakeFolders(missing, made);
            return null;
        }

        // Puts the link to an equation file back as it was before the call; null when nothing differed, else what was done.
        static string LinkBack(IModelDoc2 doc, bool linked, string file)
        {
            bool now; string f; LinkState(doc, out now, out f);
            if (now == linked && (!linked || string.Equals(f ?? "", file ?? "", StringComparison.OrdinalIgnoreCase))) return null;
            try
            {
                IEquationMgr em = doc.GetEquationMgr() as IEquationMgr; if (em == null) return null;
                if (!linked) em.LinkToFile = false; else { em.FilePath = file ?? ""; em.LinkToFile = true; }
                LinkState(doc, out now, out f);
                bool same = now == linked && (!linked || string.Equals(f ?? "", file ?? "", StringComparison.OrdinalIgnoreCase));
                return same ? "The link to the equation file was put back as it was (" + (linked ? file : "not linked") + ")." :
                    "The link to the equation file could NOT be put back as it was (" + (linked ? file : "not linked") + "): check it in the Equations dialog.";
            }
            catch (Exception e) { return "The link to the equation file could NOT be put back (" + e.Message + "): check it in the Equations dialog."; }
        }

        static SwLib.ParInfo Need(string name)
        {
            if (name == "") SwLib.Ctx.Fail("name is required");
            SwLib.ParInfo p = SwLib.ParRead.Get(name);
            if (p == null) SwLib.Ctx.Fail("there is no parameter '" + name + "' (list them with sw_parameters action list; add one with action add)");
            return p;
        }

        // A number becomes the value text of the parameter's kind ("120mm", "30deg", "3"); a string is an expression used as written.
        static string ValueRhs(object v, string kind, string action)
        {
            if (v == null) SwLib.Ctx.Fail("value is required for " + action);
            if (v is string)
            {
                string s = ((string)v).Trim(); double d;
                if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return s;
                v = d;
            }
            double x = Convert.ToDouble(v, CultureInfo.InvariantCulture);
            if (kind == "count" && (x < 1 || Math.Abs(x - Math.Round(x)) > 1e-9)) SwLib.Ctx.Fail("a count must be a whole number of at least 1, not " + SwLib.Ctx.N(x));
            return SwLib.Par.ValueText(x, kind == "number" && Math.Abs(x - Math.Round(x)) < 1e-12 ? "count" : kind);
        }

        // sw_set_dimensions on a dimension linked by an equation (B6). Returns null when the dimension is not linked; else the refusal, or,
        // with follow_link and a plain "<dimension>" = "<variable>" link, the variable's name in follow.
        static string LinkedRefusal(IModelDoc2 doc, string dimName, bool followLink, out string follow)
        {
            follow = null; IEquationMgr em = doc.GetEquationMgr() as IEquationMgr; if (em == null) return null;
            int n = em.GetCount();
            for (int i = 0; i < n; i++)
            {
                string l, r; if (!SwLib.Par.SplitEquation(em.get_Equation(i), out l, out r) || !string.Equals(l, dimName, StringComparison.OrdinalIgnoreCase)) continue;
                string bare = r; int c = bare.IndexOf('\''); if (c >= 0) bare = bare.Substring(0, c); bare = bare.Trim();
                Match m = Regex.Match(bare, "^\"([^\"]+)\"$");
                bool plainVar = false;
                if (m.Success) for (int j = 0; j < n; j++) { string lj, rj; if (em.get_GlobalVariable(j) && SwLib.Par.SplitEquation(em.get_Equation(j), out lj, out rj) && string.Equals(lj, m.Groups[1].Value, StringComparison.OrdinalIgnoreCase)) { plainVar = true; break; } }
                if (plainVar && followLink) { follow = m.Groups[1].Value; return null; }
                if (plainVar)
                    return "REFUSED: " + dimName + " is driven by parameter \"" + m.Groups[1].Value + "\" (" + em.get_Equation(i).Trim() + "). Setting the dimension would be undone by the equation at the next rebuild. " +
                        "Change it with sw_parameters action set name " + m.Groups[1].Value + ", or pass follow_link true to set " + m.Groups[1].Value + " (everything else it drives follows). Nothing was changed.";
                return "REFUSED: " + dimName + " is driven by the equation " + em.get_Equation(i).Trim() + ". Change the parameters it uses with sw_parameters set" +
                    (followLink ? " (follow_link follows only a plain link to one parameter)" : "") + ", or unbind it with sw_parameters action unbind. Nothing was changed.";
            }
            return null;
        }

        // The equation text that sets global variable name to rhs, keeping the old text's comment, and its unit when rhs is a bare number.
        static string GlobalText(string oldEquation, string name, string rhs)
        {
            string l, r; string unit = "", comment = "";
            if (SwLib.Par.SplitEquation(oldEquation, out l, out r))
            {
                int c = r.IndexOf('\''); if (c >= 0) { comment = " " + r.Substring(c).Trim(); r = r.Substring(0, c); }
                Match um = Regex.Match(r.Trim(), @"^-?[0-9.]+(?:e-?[0-9]+)?\s*(mm|deg)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (um.Success) unit = um.Groups[1].Value;
            }
            string t = (rhs ?? "").Trim(); double d;
            if (unit != "" && double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) t = t + unit;
            if (t.IndexOf('\'') >= 0) comment = "";
            return "\"" + name + "\" = " + t + comment;
        }
    }
}
