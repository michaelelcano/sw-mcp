// Parameters (docs/DESIGN.md B1, B3): SOLIDWORKS global variables, written through IEquationMgr.Add2 (Add3 returns -1 inside
// SOLIDWORKS 2027 SP0, docs/PROBES.md P8). Lengths carry "mm", angles "deg", counts are bare; a trailing 'comment is kept.
// Dimensions are linked with equations "<dimension>" = <expression>. Binding never moves geometry: the expression is evaluated first
// and must equal the dimension's value, up to rounding (Sk.LengthTol, Sk.AngleTol). Sharing between parts: lib/ParShare.cs. C# 5.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    public static partial class Par
    {
        static readonly Regex NameRx = new Regex(@"^[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant);
        static readonly HashSet<string> Reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "sin", "cos", "tan", "sec", "cosec", "cotan", "arcsin", "arccos", "atn", "arcsec", "arccosec", "arccotan", "abs", "exp", "log", "sqr",
            "int", "sgn", "pi", "iif", "if", "max", "min", "mod", "round", "sum", "and", "or", "not", "true", "false" };

        static IEquationMgr EM()
        {
            IEquationMgr em = Ctx.Model().GetEquationMgr() as IEquationMgr; if (em == null) Ctx.Fail("this document has no equation manager");
            return em;
        }

        // Where the comment of an equation's right side starts (its apostrophe), -1 when it has none. An apostrophe inside a quoted
        // name ("o'ring_d") is part of the name, not a comment.
        internal static int CommentAt(string rhs)
        {
            if (rhs == null) return -1; bool q = false;
            for (int i = 0; i < rhs.Length; i++) { if (rhs[i] == '"') q = !q; else if (rhs[i] == '\'' && !q) return i; }
            return -1;
        }

        // "\"plate_w\" = 120mm 'width" -> lhs plate_w, rhs 120mm 'width. False when the text is not "<quoted name> = ...".
        public static bool SplitEquation(string eq, out string lhs, out string rhs)
        {
            lhs = rhs = null; if (eq == null) return false;
            string t = eq.Trim(); if (!t.StartsWith("\"", StringComparison.Ordinal)) return false;
            int q = t.IndexOf('"', 1); if (q < 0) return false;
            int e = t.IndexOf('=', q + 1); if (e < 0 || t.Substring(q + 1, e - q - 1).Trim() != "") return false;
            lhs = t.Substring(1, q - 1); rhs = t.Substring(e + 1).Trim(); return true;
        }

        // Index of the equation whose left side is "name" (a global variable or a dimension), -1 if none. Case does not matter.
        public static int Find(string name)
        {
            IEquationMgr em = EM(); int n = em.GetCount();
            for (int i = 0; i < n; i++) { string l, r; if (SplitEquation(em.get_Equation(i), out l, out r) && string.Equals(l, name, StringComparison.OrdinalIgnoreCase)) return i; }
            return -1;
        }

        static void CheckName(string name)
        {
            if (name == null || !NameRx.IsMatch(name)) Ctx.Fail("parameter name '" + name + "' is not allowed: use lower case letters, digits and _, starting with a letter (plate_w, hole_d)");
            if (Reserved.Contains(name)) Ctx.Fail("parameter name '" + name + "' is a SOLIDWORKS equation function or keyword");
        }

        static string Num(double v) { return v.ToString("R", CultureInfo.InvariantCulture); }

        // Writes "name" = <value text>, keeping an existing comment; adds the variable when it does not exist.
        static int Write(string name, string value, string note)
        {
            Ctx.WriteModel("Par.Set"); CheckName(name);
            // A variable that comes from a linked equation file does not take a change made in the part (PROBES P75b): say so
            string from = FromLinkedFile(name);
            if (from != null) Ctx.Fail("'" + name + "' comes from the linked equation file " + from + ", and a change made in this part does not take (PROBES P75b): " +
                "change it in the part that owns the file and Par.Share it again, then Par.Refresh() here; or Par.Unlink() to make it this part's own");
            IEquationMgr em = EM(); int i = Find(name);
            string comment = null;
            if (note != null) comment = note.Replace("'", " ").Trim();
            else if (i >= 0) { string l, r; SplitEquation(em.get_Equation(i), out l, out r); int c = CommentAt(r); if (c >= 0) comment = r.Substring(c + 1).Trim(); }
            string text = "\"" + name + "\" = " + value + (string.IsNullOrEmpty(comment) ? "" : " '" + comment);
            if (i >= 0)
            {
                if (em.get_GlobalVariable(i) == false) Ctx.Fail("'" + name + "' is not a global variable");
                string old = em.get_Equation(i); em.set_Equation(i, text);
                if (em.get_Equation(i) != text && em.Status < 0) { em.set_Equation(i, old); Ctx.Fail("SOLIDWORKS refused " + text); }
                em.EvaluateAll(); return i;
            }
            // Added without a solve (PROBES P96): SOLIDWORKS evaluates the new variable at once (get_Value reads it) and refuses a bad name
            // or bad syntax the same way; a solve is a rebuild of the whole part (1.8 s on a 55-feature part) and nothing uses a new
            // variable yet. The next rebuild (every feature, and the one sw_exec runs at the end) solves it.
            int k = em.Add2(-1, text, false);
            if (k < 0) Ctx.Fail("SOLIDWORKS refused the global variable " + text + " (IEquationMgr.Add2 returned " + k + "; an expression may name something that does not exist)");
            return k;
        }

        // The value text Set, SetAngle and SetCount write for a number of that kind ("120mm", "30deg", "3").
        public static string ValueText(double v, string kind)
        {
            if (kind == "angle") return Num(v) + "deg";
            if (kind == "count" || kind == "number") return kind == "count" ? Math.Round(v).ToString(CultureInfo.InvariantCulture) : Num(v);
            return Num(v) + "mm";
        }

        public static void Set(string name, double mm, string note = null) { Write(name, Num(mm) + "mm", note); }
        public static void SetAngle(string name, double degrees, string note = null) { Write(name, Num(degrees) + "deg", note); }
        public static void SetCount(string name, int n, string note = null) { Write(name, n.ToString(CultureInfo.InvariantCulture), note); }
        // An expression of other parameters, for example Par.Expr("hole_x", "\"plate_w\" / 2 - 10").
        public static void Expr(string name, string expression, string note = null) { Write(name, expression, note); }

        // Global variables of one kind and their values in document units (the library's own __ temporaries left out). kind 0: lengths
        // (a value in mm, or an expression of other variables), 1: angles (deg), 2: counts and other bare numbers.
        public static Dictionary<string, double> Globals(int kind = 0)
        {
            Dictionary<string, double> r = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (ParInfo p in ParRead.List()) if ((p.Kind == "length" ? 0 : p.Kind == "angle" ? 1 : 2) == kind) r[p.Name] = p.Value;
            return r;
        }

        // The value in document units (mm for lengths, degrees for angles, a plain number for counts).
        public static double Get(string name)
        {
            int i = Find(name); if (i < 0) Ctx.Fail("there is no parameter '" + name + "'");
            return EM().get_Value(i);
        }

        // Evaluates an expression without keeping anything: a temporary global variable "__eval", read and deleted.
        public static double Eval(string expression)
        {
            IEquationMgr em = EM();
            for (int j = em.GetCount() - 1; j >= 0; j--) { string l, r; if (SplitEquation(em.get_Equation(j), out l, out r) && l == "__eval") em.Delete(j); }
            int i = em.Add2(-1, "\"__eval\" = " + expression, false);   // no solve: the value is there at once (PROBES P96)
            if (i < 0) Ctx.Fail("SOLIDWORKS could not evaluate " + expression + " (it may name a parameter or dimension that does not exist)");
            double v = em.get_Value(i); em.Delete(i); return v;
        }

        // A bare parameter name is quoted; anything else is used as written.
        public static string Rhs(string expression)
        {
            string e = (expression ?? "").Trim();
            if (Regex.IsMatch(e, @"^[A-Za-z_][A-Za-z0-9_]*$") && Find(e) >= 0) return "\"" + e + "\"";
            return e;
        }

        // Links a dimension ("width@Base profile") to an expression. The dimension must be driving and not yet linked (replace: true
        // replaces an existing link), and the expression must already equal the dimension's value, so nothing moves (a difference within
        // Sk.LengthTol / Sk.AngleTol is rounding in the drawn size, said in a line; the link then sets the exact value).
        public static void Bind(string dimension, string expression, bool replace = false)
        {
            IModelDoc2 doc = Ctx.WriteModel("Par.Bind"); IEquationMgr em = EM();
            IDimension d = doc.Parameter(dimension) as IDimension; if (d == null) Ctx.Fail("there is no dimension " + dimension);
            string rhs = Rhs(expression);
            int existing = Find(dimension);
            if (existing >= 0 && !replace) Ctx.Fail(dimension + " is already linked: " + em.get_Equation(existing) + " (pass replace: true to change it)");
            if (existing < 0)
            {
                // A linked dimension also reads DrivenState 1 (PROBES P8), and one just unbound can go on reading 1 until a rebuild: read it
                // again after one before calling it a reference dimension.
                bool reference = false; try { reference = d.IsReference(); } catch { }
                int drv = 0; try { drv = d.DrivenState; } catch { }
                if (!reference && drv == 1) { doc.EditRebuild3(); try { drv = d.DrivenState; } catch { } }
                if (reference || drv == 1) Ctx.Fail(dimension + " is a reference (driven) dimension: it reports a size and holds nothing, so a parameter cannot drive it. Bind the driving dimension that sets this size instead");
            }
            double want = Eval(rhs);
            double have = ((double[])d.GetSystemValue3(1, null))[0];
            int type = 0; try { type = d.GetType(); } catch { } // swDimensionParamType_e: 0 linear, 1 angular, 2 integer (a pattern count)
            bool angle = type == 1;
            have = type == 2 ? have : angle ? have * 180.0 / Math.PI : have * 1000.0;
            // A difference within Sk.LengthTol / AngleTol is rounding in the drawn size (R23: 3 decimals in mm, 2 in degrees): the link
            // takes the exact value at the next rebuild. A count must match exactly.
            double tol = type == 2 ? 1e-9 : Sk.Tol(angle), gap = Math.Abs(want - have);
            string unit = type == 2 ? "" : angle ? " deg" : " mm";
            if (gap > tol) Ctx.Fail("binding " + dimension + " to " + rhs + " would move geometry: the expression is " + Ctx.NApart(want, have) + ", the dimension is " + Ctx.NApart(have, want) + unit +
                (type == 2 ? "" : " (" + Ctx.N(gap, 8) + unit + " apart; up to " + Ctx.N(tol, 6) + unit + " counts as rounding, Sk." + (angle ? "AngleTol" : "LengthTol") + ")"));
            if (gap > 1e-6) Ctx.Print("Bind " + dimension + ": the dimension is " + Ctx.NApart(have, want) + unit + " and " + rhs + " is " + Ctx.NApart(want, have) + unit + "; the difference is rounding, and the link sets the exact value.");
            string text = "\"" + dimension + "\" = " + rhs;
            if (existing >= 0) { em.set_Equation(existing, text); em.EvaluateAll(); return; }
            // No solve (PROBES P96): the link holds the value the dimension already has (checked above), so it moves nothing; solving here
            // rebuilt the whole part twice per link (Eval and Add2), 4 to 7 s each on a 55-feature part. The next rebuild applies it.
            int k = em.Add2(-1, text, false);
            if (k < 0) Ctx.Fail("SOLIDWORKS refused the link " + text + " (IEquationMgr.Add2 returned " + k + ")");
        }

        // Renames a global variable and every reference to it ("old" in other equations becomes "new"); values do not change.
        public static void Rename(string oldName, string newName)
        {
            Ctx.WriteModel("Par.Rename"); CheckName(newName); IEquationMgr em = EM();
            int i = Find(oldName); if (i < 0) Ctx.Fail("there is no parameter '" + oldName + "'");
            if (em.get_GlobalVariable(i) == false) Ctx.Fail("'" + oldName + "' is not a global variable");
            if (Find(newName) >= 0) Ctx.Fail("a parameter or link named '" + newName + "' already exists");
            int n = em.GetCount(); double[] was = new double[n]; for (int j = 0; j < n; j++) was[j] = em.get_Value(j);
            string l, r; SplitEquation(em.get_Equation(i), out l, out r);
            em.set_Equation(i, "\"" + newName + "\" = " + r);
            Regex rx = new Regex("\"" + Regex.Escape(oldName) + "\"", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            List<string> changed = new List<string>();
            for (int j = 0; j < n; j++)
            {
                if (j == i) continue; string q = em.get_Equation(j), lj, rj;
                if (!SplitEquation(q, out lj, out rj) || !rx.IsMatch(rj)) continue;
                em.set_Equation(j, "\"" + lj + "\" = " + rx.Replace(rj, "\"" + newName + "\"")); changed.Add(lj);
            }
            em.EvaluateAll();
            for (int j = 0; j < n; j++) if (Math.Abs(em.get_Value(j) - was[j]) > 1e-9) Ctx.Fail("renaming " + oldName + " changed the value of " + em.get_Equation(j) + " (" + Ctx.N(was[j]) + " -> " + Ctx.N(em.get_Value(j)) + ")");
            Ctx.Print("Renamed parameter " + oldName + " -> " + newName + (changed.Count > 0 ? "; references updated in " + string.Join(", ", changed.ToArray()) : "; nothing else referred to it") + ".");
        }

        // Deletes a global variable; refused while anything refers to it.
        public static void Delete(string name)
        {
            Ctx.WriteModel("Par.Delete"); IEquationMgr em = EM();
            int i = Find(name); if (i < 0) Ctx.Fail("there is no parameter '" + name + "'");
            if (em.get_GlobalVariable(i) == false) Ctx.Fail("'" + name + "' is not a global variable (to remove a dimension's link use Par.Unbind)");
            Regex rx = new Regex("\"" + Regex.Escape(name) + "\"", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            List<string> users = new List<string>();
            for (int j = 0; j < em.GetCount(); j++) { if (j == i) continue; string l, r; if (SplitEquation(em.get_Equation(j), out l, out r) && rx.IsMatch(r)) users.Add(em.get_Equation(j)); }
            if (users.Count > 0) Ctx.Fail("parameter " + name + " is still used by: " + string.Join("; ", users.ToArray()) + ". Change or unbind those first.");
            string text = em.get_Equation(i); em.Delete(i); em.EvaluateAll();
            Ctx.Print("Deleted parameter " + text + ".");
        }

        public static bool Unbind(string dimension)
        {
            Ctx.WriteModel("Par.Unbind"); int i = Find(dimension); if (i < 0) return false; EM().Delete(i); return true;
        }

        // Deletes every equation that names a dimension of the feature, and its state equation ("Slots" = IIF(...), Ft.SuppressWhen),
        // before the feature is deleted: a deleted feature with a linked dimension disables the whole equation table, PROBES P8.
        // Returns how many were deleted.
        public static int UnbindAll(string featureName)
        {
            Ctx.WriteModel("Par.UnbindAll"); IEquationMgr em = EM(); int n = 0; string tag = "@" + featureName + "\"";
            for (int i = em.GetCount() - 1; i >= 0; i--)
            {
                string q = em.get_Equation(i), l, r; if (q == null) continue;
                bool stateEq = SplitEquation(q, out l, out r) && string.Equals(l, featureName, StringComparison.OrdinalIgnoreCase) && !em.get_GlobalVariable(i);
                if (stateEq || q.IndexOf(tag, StringComparison.OrdinalIgnoreCase) >= 0) { em.Delete(i); n++; }
            }
            return n;
        }
    }

    // One global variable as ParRead.List gives it (docs/DESIGN.md B2).
    public class ParInfo
    {
        public string Name, Expression, Note, Kind;   // Expression: the right side without its comment; Kind: length, angle, count, number
        public double Value;                           // document units: mm, degrees, or the number
        public List<string> Drives = new List<string>();     // dimensions linked to it directly ("depth@Base" = "plate_t")
        public List<string> UsedBy = new List<string>();     // other equations that use it in an expression
        public string Unit { get { return Kind == "length" ? " mm" : Kind == "angle" ? " deg" : ""; } }
        public string Line()
        {
            string v = Ctx.N(Value) + Unit, e = Expression.Trim();
            string head = Name + " = " + (IsPlain() ? v : e + " -> " + v) + " (" + Kind + ")" + (string.IsNullOrEmpty(Note) ? "" : " '" + Note);
            string tail = Drives.Count > 0 ? "; drives " + string.Join(", ", Drives.ToArray()) : "; drives nothing";
            if (UsedBy.Count > 0) tail += "; used in " + string.Join(", ", UsedBy.ToArray());
            return head + tail;
        }
        // A literal value with its unit ("120mm", "30deg", "3"), not an expression.
        public bool IsPlain() { return Regex.IsMatch(Expression.Trim(), @"^-?[0-9.]+(e-?[0-9]+)?\s*(mm|deg)?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase); }
    }

    // Reading parameters (docs/DESIGN.md B2, D3). Also used by sw-mcp.exe itself (sw_inspect parameters, sw_parameters).
    public static class ParRead
    {
        static IEquationMgr EM() { IModelDoc2 d = Ctx.Model(); return d == null ? null : d.GetEquationMgr() as IEquationMgr; }

        // Every global variable in table order, with its kind and the dimensions and equations that use it; the library's own __
        // temporaries left out.
        public static List<ParInfo> List()
        {
            List<ParInfo> r = new List<ParInfo>(); IEquationMgr em = EM(); if (em == null) return r;
            int n = em.GetCount(); List<string> lhs = new List<string>(), rhs = new List<string>(); List<bool> glob = new List<bool>(); List<double> val = new List<double>();
            for (int i = 0; i < n; i++)
            {
                string l = null, rh = null; bool g = false; double v = double.NaN;
                try { Par.SplitEquation(em.get_Equation(i), out l, out rh); g = em.get_GlobalVariable(i); v = em.get_Value(i); } catch { }
                lhs.Add(l); rhs.Add(rh); glob.Add(g); val.Add(v);
            }
            for (int i = 0; i < n; i++)
            {
                if (!glob[i] || lhs[i] == null || lhs[i].StartsWith("__", StringComparison.Ordinal)) continue;
                ParInfo p = new ParInfo(); p.Name = lhs[i]; p.Value = val[i];
                string e = rhs[i] ?? ""; int c = Par.CommentAt(e); if (c >= 0) { p.Note = e.Substring(c + 1).Trim(); e = e.Substring(0, c); }
                p.Expression = e.Trim();
                Regex use = new Regex("\"" + Regex.Escape(p.Name) + "\"", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                for (int j = 0; j < n; j++)
                {
                    if (j == i || lhs[j] == null || rhs[j] == null) continue;
                    string rj = rhs[j]; int cj = Par.CommentAt(rj); if (cj >= 0) rj = rj.Substring(0, cj);
                    if (!use.IsMatch(rj)) continue;
                    if (!glob[j] && use.Replace(rj.Trim(), "", 1).Trim() == "") p.Drives.Add(lhs[j]); else p.UsedBy.Add(lhs[j]);
                }
                r.Add(p);
            }
            foreach (ParInfo p in r) p.Kind = Kind(p, r, 0);
            return r;
        }

        // From the unit in the expression; else from the dimensions linked to it (P8: swDimensionParamType_e); else from the variables
        // the expression names; else "number".
        static string Kind(ParInfo p, List<ParInfo> all, int depth)
        {
            string e = p.Expression;
            if (Regex.IsMatch(e, @"\d\s*deg\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return "angle";
            if (Regex.IsMatch(e, @"\d\s*(mm|cm|m|in|ft)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return "length";
            IModelDoc2 doc = Ctx.Model();
            foreach (string dn in p.Drives.Concat(p.UsedBy.Where(u => u.IndexOf('@') > 0)))
            {
                int t = -1; try { IDimension d = doc.Parameter(dn) as IDimension; if (d != null) t = d.GetType(); } catch { }
                if (t == 0) return "length"; if (t == 1) return "angle"; if (t == 2) return "count";
            }
            if (depth < 8)
                foreach (Match m in Regex.Matches(e, "\"([^\"]+)\""))
                {
                    ParInfo q = all.FirstOrDefault(x => string.Equals(x.Name, m.Groups[1].Value, StringComparison.OrdinalIgnoreCase));
                    if (q != null && q != p) { string k = q.Kind ?? Kind(q, all, depth + 1); if (k != "number") return k; }
                }
            return "number";
        }

        // 0 length, 1 angle, 2 count or number; -1 when there is no such variable.
        public static int KindCode(string name)
        {
            ParInfo p = List().FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)); if (p == null) return -1;
            return p.Kind == "length" ? 0 : p.Kind == "angle" ? 1 : 2;
        }

        public static ParInfo Get(string name) { return List().FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)); }

        // The parameters section: one line per variable, then the equations that are not plain links ("D2@Sketch1" = "w" / 4).
        public static List<string> Text()
        {
            List<string> o = new List<string>(); List<ParInfo> ps = List(); IEquationMgr em = EM();
            o.Add("Parameters: " + ps.Count + (ps.Count == 0 ? " (none: Par.Set in sw_exec, or sw_parameters add)" : ""));
            foreach (ParInfo p in ps) o.Add("  " + p.Line());
            if (em == null) return o;
            List<string> other = new List<string>(); int n = em.GetCount();
            for (int i = 0; i < n; i++)
            {
                string l, rh; bool g = false; try { g = em.get_GlobalVariable(i); } catch { }
                if (g || !Par.SplitEquation(em.get_Equation(i), out l, out rh)) continue;
                string bare = rh; int c = Par.CommentAt(bare); if (c >= 0) bare = bare.Substring(0, c);
                if (Regex.IsMatch(bare.Trim(), "^\"[^\"]+\"$")) continue;   // a plain link, listed under its variable
                double v = double.NaN; try { v = em.get_Value(i); } catch { }
                other.Add("  \"" + l + "\" = " + rh.Trim() + " -> " + Ctx.N(v));
            }
            if (other.Count > 0) { o.Add("Other equations: " + other.Count); o.AddRange(other); }
            string linked = Par.LinkedFile(); if (linked != null) o.Add("Linked to the equation file " + linked + " (Par.Refresh reads it again; Par.Unlink ends the link)");
            return o;
        }
    }
}
