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

        // The document a call that changes it may work on (a sketch, a feature, a parameter, a body, a face name): the one the script
        // started on, which sw_exec checked (one this server made, or user_file_ok), or another this server made. Model() follows the
        // active document, so a script that activated the user's own document would otherwise change it unchecked (audit 2026-12-14;
        // Asm.AsmWrite is the same check for assemblies).
        public static IModelDoc2 WriteModel(string call)
        {
            IModelDoc2 d = Model();
            if (MayWrite(d)) return d;
            string start = "none"; try { if (Doc != null) start = AsmRead.DocName(Doc); } catch { start = "a document no longer open"; }
            Fail(call + " would change " + AsmRead.DocName(d) + ", the active document, which is not the one this script started on (" + start + ") and which this server did not make, so it counts as the user's. Nothing was changed. " +
                "Activate the script's own document again before calling " + call + ", or change " + AsmRead.DocName(d) + " in an sw_exec call of its own (a user's document needs user_file_ok, given only when the user asked for it to be changed)");
            return d;
        }

        // The script's own document, or one this server made: by its path in created.txt once saved, by its title in this SOLIDWORKS
        // session before that (lib/ParShare.cs).
        internal static bool MayWrite(IModelDoc2 d)
        {
            if (d == null) return false;
            if (SameDoc(d, Doc)) return true;
            string p = ""; try { p = d.GetPathName() ?? ""; } catch { return false; }
            if (p != "") return Par.ServerMade(p);
            int pid = 0; string t = null; try { if (App != null) pid = App.GetProcessID(); t = d.GetTitle(); } catch { }
            return Par.ServerMadeTitle(pid, t);
        }

        // The same document: the same COM object, the same path, or (both never saved) the same title.
        internal static bool SameDoc(IModelDoc2 a, IModelDoc2 b)
        {
            if (a == null || b == null) return false; if (ReferenceEquals(a, b)) return true;
            string pa = "", pb = "", ta = null, tb = null;
            try { pa = a.GetPathName() ?? ""; pb = b.GetPathName() ?? ""; ta = a.GetTitle(); tb = b.GetTitle(); } catch { return false; }
            return pa != "" ? string.Equals(pa, pb, StringComparison.OrdinalIgnoreCase) : pb == "" && string.Equals(ta, tb, StringComparison.Ordinal);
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
