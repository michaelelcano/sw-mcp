// sw_api_docs: signatures and enum values read from the installed interop assemblies.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace SwMcp
{
    public static class ApiDocs
    {
        static readonly Assembly Api = typeof(SolidWorks.Interop.sldworks.ISldWorks).Assembly, Const = typeof(SolidWorks.Interop.swconst.swDocumentTypes_e).Assembly;
        static Regex Wild(string p) { return new Regex("^" + Regex.Escape(p).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.IgnoreCase); }

        static string TypeName(Type t)
        {
            string n = t.Name.TrimEnd('&');
            switch (n) { case "String": return "string"; case "Int32": return "int"; case "Boolean": return "bool"; case "Double": return "double"; case "Object": return "object"; case "Void": return "void"; case "Int16": return "short"; case "Int64": return "long"; case "Single": return "float"; }
            return n;
        }
        static string Sig(Type owner, MemberInfo m)
        {
            PropertyInfo p = m as PropertyInfo;
            if (p != null)
            {
                ParameterInfo[] ix = p.GetIndexParameters(); List<string> ps = new List<string>(); foreach (ParameterInfo q in ix) ps.Add(TypeName(q.ParameterType) + " " + q.Name);
                if (ix.Length > 0) return owner.Name + "." + p.Name + "[" + string.Join(", ", ps.ToArray()) + "] : " + TypeName(p.PropertyType) + "   (indexed property: call get_" + p.Name + "(...)" + (p.CanWrite ? " / set_" + p.Name + "(..., value)" : "") + ")";
                return owner.Name + "." + p.Name + " : " + TypeName(p.PropertyType) + " {" + (p.CanRead ? " get;" : "") + (p.CanWrite ? " set;" : "") + " }";
            }
            MethodInfo mi = (MethodInfo)m; List<string> a = new List<string>();
            foreach (ParameterInfo q in mi.GetParameters()) a.Add((!q.ParameterType.IsByRef ? "" : q.IsOut && !q.IsIn ? "out " : "ref ") + TypeName(q.ParameterType) + " " + q.Name);
            return owner.Name + "." + mi.Name + "(" + string.Join(", ", a.ToArray()) + ") : " + TypeName(mi.ReturnType);
        }
        static IEnumerable<MemberInfo> Members(Type t)
        {
            foreach (MemberInfo m in t.GetMembers())
            {
                if (m.MemberType == MemberTypes.Property) yield return m;
                else if (m.MemberType == MemberTypes.Method && !((MethodInfo)m).IsSpecialName) yield return m;
            }
        }
        static Type FindType(string name)
        {
            Type t = Api.GetType("SolidWorks.Interop.sldworks." + name, false, true); if (t != null) return t;
            if (!name.StartsWith("I", StringComparison.OrdinalIgnoreCase)) t = Api.GetType("SolidWorks.Interop.sldworks.I" + name, false, true);
            return t;
        }

        public static ToolResult Run(Dictionary<string, object> a)
        {
            string query = A.S(a, "query", "").Trim(); int max = A.I(a, "max_lines", 80); if (query == "") return ToolResult.Error("query is empty.");
            List<string> o = new List<string>();
            foreach (string raw in query.Split(';'))
            {
                string q = raw.Trim(); if (q == "") continue;
                if (q.StartsWith("enum:", StringComparison.OrdinalIgnoreCase) || (q.StartsWith("sw") && q.EndsWith("_e")))
                {
                    string[] parts = (q.StartsWith("enum:", StringComparison.OrdinalIgnoreCase) ? q.Substring(5) : q).Split(':'); Regex nameRx = Wild(parts[0]); Regex f = parts.Length > 1 ? Wild(parts[1]) : null; int found = 0;
                    foreach (Type t in Const.GetTypes())
                    {
                        if (!t.IsEnum || !nameRx.IsMatch(t.Name)) continue; found++;
                        List<string> vals = new List<string>(); foreach (string n in Enum.GetNames(t)) if (f == null || f.IsMatch(n)) vals.Add(n + "=" + Convert.ToInt32(Enum.Parse(t, n)));
                        o.Add(t.Name + ": " + (vals.Count > 60 ? string.Join(", ", vals.GetRange(0, 60).ToArray()) + ", ... (" + (vals.Count - 60) + " more; add a :*filter*)" : string.Join(", ", vals.ToArray())));
                    }
                    if (found == 0) o.Add("No enum matches '" + parts[0] + "'. Search with a bare word, for example 'EndCondition'.");
                    continue;
                }
                int dot = q.IndexOf('.');
                if (dot > 0)
                {
                    Type t = FindType(q.Substring(0, dot)); if (t == null) { o.Add("No type '" + q.Substring(0, dot) + "'."); continue; }
                    Regex rx = Wild(q.Substring(dot + 1)); int n = 0; foreach (MemberInfo m in Members(t)) if (rx.IsMatch(m.Name)) { o.Add(Sig(t, m)); n++; }
                    if (n == 0) { List<string> near = new List<string>(); string key = q.Substring(dot + 1).Trim('*').ToLowerInvariant(); if (key.Length > 4) key = key.Substring(0, 4); foreach (MemberInfo m in Members(t)) if (m.Name.ToLowerInvariant().Contains(key) && near.Count < 25) near.Add(m.Name); o.Add("No member matches " + q + "." + (near.Count > 0 ? " Similar: " + string.Join(", ", near.ToArray()) : "")); }
                    continue;
                }
                Type exact = FindType(q);
                if (exact != null && exact.IsInterface)
                {
                    List<string> names = new List<string>(); foreach (MemberInfo m in Members(exact)) if (!names.Contains(m.Name)) names.Add(m.Name); names.Sort();
                    o.Add(exact.Name + " members (" + names.Count + "): " + string.Join(", ", names.ToArray())); continue;
                }
                string low = q.ToLowerInvariant(); int hits = 0;
                List<string> types = new List<string>(); foreach (Type t in Api.GetTypes()) if (t.IsInterface && t.Name.StartsWith("I") && t.Name.ToLowerInvariant().Contains(low) && !t.Name.EndsWith("Events")) types.Add(t.Name);
                if (types.Count > 0) { o.Add("Types: " + string.Join(", ", types.Count > 60 ? types.GetRange(0, 60).ToArray() : types.ToArray())); hits++; }
                List<string> enums = new List<string>(); foreach (Type t in Const.GetTypes()) if (t.IsEnum && t.Name.ToLowerInvariant().Contains(low)) enums.Add(t.Name);
                if (enums.Count > 0) { o.Add("Enums: " + string.Join(", ", enums.Count > 60 ? enums.GetRange(0, 60).ToArray() : enums.ToArray())); hits++; }
                string[] main = { "ISldWorks", "IModelDoc2", "IModelDocExtension", "IPartDoc", "IAssemblyDoc", "IDrawingDoc", "IFeatureManager", "ISketchManager", "IFeature", "ISketch", "IBody2", "IFace2", "IEdge", "IView", "ISheet", "IDimension", "IDisplayDimension", "ISelectionMgr", "IComponent2", "ICustomPropertyManager", "IEquationMgr", "IConfiguration", "IModelView", "IAnnotation", "IMassProperty2" };
                int memberHits = 0;
                foreach (string tn in main) { Type t = FindType(tn); if (t == null) continue; foreach (MemberInfo m in Members(t)) if (m.Name.ToLowerInvariant().Contains(low)) { o.Add(Sig(t, m)); hits++; memberHits++; } }
                if (memberHits == 0)
                {
                    // Not on the common interfaces: look through every other interface (IModeler.CreateBodyFromBox3, ILoop2.IsOuter, ...).
                    // A member SOLIDWORKS repeats with an I-prefix (ICreateBodyFromBox) is listed once per interface either way.
                    List<string> rest = new List<string>(); HashSet<string> mainSet = new HashSet<string>(main);
                    foreach (Type t in Api.GetTypes())
                    {
                        if (!t.IsInterface || !t.Name.StartsWith("I") || t.Name.EndsWith("Events") || mainSet.Contains(t.Name)) continue;
                        foreach (MemberInfo m in Members(t)) if (m.Name.ToLowerInvariant().Contains(low)) rest.Add(Sig(t, m));
                    }
                    rest.Sort(StringComparer.Ordinal);
                    foreach (string r in rest) { o.Add(r); hits++; }
                }
                if (hits == 0) o.Add("Nothing matches '" + q + "' in any interface, enum or member name.");
            }
            StringBuilder sb = new StringBuilder(); for (int i = 0; i < o.Count && i < max; i++) sb.Append(o[i]).Append('\n');
            if (o.Count > max) sb.Append("... " + (o.Count - max) + " more lines; narrow the query or raise max_lines.\n");
            return new ToolResult().Text(sb.ToString());
        }
    }
}
