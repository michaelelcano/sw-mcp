// The modeling library's context (docs/DESIGN.md 4.1). The library is compiled into every sw_exec script (as separate source files,
// next to the generated __Script class) and into sw-mcp.exe (its readers serve sw_inspect). It never names __Script: the script's
// __Init hands it the application, the document and the output buffer here, and __Done clears them. C# 5.
using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using SolidWorks.Interop.sldworks;

namespace SwLib
{
    // ScriptRunner recognises Fail() by this simple type name (HostIds.FailType), whatever the namespace, and reports the caller's line.
    public class __ScriptFail : Exception { public __ScriptFail(string message) : base(message) { } }

    public static class Ctx
    {
        public static ISldWorks App;
        public static IModelDoc2 Doc;
        public static StringBuilder Out;
        public static bool InHost;   // the script runs inside SOLIDWORKS (SwMcpHost), not out of process

        public static void Init(object app, object doc, StringBuilder output)
        {
            App = app as ISldWorks; Doc = doc as IModelDoc2; Out = output;
            InHost = false;
            try { InHost = string.Equals(Process.GetCurrentProcess().ProcessName, "SLDWORKS", StringComparison.OrdinalIgnoreCase); } catch { }
        }

        public static void Reset()
        {
            try { Sk.Reset(); } catch { }
            App = null; Doc = null; Out = null; InHost = false;
        }

        // The document the library works on: the active one when the script switched documents, else the one it started with.
        public static IModelDoc2 Model()
        {
            IModelDoc2 d = null;
            try { if (App != null) d = App.ActiveDoc as IModelDoc2; } catch { }
            if (d == null) d = Doc;
            if (d == null) Fail("no document is open");
            return d;
        }

        public static void Print(string s) { if (Out != null) Out.AppendLine(s); }
        public static void Fail(string message) { throw new __ScriptFail(message); }

        public static double M(double mm) { return mm / 1000.0; }
        public static double Mm(double m) { return m * 1000.0; }

        // 120, 12.5, -0.0001 -> "0", 3.333333 -> "3.3333": at most 4 decimals, no trailing zeros, invariant culture.
        public static string N(double v)
        {
            if (double.IsNaN(v)) return "NaN";
            double r = Math.Round(v, 4); if (r == 0) r = 0; // no "-0"
            return r.ToString("0.####", CultureInfo.InvariantCulture);
        }

        // v with up to 'decimals' decimals (at most 12), no trailing zeros: N(0.00012, 8) -> "0.00012".
        public static string N(double v, int decimals)
        {
            if (double.IsNaN(v)) return "NaN";
            int k = Math.Max(0, Math.Min(12, decimals)); double r = Math.Round(v, k); if (r == 0) r = 0;
            return r.ToString(k == 0 ? "0" : "0." + new string('#', k), CultureInfo.InvariantCulture);
        }

        // v with as many decimals (4 to 10) as it takes to tell it from other: NApart(15.00012, 15) -> "15.00012", NApart(3, 4) -> "3".
        public static string NApart(double v, double other)
        {
            for (int k = 4; k < 10; k++) if (Math.Round(v, k) != Math.Round(other, k)) return N(v, k);
            return N(v, 10);
        }

        public static string Ids(object id)
        {
            Array a = id as Array; if (a == null) return id == null ? "?" : Convert.ToString(id, CultureInfo.InvariantCulture);
            StringBuilder b = new StringBuilder();
            foreach (object o in a) { if (b.Length > 0) b.Append('.'); b.Append(Convert.ToString(o, CultureInfo.InvariantCulture)); }
            return b.ToString();
        }
    }
}
