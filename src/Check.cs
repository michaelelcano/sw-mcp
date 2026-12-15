// sw_check: one tool, its checks picked by action (docs/DESIGN.md E1, E3, E5, X4): health (src/CheckHealth.cs, lib/Rules.cs; an
// assembly: lib/AsmRead.cs), flex (src/CheckFlex.cs), compare (src/CheckCompare.cs), interference and clearance (src/CheckInterfere.cs)
// and bends. The tool is built here rather than with T() because the time limit and the CommandInProgress guard depend on the action:
// health, flex, clearance and bends run under the guard like any other tool; compare and interference settle SOLIDWORKS and take the
// guard themselves (they run a script in the in-process host; interference on an assembly runs out of process and takes it at once),
// so they are called unguarded. An argument that belongs to other actions only is refused before anything runs, as
// Program.UnknownArgs refuses an unknown one. C# 5.
using System;
using System.Collections.Generic;
using System.Text;
using SolidWorks.Interop.sldworks;

namespace SwMcp
{
    public static partial class Tools
    {
        const int CheckHealthTimeoutMs = 120000;   // read-only walk of every sketch, dimension and equation
        const int CheckFlexTimeoutMs = 300000;     // flex stops starting cases after 150 s (CheckFlex.cs), then restores the part
        const int CheckClearanceTimeoutMs = 300000; // up to 30 components, 435 IMeasure calls; it stops starting pairs 20 s before the limit
        // compare: CompareTimeoutMs (src/CheckCompare.cs), interference: InterfereTimeoutMs (src/CheckInterfere.cs), each also the host's deadline

        static readonly string[] CheckHealthArgs = { "feature", "verbose" };
        static readonly string[] CheckFlexArgs = { "parameters", "ranges", "max_cases" };
        static readonly string[] CheckCompareArgs = { "path", "transform", "tolerance", "body" };
        static readonly string[] CheckInterfereArgs = { "path", "transform", "tolerance", "body" };
        static readonly string[] CheckBendsArgs = { "die_v", "rating_t", "rating_len" };
        static readonly string[] CheckClearanceArgs = { "min_mm" };

        static partial void Register_Check(List<Tool> l)
        {
            Tool t = new Tool(); t.Name = "sw_check";
            t.Description =
                "Checks the active part or assembly. action: health, flex, compare, interference, clearance or bends. " +
                "health: read-only, allowed on any part (the user's own too). Applies the modeling rules to every sketch, feature, dimension and equation and lists one line per finding, " +
                "each naming the sketch, feature or dimension and the fix. ERROR: sketch under defined with no waiver (R1), Fixed relation with no waiver (R2), over-defined, unsolvable, dangling or broken relations (R3), " +
                "references to another document (R5), automatic dimensions named auto_N (R17), rebuild errors, equations that name something that no longer exists. " +
                "NOTE: waived R1 or R2, a profile that does not suit its feature (R4), default dimension names D1, RD1 (R6), one size typed twice or equal to a parameter but not bound (R7), more than 25 segments in a sketch (R9), " +
                "sketch fillets and three or more equal circles not tied together (R10), default feature names (R14), a dimension to a tangent point (R19), a centred profile located from one side (R20), " +
                "dimension names that do not say what they control (R22), values with more than 3 decimals (2 for degrees) and no parameter (R23), rebuild warnings. " +
                "INFO: driven dimensions (R12), references to geometry of the same part (R5), suppressed features, rough sketches (R24), reference bodies (R25), a body count other than 1, more than one configuration. " +
                "The last line is HEALTH: clean (n notes, m info) when there is no ERROR, else HEALTH: n errors. feature: only findings on sketches, features and dimensions whose name contains this text " +
                "(findings on the whole part stay); verbose: also list what was checked and which rules are not checked. " +
                "On an assembly, health applies the library's assembly rules (SwLib.AsmRead.Problems, lib/AsmRead.cs: how each component is placed and mated) in the same ERROR / NOTE line format, " +
                "after a first line with the component and mate counts, and ends with the same HEALTH line; feature then keeps findings whose subject contains the text. The parts' own rules run on each part: open it and run health there. " +
                "flex: sets each parameter to the ends of a range (given, or x0.8/x1.25 lengths, +-10 % angles, +-1 counts), rebuilding after each, reports what breaks and puts the part back; parts this server created only. " +
                "parameters: the names to flex (default every plain parameter that drives something; expressions are skipped and listed); ranges: name -> [low, high] in the unit the parameter is written in (mm; inches for a value written in inches such as 0.25in; degrees; a count); max_cases: default 40. " +
                "It reports FLEX: n of m cases rebuild cleanly. A case also fails when a feature no longer makes any face, a sketch gains dangling relations, or (in a part with a mirror) " +
                "the part is no longer symmetric about a standard plane it was symmetric about. " +
                "suppress: the robustness test: each detail feature (not the core: Ft.Core names it, else the first body feature and shells), fillet, chamfer and pattern is suppressed alone " +
                "from the start state, the part rebuilt and put back; a feature that takes another with it (other than its own fillets), leaves a rebuild error, or (a fillet or chamfer) " +
                "has a child that is not a fillet or chamfer FAILS. Parts this server created only; checkpoint first. It ends with SUPPRESS: all n clean or SUPPRESS: n of m ... . " +
                "compare: the active part's solid body against a STEP file, a boolean difference both ways on temporary bodies (the part is left as it was and the imported document is closed); " +
                "MATCH when each way is at most tolerance mm3 (default 0.01). path: full path of a .step or .stp file; transform: 16 numbers, a 4x4 matrix row by row with the translation in mm as the 4th, 8th and 12th numbers, " +
                "applied to the STEP bodies (default identity); body: only STEP bodies whose name contains this text. Needs the in-process host (sw_session load_host). " +
                "interference on an assembly (the active document, no path): SOLIDWORKS' interference detection on every pair of its components where the assembly places them, coincident faces not counted (touching is not interference), " +
                "hidden components and the parts inside sub-assemblies counted (the assembly's own Interference Detection settings are put back afterwards); at most " + InterfereMaxComponents + " components (a larger assembly is refused: the detection cannot be stopped once started); " +
                "each interfering pair as 'Base plate / Pin: 71.2 mm3, overlap centre (x, y, z) mm' (the centre when SOLIDWORKS gives the overlap as a body), then INTERFERENCE: none (n components) or INTERFERENCE: n pairs, V mm3; " +
                "tolerance: an overlap of at most that many mm3 is not counted (default 0.01). Nothing is changed or saved. " +
                "interference with path: whether the active part overlaps another part placed beside it, on temporary bodies (neither part is changed). path: the other part, a .SLDPRT (opened read-only and closed again, or read as it is when open) or a STEP file (a STEP of an assembly brings every component as placed); " +
                "transform: as for compare, moves the other part into the active part's frame; body: only its bodies whose name contains this text; tolerance: the overlap in mm3 that still counts as none (default 0.01). " +
                "It prints each overlapping piece with its box and volume and ends with INTERFERENCE: none or INTERFERENCE: n pieces, V mm3; when no bounding boxes overlap, their gap as a lower bound on the clearance. " +
                "With path it is one pair placed by a matrix (no mates, no components) and needs the in-process host; an assembly is checked with the assembly active and no path. " +
                "clearance (assemblies): the smallest distance between each pair of components (IMeasure on the two selected), at most 30 components (the rest are named and not measured); " +
                "min_mm (default 0.3, the printed-fit rule): every pair closer than that and not touching is listed with its distance; touching (0 mm: a mate face to face, or an overlap, which interference tells apart) is counted, not listed. " +
                "It ends with CLEARANCE: all pairs >= min_mm mm or touching (n pairs), or CLEARANCE: n pairs under min_mm mm and not touching (m pairs measured). The selection is cleared afterwards; nothing is changed. " +
                "bends: the press-brake check of a sheet-metal part, per bend: air-bend force by the rule of thumb 575 t^2 / V tons per foot (mild steel) over the bend line against the brake's rating, the die's natural inside radius (0.16 V) against the bend radius, and the minimum flange (0.7 V); " +
                "die_v (V opening, in), rating_t (tons) and rating_len (in) give the die and the brake; without them it prints tooling unknown. The part is flattened, read and folded again. " +
                "timeout_s defaults: health 120, flex 300, compare " + (CompareTimeoutMs / 1000) + ", interference " + (InterfereTimeoutMs / 1000) + ", clearance " + (CheckClearanceTimeoutMs / 1000) + ", bends 120.";
            t.SchemaJson = Q("{'type':'object','properties':{" +
                "'action':{'type':'string','enum':['health','flex','suppress','compare','interference','clearance','bends'],'description':'which check to run'}," +
                "'feature':{'type':'string','description':'health: only findings on sketches, features and dimensions whose name contains this text'}," +
                "'verbose':{'type':'boolean','description':'health: also list what was checked'}," +
                "'parameters':{'type':'array','items':{'type':'string'},'description':'flex: parameter names (default: every plain parameter that drives something)'}," +
                "'ranges':{'type':'object','description':'flex: name -> [low, high] in the unit the parameter is written in (mm, inches for a value written in inches, deg, count)'}," +
                "'max_cases':{'type':'integer','description':'flex: default 40'}," +
                "'path':{'type':'string','description':'compare: full path of a STEP file (.step or .stp); interference: the other part, a .SLDPRT or a STEP file (leave out on an assembly: its components are checked)'}," +
                "'transform':{'type':'array','description':'compare and interference: 16 numbers, a 4x4 matrix row by row, translation in mm as numbers 4, 8 and 12, applied to the STEP bodies or the other part (default identity)'}," +
                "'tolerance':{'type':'number','description':'compare: mm3 allowed each way; interference: overlap in mm3 that counts as none (per piece, or per pair on an assembly); default 0.01'}," +
                "'min_mm':{'type':'number','description':'clearance: pairs of components closer than this (mm) and not touching are listed; default 0.3'}," +
                "'body':{'type':'string','description':'compare and interference: only bodies of the other file whose name contains this text'}," +
                "'die_v':{'type':'number','description':'bends: the die V opening in inches'}," +
                "'rating_t':{'type':'number','description':'bends: the brake rating in tons'}," +
                "'rating_len':{'type':'number','description':'bends: the length in inches the rating is over'}" +
                "},'required':['action']}");
            t.Run = delegate(Dictionary<string, object> a)
            {
                if (a == null) a = new Dictionary<string, object>();
                string action = A.S(a, "action", "").Trim().ToLowerInvariant();
                if (action != "health" && action != "flex" && action != "suppress" && action != "compare" && action != "interference" && action != "clearance" && action != "bends")
                    return ToolResult.Error("sw_check needs action: health, flex, suppress, compare, interference or bends" + (action == "" ? "" : ", not '" + A.S(a, "action", "") + "'") + ". Nothing was done. An assembly also takes clearance.");
                string misplaced = CheckMisplacedArgs(a, action); if (misplaced != null) return ToolResult.Error(misplaced);
                bool guarded = action != "compare" && action != "interference";
                int def = action == "flex" || action == "suppress" ? CheckFlexTimeoutMs : action == "compare" ? CompareTimeoutMs : action == "interference" ? InterfereTimeoutMs : action == "clearance" ? CheckClearanceTimeoutMs : CheckHealthTimeoutMs;
                return (ToolResult)Sw.Run("sw_check", TimeoutMs(a, def), delegate { return guarded ? Fast("sw_check " + action, delegate { return CheckAction(a, action); }) : CheckAction(a, action); });
            };
            l.Add(t);
        }

        static ToolResult CheckAction(Dictionary<string, object> a, string action)
        {
            switch (action)
            {
                case "health": return CheckHealth(a);
                case "flex": return CheckFlex(a);
                case "suppress": return CheckSuppress(a);
                case "compare": return CheckCompare(a);
                case "interference": return CheckInterfere(a);
                case "clearance": return CheckClearance(a);
                case "bends": return CheckBends(a);
            }
            return ToolResult.Error("sw_check needs action: health, flex, suppress, compare, interference, clearance or bends. Nothing was done.");
        }

        // N5: the press-brake check (the library's Sm.Brake)
        static ToolResult CheckBends(Dictionary<string, object> a)
        {
            IModelDoc2 doc = Sw.RequireDoc();
            if (doc.GetType() != 1) return ToolResult.Error("sw_check bends works on a sheet-metal part; the active document '" + doc.GetTitle() + "' is not a part. Nothing was done.");
            double v = A.D(a, "die_v", 0), rt = A.D(a, "rating_t", 0), rl = A.D(a, "rating_len", 0);
            StringBuilder o = new StringBuilder(); int over;
            try { over = WithLib(doc, o, delegate { return SwLib.Sm.Brake(v, rt, rl); }); }
            catch (SwLib.__ScriptFail e) { return ToolResult.Error("sw_check bends: " + e.Message + (o.Length > 0 ? "\n" + o.ToString().TrimEnd() : "")); }
            ToolResult r = new ToolResult().Text(o.ToString().TrimEnd()); r.IsError = over > 0; return r;
        }

        // Arguments of other actions only: "sw_check health does not take path (compare or interference)".
        static string CheckMisplacedArgs(Dictionary<string, object> a, string action)
        {
            List<string> bad = new List<string>();
            string[] names = { "health", "flex", "suppress", "compare", "interference", "clearance", "bends" };
            string[][] lists = { CheckHealthArgs, CheckFlexArgs, new string[0], CheckCompareArgs, CheckInterfereArgs, CheckClearanceArgs, CheckBendsArgs };
            foreach (string k in a.Keys)
            {
                List<string> owners = new List<string>();
                for (int i = 0; i < names.Length; i++) if (Array.IndexOf(lists[i], k) >= 0) owners.Add(names[i]);
                if (owners.Count > 0 && !owners.Contains(action)) bad.Add(k + " (" + string.Join(" or ", owners.ToArray()) + ")");
            }
            return bad.Count == 0 ? null : "sw_check " + action + " does not take " + string.Join(", ", bad.ToArray()) + ", so nothing was done.";
        }
    }
}
