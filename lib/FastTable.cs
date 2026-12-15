// Fastener and insert tables (docs/DESIGN.md Y5): standard sizes only, no stock list and nothing personal (R29). Static tables in C#,
// because the library is compiled into every script: metric M2 to M8 (index 0 to 6) and inch #4 to 1/4 (index 0 to 4), all lengths
// in mm at the surface (the inch tables are written in inches, as their standards print them, and converted on the way out).
// Each table names its source. A row marked CHECK was not confirmed from two agreeing sources when the table was written
// (2026-12-14): confirm it against the standard or the maker's sheet before relying on it. tests/t30_making_lib.py compares the
// metric clearance (normal), tap drill and countersink columns with this install's Hole Wizard. No SOLIDWORKS call; works anywhere. C# 5.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SwLib
{
    // One heat-set insert: its length, body diameter, the pilot hole to mould or print, the lead-in chamfer (per side, at 45 deg) and
    // the least wall to leave around the pilot. mm.
    public class FastInsert
    {
        public string Size = "", Series = "";
        public double Length, OD, Pilot, Lead, MinWall;
    }

    public static class FastTable
    {
        const double In = 25.4;
        public static readonly string[] Metric = { "M2", "M2.5", "M3", "M4", "M5", "M6", "M8" };
        public static readonly string[] Inch = { "#4", "#6", "#8", "#10", "1/4" };

        // ------------------------------------------------------------------ metric tables (mm)

        // ISO 261 / ISO 262 coarse series: nominal diameter and pitch.
        static readonly double[] MDia = { 2, 2.5, 3, 4, 5, 6, 8 };
        static readonly double[] MPitch = { 0.4, 0.45, 0.5, 0.7, 0.8, 1.0, 1.25 };

        // ISO 273:1979 clearance holes: fine (close), medium (normal), coarse (loose). Two supplier charts agree on every row; the
        // normal M3 and M4 are also this install's Hole Wizard values (PROBES P82).
        static readonly double[][] Iso273 =
        {
            new double[] { 2.2, 2.4, 2.6 },    // M2
            new double[] { 2.7, 2.9, 3.1 },    // M2.5
            new double[] { 3.2, 3.4, 3.6 },    // M3
            new double[] { 4.3, 4.5, 4.8 },    // M4
            new double[] { 5.3, 5.5, 5.8 },    // M5
            new double[] { 6.4, 6.6, 7.0 },    // M6
            new double[] { 8.4, 9.0, 10.0 },   // M8
        };

        // ISO 2306 tap drills for the coarse thread (about d - P). M4 3.3 and M5 4.2 are this install's Hole Wizard values (P83).
        static readonly double[] MTapDrill = { 1.6, 2.05, 2.5, 3.3, 4.2, 5.0, 6.8 };

        // ISO 4762 hexagon socket head cap screw: head diameter dk (max, plain head), head height k (max), hexagon socket s.
        static readonly double[][] Iso4762 =
        {
            new double[] { 3.8, 2.0, 1.5 },    // M2
            new double[] { 4.5, 2.5, 2.0 },    // M2.5
            new double[] { 5.5, 3.0, 2.5 },    // M3
            new double[] { 7.0, 4.0, 3.0 },    // M4
            new double[] { 8.5, 5.0, 4.0 },    // M5
            new double[] { 10.0, 6.0, 5.0 },   // M6
            new double[] { 13.0, 8.0, 6.0 },   // M8
        };

        // ISO 7380-1 hexagon socket button head screw: dk (max), k (max), s. The standard starts at M3.
        static readonly double[][] Iso7380 =
        {
            new double[] { 3.5, 1.3, 1.3 },    // M2    CHECK: not in ISO 7380-1; a common commercial size
            new double[] { 4.5, 1.5, 1.5 },    // M2.5  CHECK: not in ISO 7380-1; one supplier table lists it as a variation
            new double[] { 5.7, 1.65, 2.0 },   // M3
            new double[] { 7.6, 2.2, 2.5 },    // M4
            new double[] { 9.5, 2.75, 3.0 },   // M5
            new double[] { 10.5, 3.3, 4.0 },   // M6
            new double[] { 14.0, 4.4, 5.0 },   // M8
        };

        // ISO 10642 hexagon socket countersunk head screw, 90 deg: dk (theoretical, the sharp corner a countersink is cut to), k (max), s.
        // The standard starts at M3. M4 8.96 is this install's Hole Wizard countersink (P82); dk follows 2.24 d on every row.
        static readonly double[][] Iso10642 =
        {
            new double[] { 4.0, 1.2, 1.3 },     // M2    CHECK: not in ISO 10642; commercial flat head sizes
            new double[] { 5.0, 1.5, 1.5 },     // M2.5  CHECK: not in ISO 10642; commercial flat head sizes
            new double[] { 6.72, 1.86, 2.0 },   // M3    CHECK k and s (one source)
            new double[] { 8.96, 2.48, 2.5 },   // M4    CHECK k and s (one source)
            new double[] { 11.2, 3.1, 3.0 },    // M5    CHECK k and s (one source)
            new double[] { 13.44, 3.72, 4.0 },  // M6    CHECK k and s (one source)
            new double[] { 17.92, 4.96, 5.0 },  // M8    CHECK k and s (one source)
        };

        // ISO 4032 hexagon regular nut: width across flats s, height m (max).
        static readonly double[][] Iso4032 =
        {
            new double[] { 4.0, 1.6 },    // M2
            new double[] { 5.0, 2.0 },    // M2.5
            new double[] { 5.5, 2.4 },    // M3
            new double[] { 7.0, 3.2 },    // M4
            new double[] { 8.0, 4.7 },    // M5
            new double[] { 10.0, 5.2 },   // M6
            new double[] { 13.0, 6.8 },   // M8
        };

        // ISO 7089 plain washer, normal series: inner diameter d1, outer diameter d2, thickness h (nominal).
        static readonly double[][] Iso7089 =
        {
            new double[] { 2.2, 5.0, 0.3 },    // M2
            new double[] { 2.7, 6.0, 0.5 },    // M2.5
            new double[] { 3.2, 7.0, 0.5 },    // M3
            new double[] { 4.3, 9.0, 0.8 },    // M4
            new double[] { 5.3, 10.0, 1.0 },   // M5
            new double[] { 6.4, 12.0, 1.6 },   // M6
            new double[] { 8.4, 16.0, 1.6 },   // M8
        };

        // DIN 974-1 counterbores for hexagon socket head cap screws, series 1: diameter, and depth = k + 0.4 (0.6 from M8) so the
        // head sits just under the surface. CHECK: every row is from one source (the standard's table was not reachable).
        static readonly double[][] Din974 =
        {
            new double[] { 4.4, 2.4 },     // M2    CHECK
            new double[] { 5.5, 2.9 },     // M2.5  CHECK
            new double[] { 6.5, 3.4 },     // M3    CHECK
            new double[] { 8.0, 4.4 },     // M4    CHECK
            new double[] { 10.0, 5.4 },    // M5    CHECK
            new double[] { 11.0, 6.4 },    // M6    CHECK
            new double[] { 15.0, 8.6 },    // M8    CHECK
        };

        // ISO 4762 preferred nominal lengths, and the shortest and longest the standard lists for each size.
        static readonly double[] MLengthSeries = { 2, 2.5, 3, 4, 5, 6, 8, 10, 12, 16, 20, 25, 30, 35, 40, 45, 50, 55, 60, 65, 70, 80 };
        static readonly double[][] MLengthRange =
        {
            new double[] { 3, 20 },    // M2
            new double[] { 4, 25 },    // M2.5
            new double[] { 5, 30 },    // M3
            new double[] { 6, 40 },    // M4
            new double[] { 8, 50 },    // M5
            new double[] { 10, 60 },   // M6
            new double[] { 12, 80 },   // M8
        };

        // Heat-set inserts, series "generic": the short knurled brass inserts sold for 3D prints under many names. Insert length,
        // body diameter, pilot hole, least wall around the pilot. Sources: the CNC Kitchen insert sheet and two fastener suppliers'
        // pilot tables. The hole is made the insert's length + 1 mm deep (CNC Kitchen), flat bottomed. A maker's own sheet wins:
        // Ft.Insert(size, pilot: ..., length: ...).
        static readonly double[][] InsertGeneric =
        {
            new double[] { 3.0, 3.6, 3.2, 1.3 },     // M2    CHECK wall (one source)
            new double[] { 4.0, 4.6, 4.0, 1.6 },     // M2.5  CHECK pilot (one source)
            new double[] { 5.7, 4.6, 4.0, 1.6 },     // M3    CHECK wall (one source)
            new double[] { 8.1, 6.3, 5.6, 2.1 },     // M4    CHECK pilot: sources say 5.3, 5.6 and 5.7
            new double[] { 9.5, 7.1, 6.4, 2.6 },     // M5    CHECK wall (one source)
            new double[] { 12.7, 8.7, 8.0, 3.3 },    // M6    CHECK pilot: sources say 7.6 and 8.0
            new double[] { 12.7, 10.1, 9.6, 4.5 },   // M8    CHECK the whole row (one source)
        };
        // The lead-in chamfer on the pilot's mouth, per side at 45 deg: a library default, not from a source (the insert sheets say
        // none is needed; a small one centres the insert).
        static readonly double[] InsertLead = { 0.3, 0.3, 0.3, 0.4, 0.4, 0.5, 0.5 };

        // ------------------------------------------------------------------ inch tables (inches)

        // ASME B1.1 UNC: major diameter and threads per inch.
        static readonly double[] IDia = { 0.112, 0.138, 0.164, 0.190, 0.250 };
        static readonly int[] ITpi = { 40, 32, 32, 24, 20 };

        // ASME B18.2.8 clearance holes: close, normal, loose. #6 normal 0.170 (4.318 mm) is this install's Hole Wizard value (P83).
        static readonly double[][] B1828 =
        {
            new double[] { 0.120, 0.129, 0.144 },   // #4
            new double[] { 0.154, 0.170, 0.185 },   // #6    CHECK close and loose (one source)
            new double[] { 0.180, 0.196, 0.213 },   // #8    CHECK (one source)
            new double[] { 0.206, 0.221, 0.238 },   // #10   CHECK (one source)
            new double[] { 0.266, 0.281, 0.297 },   // 1/4
        };

        // Tap drills for UNC, about 75 % thread: #43, #36, #29, #25, #7. 1/4-20 0.201 (5.105 mm) is this install's Hole Wizard value (P83).
        static readonly double[] ITapDrill = { 0.0890, 0.1065, 0.1360, 0.1495, 0.2010 };

        // ASME B18.3 socket head cap screw: head diameter (max), head height (max), hexagon socket.
        static readonly double[][] B183Cap =
        {
            new double[] { 0.183, 0.112, 3.0 / 32 },   // #4    CHECK (one source)
            new double[] { 0.226, 0.138, 7.0 / 64 },   // #6    CHECK (one source)
            new double[] { 0.270, 0.164, 9.0 / 64 },   // #8    CHECK (one source)
            new double[] { 0.312, 0.190, 5.0 / 32 },   // #10   CHECK (one source)
            new double[] { 0.375, 0.250, 3.0 / 16 },   // 1/4   CHECK (one source)
        };

        // ASME B18.3 button head socket cap screw: head diameter, head height, hexagon socket. CHECK: every row is from one source.
        static readonly double[][] B183Button =
        {
            new double[] { 0.213, 0.059, 1.0 / 16 },   // #4    CHECK
            new double[] { 0.262, 0.073, 5.0 / 64 },   // #6    CHECK
            new double[] { 0.312, 0.087, 3.0 / 32 },   // #8    CHECK
            new double[] { 0.361, 0.101, 1.0 / 8 },    // #10   CHECK
            new double[] { 0.437, 0.132, 5.0 / 32 },   // 1/4   CHECK
        };

        // ASME B18.3 flat countersunk head socket cap screw, 82 deg: head diameter (theoretical sharp), head height, hexagon socket.
        // CHECK: every row is from one source.
        static readonly double[][] B183Flat =
        {
            new double[] { 0.255, 0.083, 1.0 / 16 },   // #4    CHECK
            new double[] { 0.307, 0.097, 5.0 / 64 },   // #6    CHECK
            new double[] { 0.359, 0.112, 3.0 / 32 },   // #8    CHECK
            new double[] { 0.411, 0.127, 1.0 / 8 },    // #10   CHECK
            new double[] { 0.531, 0.161, 5.0 / 32 },   // 1/4   CHECK
        };

        // Counterbores for inch socket head cap screws (the usual shop chart, as printed beside ASME B18.3 tables): diameter; the depth
        // is the head height. CHECK: every row is from one source.
        static readonly double[] ICbore = { 7.0 / 32, 9.0 / 32, 5.0 / 16, 3.0 / 8, 7.0 / 16 };

        // Machine screw nuts (ASME B18.6.3) for #4 to #10 and the finished hex nut (ASME B18.2.2) for 1/4: across flats, height.
        // CHECK: every row is from one source.
        static readonly double[][] INut =
        {
            new double[] { 1.0 / 4, 3.0 / 32 },    // #4    CHECK
            new double[] { 5.0 / 16, 7.0 / 64 },   // #6    CHECK
            new double[] { 11.0 / 32, 1.0 / 8 },   // #8    CHECK
            new double[] { 3.0 / 8, 1.0 / 8 },     // #10   CHECK
            new double[] { 7.0 / 16, 7.0 / 32 },   // 1/4   CHECK
        };

        // Flat washers, SAE pattern: inner diameter, outer diameter, thickness. CHECK: every row is from one source.
        static readonly double[][] IWasher =
        {
            new double[] { 0.125, 0.312, 0.032 },   // #4    CHECK
            new double[] { 0.156, 0.375, 0.049 },   // #6    CHECK
            new double[] { 0.188, 0.438, 0.049 },   // #8    CHECK
            new double[] { 0.219, 0.500, 0.049 },   // #10   CHECK
            new double[] { 0.281, 0.625, 0.065 },   // 1/4   CHECK
        };

        // ASME B18.3 nominal lengths: steps of 1/16 to 1/4, 1/8 to 1, 1/4 above; the range kept for each size is what is commonly
        // stocked. CHECK: the ranges are from one source.
        static readonly double[][] ILengthRange =
        {
            new double[] { 0.1875, 1.0 },   // #4    CHECK
            new double[] { 0.25, 1.5 },     // #6    CHECK
            new double[] { 0.25, 2.0 },     // #8    CHECK
            new double[] { 0.25, 2.0 },     // #10   CHECK
            new double[] { 0.375, 3.0 },    // 1/4   CHECK
        };

        // ------------------------------------------------------------------ materials

        // Density by material text, kg/m3, for the mass of a part whose file carries no SOLIDWORKS material (a vendor part's Material
        // property, a printed part). The first key the lower-case text contains wins, so the longer names come first. Steel,
        // stainless, aluminium and brass are the SOLIDWORKS library's own values within 1 % (PROBES P84); the print plastics are
        // typical filament data sheet values.
        static readonly KeyValuePair<string, double>[] Densities =
        {
            new KeyValuePair<string, double>("stainless", 8000), new KeyValuePair<string, double>("18-8", 8000),
            new KeyValuePair<string, double>("304", 8000), new KeyValuePair<string, double>("316", 8000),
            new KeyValuePair<string, double>("a2-70", 8000), new KeyValuePair<string, double>("a4-70", 8000),
            new KeyValuePair<string, double>("brass", 8500),
            new KeyValuePair<string, double>("aluminium", 2700), new KeyValuePair<string, double>("aluminum", 2700),
            new KeyValuePair<string, double>("6061", 2700), new KeyValuePair<string, double>("7075", 2810),
            new KeyValuePair<string, double>("nylon", 1150), new KeyValuePair<string, double>("pa12", 1010), new KeyValuePair<string, double>("pa6", 1140),
            new KeyValuePair<string, double>("petg", 1270), new KeyValuePair<string, double>("pla", 1240),
            new KeyValuePair<string, double>("asa", 1070), new KeyValuePair<string, double>("abs", 1040),
            new KeyValuePair<string, double>("steel", 7850),
        };

        // ------------------------------------------------------------------ sizes

        // "m3", "M3x0.5", "M3 x 0.5" -> "M3"; "#6-32", "6-32", "No.6" -> "#6"; "1/4-20", "1/4\"" -> "1/4". Unknown text comes back trimmed.
        public static string Key(string size)
        {
            string s = (size ?? "").Trim().Replace(" ", "").Replace("\"", "");
            if (s == "") return "";
            if (s[0] == 'm' || s[0] == 'M')
            {
                s = "M" + s.Substring(1).Replace(',', '.');
                int x = s.IndexOfAny(new char[] { 'x', 'X' }); if (x > 0) s = s.Substring(0, x);
                return s;
            }
            if (s.StartsWith("No.", StringComparison.OrdinalIgnoreCase)) s = "#" + s.Substring(3);
            else if (s.StartsWith("No", StringComparison.OrdinalIgnoreCase)) s = "#" + s.Substring(2);
            int dash = s.IndexOf('-'); if (dash > 0) s = s.Substring(0, dash);
            if (s.Length > 0 && char.IsDigit(s[0]) && s.IndexOf('/') < 0) s = "#" + s;
            return s;
        }

        static int Find(string size, out bool inch)
        {
            string k = Key(size); inch = false;
            int i = Array.IndexOf(Metric, k); if (i >= 0) return i;
            i = Array.IndexOf(Inch, k); if (i >= 0) { inch = true; return i; }
            return -1;
        }

        static int Row(string size, out bool inch)
        {
            int i = Find(size, out inch);
            if (i < 0) Ctx.Fail("the fastener tables have no size '" + size + "'; they hold " + string.Join(", ", Metric) + " and " + string.Join(", ", Inch) + " (lib/FastTable.cs)");
            return i;
        }

        public static bool Known(string size) { bool inch; return Find(size, out inch) >= 0; }
        public static bool IsInch(string size) { bool inch; Row(size, out inch); return inch; }
        public static IEnumerable<string> Sizes() { return Metric.Concat(Inch); }

        // Nominal (major) diameter, mm.
        public static double Dia(string size) { bool inch; int i = Row(size, out inch); return inch ? IDia[i] * In : MDia[i]; }
        // Coarse (UNC) pitch, mm.
        public static double Pitch(string size) { bool inch; int i = Row(size, out inch); return inch ? In / ITpi[i] : MPitch[i]; }
        // "M3x0.5", "#6-32", "1/4-20": the thread as the Hole Wizard's tapped hole tables name it.
        public static string Thread(string size)
        {
            bool inch; int i = Row(size, out inch);
            return inch ? Inch[i] + "-" + ITpi[i].ToString(CultureInfo.InvariantCulture) : Metric[i] + "x" + MPitch[i].ToString("0.0##", CultureInfo.InvariantCulture);
        }
        // The root of the external thread, d - 1.2269 P (ISO 68-1; the 60 deg UN form has the same depth): the diameter a simplified
        // screw is modelled at over its threaded length, so it passes a tapped hole's drill without reading as interference.
        public static double RootDia(string size) { return Dia(size) - 1.2269 * Pitch(size); }
        // A label safe in a file name: "M3", "M2.5", "n6-32", "1_4-20".
        public static string FileLabel(string size)
        {
            bool inch; int i = Row(size, out inch);
            return inch ? Thread(size).Replace("#", "n").Replace("/", "_") : Metric[i];
        }

        // ------------------------------------------------------------------ holes

        // "close" (fine, H12), "normal" (medium, H13; "free" is taken as normal) or "loose" (coarse, H14).
        public static string FitName(string fit)
        {
            string f = (fit ?? "normal").Trim().ToLowerInvariant();
            if (f == "" || f == "normal" || f == "medium" || f == "free") return "normal";
            if (f == "close" || f == "fine") return "close";
            if (f == "loose" || f == "coarse") return "loose";
            Ctx.Fail("a clearance fit is \"close\", \"normal\" or \"loose\" (ISO 273 fine, medium, coarse; ASME B18.2.8 close, normal, loose), not '" + fit + "'"); return null;
        }
        public static int FitIndex(string fit) { string f = FitName(fit); return f == "close" ? 0 : f == "normal" ? 1 : 2; }

        // The clearance hole for a screw of that size, mm.
        public static double Clearance(string size, string fit = "normal")
        {
            bool inch; int i = Row(size, out inch); int k = FitIndex(fit);
            return inch ? Math.Round(B1828[i][k] * In, 4) : Iso273[i][k];
        }

        // The tap drill for the coarse (UNC) thread, mm.
        public static double TapDrill(string size) { bool inch; int i = Row(size, out inch); return inch ? Math.Round(ITapDrill[i] * In, 4) : MTapDrill[i]; }

        // The counterbore for a socket head cap screw: { diameter, depth } mm.
        public static double[] Cbore(string size)
        {
            bool inch; int i = Row(size, out inch);
            return inch ? new double[] { Math.Round(ICbore[i] * In, 4), Math.Round(B183Cap[i][1] * In, 4) } : new double[] { Din974[i][0], Din974[i][1] };
        }

        // The countersink for a flat head socket screw: { diameter mm, included angle deg } (90 deg ISO 10642, 82 deg inch).
        public static double[] Csk(string size)
        {
            bool inch; int i = Row(size, out inch);
            return inch ? new double[] { Math.Round(B183Flat[i][0] * In, 4), 82 } : new double[] { Iso10642[i][0], 90 };
        }

        // The size whose clearance hole (any fit) is dia within tol mm: an exact normal fit first, then any exact fit, then the
        // nearest; null when nothing is within tol. fit: the fit it matched.
        public static string SizeOfClearance(double dia, out string fit, double tol = 0.1)
        {
            fit = null; string best = null; double bd = double.MaxValue; string[] fits = { "close", "normal", "loose" };
            foreach (int k in new int[] { 1, 0, 2 })
                foreach (string s in Sizes())
                {
                    double d = Math.Abs(Clearance(s, fits[k]) - dia);
                    if (d < bd - 1e-9) { bd = d; best = s; fit = fits[k]; }
                }
            if (best == null || bd > tol + 1e-9) { fit = null; return null; }
            return best;
        }

        // ------------------------------------------------------------------ screws, nuts, washers

        // "shcs" (socket head cap), "button" or "csk" (flat countersunk); a few other spellings are taken.
        public static string HeadName(string head)
        {
            string h = (head ?? "shcs").Trim().ToLowerInvariant().Replace(" ", "").Replace("-", "").Replace("_", "");
            if (h == "" || h == "shcs" || h == "cap" || h == "sockethead" || h == "socketheadcap" || h == "socketcap") return "shcs";
            if (h == "button" || h == "buttonhead" || h == "bhcs") return "button";
            if (h == "csk" || h == "flat" || h == "flathead" || h == "countersunk" || h == "fhcs") return "csk";
            Ctx.Fail("a screw head is \"shcs\" (socket head cap), \"button\" or \"csk\" (flat countersunk), not '" + head + "'"); return null;
        }

        // { head diameter, head height, hexagon socket } mm. For "csk" the diameter is the theoretical sharp one and the head height
        // is inside the nominal length.
        public static double[] Head(string size, string head = "shcs")
        {
            bool inch; int i = Row(size, out inch); string h = HeadName(head);
            double[] r = inch ? (h == "shcs" ? B183Cap[i] : h == "button" ? B183Button[i] : B183Flat[i]) : (h == "shcs" ? Iso4762[i] : h == "button" ? Iso7380[i] : Iso10642[i]);
            double k = inch ? In : 1;
            return new double[] { Math.Round(r[0] * k, 4), Math.Round(r[1] * k, 4), Math.Round(r[2] * k, 4) };
        }

        // { across flats, height } mm.
        public static double[] Nut(string size)
        {
            bool inch; int i = Row(size, out inch); double[] r = inch ? INut[i] : Iso4032[i]; double k = inch ? In : 1;
            return new double[] { Math.Round(r[0] * k, 4), Math.Round(r[1] * k, 4) };
        }

        // { inner diameter, outer diameter, thickness } mm.
        public static double[] Washer(string size)
        {
            bool inch; int i = Row(size, out inch); double[] r = inch ? IWasher[i] : Iso7089[i]; double k = inch ? In : 1;
            return new double[] { Math.Round(r[0] * k, 4), Math.Round(r[1] * k, 4), Math.Round(r[2] * k, 4) };
        }

        // The standard nominal lengths of a screw of that size, mm, shortest first.
        public static double[] Lengths(string size)
        {
            bool inch; int i = Row(size, out inch); List<double> r = new List<double>();
            if (!inch) { foreach (double l in MLengthSeries) if (l >= MLengthRange[i][0] - 1e-9 && l <= MLengthRange[i][1] + 1e-9) r.Add(l); return r.ToArray(); }
            for (int n = 2; n <= 64; n++)   // sixteenths of an inch
            {
                double l = n / 16.0; if (l < ILengthRange[i][0] - 1e-9 || l > ILengthRange[i][1] + 1e-9) continue;
                bool std = l <= 0.25 + 1e-9 || (l <= 1 + 1e-9 && n % 2 == 0) || n % 4 == 0;
                if (std) r.Add(Math.Round(l * In, 4));
            }
            return r.ToArray();
        }

        // "10 mm" or "12.7 mm (1/2 in)".
        public static string LengthText(string size, double mm)
        {
            bool inch; Find(size, out inch);
            if (!inch) return Ctx.N(mm) + " mm";
            int n = (int)Math.Round(mm / In * 16); int den = 16; while (n % 2 == 0 && den > 1) { n /= 2; den /= 2; }
            string frac = den == 1 ? n.ToString(CultureInfo.InvariantCulture) : (n > den ? (n / den) + "-" + (n % den) + "/" + den : n + "/" + den);
            return Ctx.N(mm) + " mm (" + frac + " in)";
        }

        // ------------------------------------------------------------------ inserts

        public static FastInsert Insert(string size, string series = "generic")
        {
            string sr = (series ?? "generic").Trim().ToLowerInvariant(); if (sr == "") sr = "generic";
            if (sr != "generic") Ctx.Fail("the insert tables hold the series \"generic\" only (short knurled brass heat-set inserts); for another maker pass its sheet's values: Ft.Insert(size, pilot: <mm>, length: <mm>)");
            bool inch; int i = Row(size, out inch);
            if (inch) Ctx.Fail("the insert table has no inch sizes; pass the maker's values: Ft.Insert(\"" + size + "\", pilot: <mm>, length: <mm>)");
            FastInsert r = new FastInsert(); r.Size = Metric[i]; r.Series = sr;
            r.Length = InsertGeneric[i][0]; r.OD = InsertGeneric[i][1]; r.Pilot = InsertGeneric[i][2]; r.MinWall = InsertGeneric[i][3]; r.Lead = InsertLead[i];
            return r;
        }

        // ------------------------------------------------------------------ materials

        // kg/m3 for a material text ("18-8 Stainless Steel", "PETG", "6061 Alloy"); NaN when the table has no key the text contains.
        public static double Density(string material)
        {
            string m = (material ?? "").Trim().ToLowerInvariant(); if (m == "") return double.NaN;
            foreach (KeyValuePair<string, double> kv in Densities) if (Has(m, kv.Key)) return kv.Value;
            return double.NaN;
        }

        // Does the lower-case text name the key? A short key of letters only ("pla", "abs") must be a word of its own, so "plain
        // carbon steel" is not PLA; any other key ("stainless", "18-8", "6061") may sit anywhere in the text.
        static bool Has(string text, string key)
        {
            bool word = key.Length <= 4; foreach (char c in key) if (!char.IsLetter(c)) word = false;
            if (!word) return text.IndexOf(key, StringComparison.Ordinal) >= 0;
            foreach (string t in text.Split(new char[] { ' ', '-', '/', ',', '(', ')', '+', '_', '.', ';', ':' }, StringSplitOptions.RemoveEmptyEntries)) if (t == key) return true;
            return false;
        }

        // What a thread is cut into, for the engagement rule: "steel" (steel, stainless, also brass and other hard metals), "aluminium",
        // "plastic" (nylon and every print plastic), or null when the text says none of them.
        public static string MaterialClass(string material)
        {
            string m = (material ?? "").Trim().ToLowerInvariant(); if (m == "") return null;
            foreach (string k in new string[] { "alumin", "6061", "6063", "7075", "5052", "2024", "magnesium", "zinc" }) if (Has(m, k)) return "aluminium";
            foreach (string k in new string[] { "steel", "stainless", "18-8", "304", "316", "iron", "brass", "bronze", "copper", "titanium", "aisi" }) if (Has(m, k)) return "steel";
            foreach (string k in new string[] { "plastic", "print", "nylon", "pa6", "pa12", "petg", "pla", "abs", "asa", "pc", "polycarbonate", "acetal", "delrin", "pom", "peek", "hdpe", "uhmw", "acrylic", "resin", "tpu" })
                if (Has(m, k)) return "plastic";
            return null;
        }

        // Thread engagement in a tapped hole as a multiple of the screw diameter: steel 1.0, aluminium 2.0, plastic or print 2.5
        // (DESIGN Y4: defaults to confirm for the job).
        public static double EngageFactor(string materialClass)
        {
            return materialClass == "steel" ? 1.0 : materialClass == "aluminium" ? 2.0 : 2.5;
        }

        // The SOLIDWORKS Materials library name that fits a material text, or null (PLA, PETG and ASA are not in the library, P84).
        public static string LibraryMaterial(string material)
        {
            string m = (material ?? "").Trim().ToLowerInvariant(); if (m == "") return null;
            if (m.IndexOf("316", StringComparison.Ordinal) >= 0) return "AISI 316 Stainless Steel Sheet (SS)";
            if (m.IndexOf("stainless", StringComparison.Ordinal) >= 0 || m.IndexOf("18-8", StringComparison.Ordinal) >= 0 || m.IndexOf("304", StringComparison.Ordinal) >= 0) return "AISI 304";
            if (m.IndexOf("brass", StringComparison.Ordinal) >= 0) return "Brass";
            if (m.IndexOf("alumin", StringComparison.Ordinal) >= 0 || m.IndexOf("6061", StringComparison.Ordinal) >= 0) return "6061 Alloy";
            if (m.IndexOf("nylon", StringComparison.Ordinal) >= 0) return "Nylon 6/10";
            if (m == "abs") return "ABS";
            if (m.IndexOf("alloy steel", StringComparison.Ordinal) >= 0) return "Alloy Steel";
            if (m.IndexOf("steel", StringComparison.Ordinal) >= 0) return "Plain Carbon Steel";
            return null;
        }
    }
}
