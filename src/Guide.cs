// sw_guide (docs/DESIGN.md H1): how to work with this server, one topic per call. Phase 3 brings the tool forward with iterate (4.10,
// K1 to K3), adopt (A9, D7, D8, D9, M6, M7, R24) and outline (D4), plus modeling-rules (section 5 and 5.1), which Tools.Instructions
// and the adopt procedure point to. Phase 4 replaces the texts with docs/guide/*.md, embedded, and adds sketch, parameters, features,
// pick, checks, api-quirks and recipes. The tool reads no model: it is not run through Sw.Run, so it answers while a call is pending
// and while a sketch is open in SOLIDWORKS (4.11). The texts are ASCII; {dia} becomes the diameter sign when served, {projects} the
// project folder's root from the host settings (project_root), so an example path stays a full path (lint_paths refuses a literal
// installation folder here). C# 5.
// Phase 7 (2026-12-12): sketch, parameters, features, pick, checks, api-quirks and recipes are files, docs/guide/<topic>.md, embedded by
// build.ps1 as resources Guide.<topic>.md; the five topics above stay in this file. Phase 10 (X, 2026-12-12) adds assemblies, a file
// too (docs/guide/assemblies.md), last in the list so the order earlier topics are listed in does not change.
using System;
using System.Collections.Generic;

namespace SwMcp
{
    public static partial class Tools
    {
        static readonly string[] GuideTopicNames = { "iterate", "adopt", "outline", "modeling-rules", "sheet-metal", "sketch", "parameters", "features", "pick", "checks", "api-quirks", "recipes", "assemblies", "cabinets", "fasteners", "vendor-parts" };

        static partial void Register_Guide(List<Tool> l)
        {
            Tool t = new Tool(); t.Name = "sw_guide";
            t.Description = "How to work with this server, by topic; reads no model and answers even while SOLIDWORKS is busy. " +
                "topic: iterate (change a part that is already built: find the dimension in the outline, the one-call changes, checkpoints and restore, when to run sw_check), " +
                "adopt (take over a sketch the user drew: read it, state the reading, heal, trace, define, keep the user's), " +
                "outline (read sw_inspect outline: parameters and features with the model axis each dimension runs along, so 'taller' finds its dimension), " +
                "modeling-rules (the rules every part follows and how the assistant defines a sketch), " +
                "sheet-metal (plate parts for the plasma table and the press brake: parameters, base flange, flanges, bends, the flat DXF and the bend list), " +
                "sketch (Sk: beginning a sketch, drawing at final size, relations, named dimensions, closing fully defined), parameters (Par: global variables, notes, binding, one-call changes, inch values), " +
                "features (Ft: extrude, revolve, cut, fillet, chamfer, patterns, mirror, Hole Wizard, shell, editing, deleting, folders, notes), pick (Pick: faces, edges and vertices by position and direction), " +
                "checks (sw_check health, flex, compare, interference, clearance and bends; Expect in scripts; when to run which), api-quirks (SOLIDWORKS API facts a script trips over, with the probe that found each), " +
                "recipes (a complete bracket build script and short worked examples), " +
                "assemblies (inserting parts, mating to datums, the placement check, interference and clearance, the shared equation file, delivery by Pack and Go), cabinets (one master part with a body per panel, Cab.Panel, 32 mm line boring and hinge cups, the cut list, panel DXF layers, the assembly saved from the bodies), " +
                "fasteners (hole kinds by screw size: Ft.Clear, Ft.Csk, Ft.Tap, Ft.Insert; the fastener wizard Fast.Holes, Fast.Plan, Fast.Place; the tables behind them), " +
                "vendor-parts (purchased parts by part number from the vendor library folder: Asm.InsertVendor, Vendor.Info, mating a part with no named faces by Cyl and FlatAt). Without topic: the list.";
            t.SchemaJson = Q("{'type':'object','properties':{'topic':{'type':'string','enum':['iterate','adopt','outline','modeling-rules','sheet-metal','sketch','parameters','features','pick','checks','api-quirks','recipes','assemblies','cabinets','fasteners','vendor-parts'],'description':'the guide to read; leave out for the list'}}}");
            t.Run = GuideRun;
            l.Add(t);
        }

        static ToolResult GuideRun(Dictionary<string, object> a)
        {
            string want = A.S(a, "topic", "").Trim().ToLowerInvariant().Replace('_', '-').Replace(' ', '-');
            if (want == "") return new ToolResult().Text(GuideList);
            string text = null;
            if (want == "iterate") text = GuideIterate;
            else if (want == "adopt") text = GuideAdopt;
            else if (want == "outline") text = GuideOutline;
            else if (want == "modeling-rules" || want == "rules") text = GuideRules;
            else if (want == "sheet-metal" || want == "sheetmetal") text = GuideSheetMetal;
            else if (want == "quirks") text = GuideFile("api-quirks");
            else if (want == "recipe") text = GuideFile("recipes");
            else text = GuideFile(want);
            if (text == null && Array.IndexOf(GuideTopicNames, want == "quirks" ? "api-quirks" : want == "recipe" ? "recipes" : want) >= 0)
                return ToolResult.Error("sw_guide topic '" + want + "' is not embedded in this build of sw-mcp.exe (docs\\guide was missing when it was built): rebuild with build.ps1 from the whole source folder. Nothing else was done.");
            if (text == null)
                return ToolResult.Error("sw_guide has no topic '" + A.S(a, "topic", "") + "'. Topics: " + string.Join(", ", GuideTopicNames) + ". Nothing else was done.");
            return new ToolResult().Text(text.Replace("{dia}", ((char)0xD8).ToString()).Replace("{projects}", HostConfig.ProjectRoot).Replace("\r\n", "\n").Trim());
        }

        // A topic written as a file, docs/guide/<topic>.md, embedded by build.ps1 as the resource Guide.<topic>.md; null when there is
        // none. Only names from GuideTopicNames are looked up.
        static string GuideFile(string topic)
        {
            if (Array.IndexOf(GuideTopicNames, topic) < 0) return null;
            System.Reflection.Assembly asm = System.Reflection.Assembly.GetExecutingAssembly();
            using (System.IO.Stream s = asm.GetManifestResourceStream("Guide." + topic + ".md"))
            {
                if (s == null) return null;
                using (System.IO.StreamReader r = new System.IO.StreamReader(s, System.Text.Encoding.UTF8)) return r.ReadToEnd();
            }
        }

        const string GuideList =
            "sw_guide topics (sw_guide {\"topic\": \"<name>\"}):\n" +
            "  iterate         change a part that is already built, in place: find the dimension, the one-call changes, checkpoints, restore, checks\n" +
            "  adopt           take over a sketch the user drew in SOLIDWORKS: read it, state the reading, heal, trace, define, keep the user's\n" +
            "  outline         read sw_inspect outline: parameters, features, the axis tags, finding the dimension a request means\n" +
            "  modeling-rules  the rules every part follows (R1 to R34) and how the assistant defines a sketch (the intent procedure)\n" +
            "  sheet-metal     plate parts for the plasma table and the press brake: sm_t / sm_r / sm_k, flanges, bends, flat DXF, bend list\n" +
            "  sketch          Sk: begin on a plane or face, draw at final size, relations, named dimensions, close fully defined\n" +
            "  parameters      Par: global variables with notes, binding dimensions, expressions, one-call changes, inch values\n" +
            "  features        Ft: extrude, revolve, cut, fillet, chamfer, patterns, mirror, holes, shell, edit, delete, folders, notes\n" +
            "  pick            Pick: faces, edges and vertices by position and direction, and when a pick goes stale\n" +
            "  checks          sw_check health, flex, compare, interference, clearance and bends; Expect in scripts; which to run when\n" +
            "  api-quirks      SOLIDWORKS API facts a script trips over: units, casts, selection marks, silent failures, C# 5\n" +
            "  recipes         a complete bracket build script, then short worked examples\n" +
            "  assemblies      inserting parts, mating to datums, the placement check, interference and clearance, the shared equation file, delivery\n" +
            "  cabinets        one master part with a body per panel, 32 mm boring, the cut list, panel DXF layers, the assembly\n" +
            "  fasteners       holes by screw size (Ft.Clear, Ft.Csk, Ft.Tap, Ft.Insert), the fastener wizard (Fast.Holes, Fast.Plan, Fast.Place), the tables\n" +
            "  vendor-parts    purchased parts by part number: the vendor library folder, Asm.InsertVendor, Vendor.Info, mating by Cyl and FlatAt";

        const string GuideSheetMetal = @"
sw_guide sheet-metal: plate parts for the plasma table and the press brake

1. Parameters first (R27). One thickness, one bend radius and one K-factor per part, as parameters with a note:
   Sm.SetIn(""sm_t"", 0.25, ""plate"") writes ""sm_t"" = 0.25in (always a plain decimal: ""1/4in"" reads 0.00984 mm on this seat).
   Then sm_r (usually the expression ""sm_t"") and sm_k (0.44 for air-bent mild steel) with a note that says placeholder until a
   test bend on the brake sets them; every bend line prints ""(placeholder)"" while they are.
2. The base flange. Sketch the profile the way the drawing dimensions it (outside or inside), fully defined, then
   Ft.BaseFlange(""Plate"", ""Plate profile"") for a closed profile (a flat plate), or with depth (a number, a parameter, Ft.MidPlane)
   for an open profile (a formed channel or angle). Thickness, radius and K are pushed from the parameters into the Sheet-Metal
   feature; the tree names become 'Sheet metal' and 'Flat pattern'.
3. Flanges. Ft.EdgeFlange(""Right flange"", Pick.EdgeAt(x, y, z), ""flange_h"") on one rim edge of the sheet: the length is measured
   from the outer virtual sharp (Ft.InnerSharp for the face the edge is on), 90 deg by default, material inside by default
   (Ft.MaterialOutside, Ft.BendOutside, Ft.BendCentreline). Its height dimension is flange_len@<name> profile, linked to the length
   minus sm_t. A bottom-face edge makes a down flange. Ft.EditFlange(name, length, angle, position) changes one.
4. Bends. Draw one line edge to edge on the face, located from a datum edge with a named dimension, fully defined; then
   Ft.SketchedBend(""Bend 1"", face, ""Bend 1 line"", ""bend1_a"", fixedFace: new double[] { x, y, z }). The fixed side is a point
   on the face that stays put. A bend made after a cut works (the fixed face is selected too).
5. A radius of its own only with a reason: radius: 3, radiusWhy: ""..."" (R27 refuses it otherwise).
6. After changing sm_t, sm_r or sm_k: Sm.Sync() writes them into the base flange and every bend, and rebuilds twice so linked
   flange heights follow. Sm.Check() runs R27 (values match the parameters) and R26 (holes near bend lines, holes under 1.5 t to drill).
7. The bend list: sw_inspect {""sections"": [""bends""]} or Sm.Bends(): one line per bend in fold order, named by its feature, with the
   angle, direction (up or down as the flat is seen, the same as the DXF layers), inside radius, K, bend allowance and deduction, and
   the distances from the bend line to the outer edges for the backgauge. The part is flattened and folded again.
   sw_export {""path"": ""{projects}<project>\plasma\part_bends.csv"", ""table"": ""bends""} writes it as CSV.
8. The flat DXF: sw_export {""path"": ""{projects}<project>\plasma\part.dxf"", ""dxf_mode"": ""flat_pattern"", ""units"": ""mm"" or ""in""}. Bend lines go on
   BEND_UP and BEND_DOWN, outline and holes on CUT; the extents are checked against the flat. The SOLIDWORKS Maker watermark (two
   MTEXT lines outside the outline) is reported, never stripped: the licence is for personal use.
";

        const string GuideIterate = @"
sw_guide iterate: change a part that is already built

After the first build the SOLIDWORKS file is the master. Every later change is an edit of the part that is open: never run the build
script again and never build a new part, so feature ids, the user's own edits and the checkpoints stay valid. The build script stays in
the project folder as the record of the first version only. After delivery (sw_session deliver) the delivered file is the master.

1. Find what to change: sw_inspect {""sections"": [""outline""]} (sw_guide outline explains it). Parameters come first, each with the
   dimensions it drives and the model axis it runs along, then one line per feature with its sketch's dimensions:
     leg_b = 40 mm -> leg_b@L profile [Y]
   ""Taller"" is the dimension tagged with the up axis (the header says up = +Y); ""wider"" and ""deeper"" are the other two axes.
   feature: ""<name>"" expands one feature; names match loosely (rib_left finds 'Rib left'). With a face or edge selected in
   SOLIDWORKS, sw_inspect {""sections"": [""selection""]} prints its feature's outline line.
2. Change it with the smallest call that does it, in this order:
   a. A parameter: sw_parameters {""action"": ""set"", ""name"": ""leg_b"", ""value"": 55}. Every dimension it drives follows. A
      dimension bound to a parameter is changed only this way (sw_set_dimensions refuses it unless follow_link is true).
   b. A dimension no parameter drives: sw_set_dimensions {""values"": {""rib_h"": 32}}. The bare purpose name works when exactly one
      dimension in the part has it; a global variable of that name wins, and the answer says so; when several dimensions have it the
      call is refused and lists their full names (rib_h@Rib left profile, ...): pass one of those.
   c. What a value cannot change (an end condition, a direction, a feature on or off): a short sw_exec script of a few lines, e.g.
        Par.Set(""hole_depth"", 3);
        Ft.Edit(""Hole"", end: Ft.Blind(""hole_depth""));
      Ft.Suppress, Ft.Unsuppress, Ft.Delete, Par.Rename and Par.Delete work the same way. sw_exec saves the document before a script
      that edits existing features and, if the script fails, reopens the saved file (the result says RESTORED FROM).
   d. A sketch edit (Sk.Edit) only when the shape itself changes. Prefer a value change: each dimension or relation a script adds
      costs over a second inside SOLIDWORKS, a parameter change a fraction of that.
   e. New shape (a rib, a pocket): one new feature at the end of the tree, built with the library as in the first build.
   Never regenerate a feature to change it (delete and make again): its id, its children's references and the user's edits go with it.
3. Read the result. Every editing call (sw_parameters set, sw_set_dimensions, sw_exec, sw_session restore) takes a checkpoint first
   (checkpoint: false skips it) and answers in at most 30 lines: rebuild problems (new ones first); the checkpoint it took
   (""Checkpoint 4 (before sw_parameters); sw_session restore name 4 goes back to it.""); ""Changed:"" lines (dimensions and
   parameters old -> new, features added, removed, renamed, redefined or suppressed, sketch status); the volume, area and box change;
   and one image (render: false for none): of the changed area, or after sw_exec of the whole part in the iso view (render:
   ""changed"" zooms to the change). A size change whose volume did not move, or moved by the wrong amount, usually means the wrong
   dimension, or a pattern instance that fell off the part: look before going on.
4. Undo: sw_session {""action"": ""restore""} goes back to the latest checkpoint; name: a checkpoint's number or label for an older one;
   sw_session {""action"": ""checkpoints""} lists them (the last 20 per part are kept). A restore checkpoints the current state first,
   so another restore undoes it. It refuses while a sketch or PropertyManager page is open in SOLIDWORKS, and when the user changed the
   part in SOLIDWORKS since this server's last call: the user's work is not thrown away unless they asked (discard_user_changes: true).
   SOLIDWORKS' own undo (sw_session undo) is not the way back: after API edits it stepped back several edits at once and removed
   equations.
5. Checks are not part of an edit. Run sw_check {""action"": ""health""} after the first build, after a change to sketches or
   features, and when the user asks; sw_check {""action"": ""flex""} after the first build and after a change to what the parameters
   drive (a new feature, a re-profiled sketch). A value change inside the flexed ranges needs neither.
6. The user's changes: a result that starts with ""CHANGED IN SOLIDWORKS SINCE"" means the user edited the part. Build on the user's
   version and never put it back; sw_changes {""action"": ""show""} lists everything with old and new values.
7. ""REFUSED: sketch '...' is open for editing in SOLIDWORKS"": the user is working in the part. Ask the user to exit the sketch (or close the
   PropertyManager page) and retry; nothing closes it for the user.
8. Saving and long scripts. Checkpoints are copies: the part itself stays unsaved after an edit (only a script that edits existing
   features saves it first). sw_session {""action"": ""save""} writes it; save: true on sw_exec saves a part this server created and
   saved once, after a script that ran cleanly (never the user's file; a part never saved needs sw_session save_as first).
   A failed script is undone as a whole: build a long part in several sw_exec calls, or pass keep_on_error: true to keep what ran
   and continue from there. A call that outlives its timeout_s (sw_exec: default 120, at most 600) goes on inside SOLIDWORKS; the
   answer says so, other calls answer busy until it ends, and sw_status {""wait_s"": 120} waits for it and shows its result.
9. Pictures and files for the user. sw_render also writes its pictures as PNG files, by default in the renders folder of the
   work folder (named after the part and the time). save_to puts them in a .png file or a folder in the work folder or the
   project folder, and the result gives each file's path. sw_session deliver puts a finished part in a project's own folder inside the project
   folder (never at its root), creates the folders it needs and names them.
   sw_check {""action"": ""interference""} checks a part against another one placed beside it (sw_guide checks).

On the bracket: ""upright 15 mm taller"" is sw_parameters set leg_b 55 (leg_b is the [Y] dimension); ""bigger inside fillet"" is
sw_parameters set fillet_r 5 (radius@Bend fillet is bound to fillet_r, so no Ft.Edit); ""three slots"" is slot_n 3 with slot_pitch
closed up from 20 to 10 in one two-line script, so the third slot stays on the 50 mm wide upright (the volume drops by one slot).
";

        const string GuideAdopt = @"
sw_guide adopt: take over a sketch the user drew

The user sketches roughly on the part (a rib outline, a cut-out; perhaps not closed, perhaps on a face) and says ""take it from there"". The
aim is one iteration: read it, say what it is, build it properly, keep the user's.

1. Find it. sw_inspect {""sections"": [""sketches""]} lists every sketch: a default name (Sketch5), ""not used"", UNDER DEFINED and open
   chains mark a rough one. A result that starts with ""CHANGED IN SOLIDWORKS SINCE ... new sketch 'Sketch5'"" names it too. If a call
   answers ""REFUSED: sketch 'Sketch5' is open for editing"", the user is still drawing: ask the user to exit the sketch first.
2. Read it, out of process; nothing in it changes:
     sw_inspect {""sections"": [""sketch""], ""feature"": ""Sketch5"", ""detail"": ""adopt""}
   gives the plane or face in model terms with a Pick call; every point also in model mm; the contours (closed loops, open chains
   and their ends, gaps such as ""gap 0.6 mm: P6.2 .. P1.1"", crossings, zero-length segments); the user's relations (H/V and coincident marked
   ""inferred while drawing?"") and the user's dimensions, whose values are intent; observations, each a prompt and never applied (lines nearly
   level or vertical, near-equal lengths, ends near a model edge with the Pick call for that edge, near-tangent joins, near-symmetry,
   values near a parameter); splines with their fit points; size and the features it overlaps.
     sw_render {""sketch"": ""Sketch5""}
   shows it normal to its plane with the part's outline, without opening it.
3. State the reading in one or two lines before any script: what the shape is; what stays level, centred or tangent; which datum it
   hangs from; which features it will make; every healing move over 0.5 mm. For example: ""A rib on the Front Plane: a triangle from the
   base leg's top to the upright, inner corner on the bend; I'll close the 0.6 mm gap, make the 1.2 deg line level and move the end
   that stops 0.4 mm short onto the upright's top edge, then extrude it mid-plane 4 mm as 'Rib'.""
4. Build at once or ask. Build at once, on the automatic checkpoint, when the result is one new feature or a new profile. State
   the reading and wait for the user's OK when it would change or delete existing features, when the feature belongs before existing ones in
   the tree (a rib under a fillet: Ft.RollTo), or when the topology is unclear (open or closed, which side is material).
5. The adopt script: one sw_exec call in the in-process host, every sketch it opens closed in it. In outline:
     RoughSketch r = Rough.Read(""Sketch5"")
                                the user's sketch as data: r.Plane (for Sk.Begin), r.Contours (the user's segment ids, Closed), r.Notes
     r.Healed(snap: 0.5)        gaps closed at their midpoint, ends within 0.5 mm moved onto the edge or vertex they are near,
                                zero-length and duplicate segments dropped; every point moved over 0.05 mm is listed. The user's sketch is
                                not touched; the script chooses what to use.
     SkSketch s = Sk.Begin(r.Plane, ""Rib profile"").For(Sk.Use.Boss); RoughMap m = s.Trace(contour);
                                the user's contour redrawn at true size as lines and arcs with shared ends and no other relation (splines
                                become lines and tangent arcs, listed); m.Line(""L3.1""), m.Arc(""A4.1""), m.Point(""P6.2"") give the
                                new handle for the user's id, so relations and dimensions are written against what the user drew.
     then define it by the intent procedure (sw_guide modeling-rules): relations for what is level, equal, tangent or centred; ties
     to the origin and base planes (to a model edge only where its feature is an early, stable one); named dimensions with design
     values bound to parameters; Close() fully defined.
     one feature: a new boss, cut or rib-like extrude at the end of the tree; or a silhouette cut (the outline and a bounding
     rectangle, cut through all both ways); or, only when the user asks, a re-profile of an existing feature's sketch (Sk.Edit).
     Rough.Keep(""Sketch5"", ""rib"")
                                keeps the user's sketch exactly as drawn: renamed 'Rough rib', hidden, moved into the 'Rough sketches'
                                folder and recorded in custom property swmcp_rough:Rough rib. It refuses a sketch a feature uses.
6. The user's sketch stays theirs (R24). The assistant draws a new sketch beside it and keeps the user's as drawn. No feature may use a kept rough sketch
   (every Ft creator refuses it), and sw_check health lists it as INFO only. Never done to the user's sketch: MergePoints, Repair Sketch,
   Close Sketch to Model, derived sketches, copy and paste, Convert Entities of the user's segments, automatic dimensions (R17).
7. On a file this server did not create, adopt in a copy (sw_session save_as with copy: true) and tell the user which file to open.
8. After: sw_render {""sketch"": [""Rough rib"", ""Rib profile""]} shows both; sw_check {""action"": ""health""} should be clean with
   the rough sketch as INFO; one sw_session restore brings back the rough-only state.
";

        const string GuideOutline = @"
sw_guide outline: read sw_inspect outline and find the dimension a request means

sw_inspect {""sections"": [""outline""]} reads the part out of process and changes nothing. It prints:
- a header: the part, the up axis (up = +Y: SOLIDWORKS-native, base sketches on the Top Plane; prints go through the 'Print'
  coordinate system with Z up), and the counts from the last sw_check health, or ""health not run"";
- the parameters, one line each, with value, what it drives and the axis:
    leg_b = 40 mm -> leg_b@L profile [Y]
- one line per feature in tree order, its sketch folded in: type, sketch and plane, end condition, and every dimension with name,
  value, parameter link and tag:
    Bracket [Extrusion] sketch 'L profile' on Front Plane; mid plane; depth@Bracket = 50 mm = ""width"" [Z]; leg_a = 60 mm = ""leg_a"" [X],
    base_t = 4 mm = ""thick"" [Y], upright_t = 4 mm = ""thick"" [X], leg_b = 40 mm = ""leg_b"" [Y]
- user folders (Reference, Rough sketches) as one line each with their count.

Tags. [X] [Y] [Z]: the model axis a linear dimension measures along (horizontal and vertical sketch dimensions through the sketch's
transform, aligned ones by their line, an extrude depth by the sketch normal, pattern spacing by its direction). [in plane]: an
aligned dimension that is oblique. [{dia}] diameter, [R] radius, [ang] angle, [n] count.
Marks: (new) a feature added in SOLIDWORKS since this server last looked; (default name) Sketch5, Boss-Extrude2 and the like;
(suppressed); rebuild errors are named on their feature.

Finding the dimension:
- ""taller"", ""higher"": the dimension tagged with the up axis; ""wider"", ""longer"", ""deeper"": the other two, as the part lies (the
  header and the bounding box say which is which); ""thicker"": the thickness parameter; ""bigger hole"": [{dia}]; ""rounder"" or ""bigger
  fillet"": [R]; ""more holes"", ""three slots"": [n] (and check the pattern still fits: the spacing may have to close up).
- Prefer the parameter line: change the parameter and every dimension it drives follows. A size no parameter drives is changed with
  sw_set_dimensions by its name.
- Two candidates with the same tag (an upright and a rib, both [Y]): take the one in the feature the user named, or ask, naming both.
- Every argument that takes a feature name matches loosely: case, spaces and underscores are folded, so rib_left, Rib Left and rib left
  all find 'Rib left'; when two features match, the call is refused and names both.
- feature: ""bracket"" expands one feature to its full line plus its sketch's entity block (as sw_inspect sketch prints it).
- The user selected something in SOLIDWORKS: sw_inspect {""sections"": [""selection""]}; a selected face or edge prints its feature's outline
  line, so ""make this taller"" names the dimension.
- Other sections: sketches (one line per sketch: plane, used by, status, contours, rough, hidden, OPEN FOR EDITING), features
  (each feature's full definition), parameters, dimensions, equations.
Then sw_guide iterate for the change itself.
";

        const string GuideRules = @"
sw_guide modeling-rules: what every part follows and how the assistant defines a sketch

The library enforces the hard rules (the script fails and says why); sw_check {""action"": ""health""} applies the same rules to an
existing part, the user's included, and classes each finding ERROR, NOTE or INFO.
R1  Every sketch is fully defined when it is closed, by relations and dimensions chosen by intent. Close lists each free degree of
    freedom (waiver allowUnderDefined: reason). Health: ERROR, waived NOTE.
R2  No Fixed relations: location comes from the origin, a reference plane or existing geometry (waiver allowFix: reason).
R3  No over-defined, unsolvable, dangling or broken relations.
R4  The profile suits its feature (closed for a boss or pocket; a cut accepts open profiles).
R5  No references to other documents; references to the same part are listed.
R6  Every driving dimension has a purpose name, never D1 or RD1.
R7  A size that appears twice is expressed once: Equal, symmetry or one shared parameter.
R8  Symmetric shapes are built symmetric about the origin or a centerline (CenterRect, Symmetric).
R9  One purpose per sketch; more than 25 segments gets a note.
R10 Rounds, chamfers and repeated holes are features, not sketch fillets or copied circles.
R11 Dimension to functional datums (the mating face, the centre line), not in chains.
R12 Driven (reference) dimensions are allowed, listed, and never count toward definition.
R13 Dimension text sits outside the profile and does not overlap (the library places it).
R14 Features and sketches have purpose names, never Sketch3 or Boss-Extrude2.
R15 End conditions state intent: Through All for anything that must go through; Up To Surface or Offset From Surface for flush with, or a
    set distance from, a core face (Ft.UpToFace, Ft.OffsetFromFace); Mid Plane for a symmetric boss; Blind only for a depth of its own;
    never Up To Next (it follows whatever face happens to come next).
R16 Sketch on the plane or face where the feature starts; an offset plane has a named offset.
R17 Nothing comes from automatic dimensioning (FullyDefineSketch, AutoDimension, auto_N names). No waiver.
R18 Locations are baseline from a datum, not three or more in a row; a material thickness is its own dimension.
R19 No dimension to a tangent point (an arc end where it meets another segment): it moves when the radius changes.
R20 A profile centred on an origin axis is held centred (Midpoint, Symmetric, CenterRect on the origin).
R21 Dimensions go to geometry, or to helpers with a meaning (slot axis, symmetry axis, bolt circle, pattern frame).
R22 A dimension name says what it controls: not d1, w or tmp; not _r on a diameter or _d on a radius.
R23 Values are design values: more than 3 decimals (mm) or 2 (degrees) means derived: dimension the size that was designed instead
    (or bind it when it is a shared parameter's value). A sketch dimension driven by an equation of two or more parameters is derived
    too: health NOTE, unless the user asked for the equation.
R24 A rough sketch the user drew and the assistant adopted is kept exactly as drawn: 'Rough <purpose>', hidden, in 'Rough sketches', never
    used by a feature (sw_guide adopt). Health: INFO.
R25 A reference body (a scan, another maker's STEP) is kept apart: 'Reference' folder, hidden, out of volume, mass, box and exports.
R26 and R27 (sheet metal: made as cut and bent; thickness, bend radius and K-factor from sm_t, sm_r, sm_k) come with the sheet-metal
    library. R28 (mates to datums) is in sw_guide assemblies; R29 is about the published server, not a part.
R30 Nothing is built on a fillet, chamfer or pattern or mirror copy: no sketch on its face, no relation, dimension or end condition to its
    edges; a change to the radius or count removes or renumbers them, and a relation can silently move to another piece.
    Fillets on fillets and copies of copies are the normal chains. Health: ERROR.
R31 Details tie to the core (the first body feature, shells, and what Ft.Core names), so each can be suppressed or deleted without another
    failing. A detail built on a detail: NOTE; sw_check suppress shows what goes with each.
R32 No accidental alignment: a sketch point on a vertex or edge of the core is tied there by a relation, not put there by numbers.
    Health: NOTE.
R33 A Blind depth equal to the distance to a core face is meant to reach it: Up To Surface, Offset From Surface or Through All. Health: NOTE.
R34 Mates go to component planes, origins, axes or core faces, never a fillet, chamfer or pattern-copy face: Asm refuses; health ERROR A4.
Also ERROR in health: rebuild errors, broken equations. INFO: suppressed features, body count, configurations.
The verdict line is HEALTH: clean (n notes, m info), or HEALTH: n errors.

How the assistant defines a sketch (the intent procedure). Design intent is how the model behaves when a dimension changes: every relation and
every driving dimension answers ""if something changes, what must stay true?"". Always zero, level, square, the same, smooth or centred
is a relation; a value someone chooses, makes or inspects is a dimension, measured from the datum the function makes it relative to and
named for its purpose.
0. Settle the layout before building here. While what goes where is still being decided, a dimensioned diagram or a quick code
   model answers it in seconds; a model built to these rules ties every detail to its core and is costly to rearrange. Build in
   SOLIDWORKS once the layout is agreed, from its parameter table, and change the model in place from then on.
1. Intent table first, in a comment at the top of the script: the datums, the few shared parameters (15), the facts that are always
   true, and for each feature the reference it is located from.
2. Order: geometry at true size, then the intent relations, then the ties to datums, then dimensions, then Close.
3. Count degrees of freedom before dimensioning (point 2, line 4, circle 3, arc 5; a shared end removes 2; H/V, tangent, equal,
   parallel, perpendicular, point on a curve remove 1; coincident, midpoint, concentric, collinear, symmetric remove 2). The planned
   dimensions equal what is left. More: one is derived. Fewer: an intent fact is missing; never fill the gap with ""some dimension"".
4. Change test for every size and location: if the governing size changes, where must this go? Centred: Midpoint or Symmetric. A
   fixed distance from an edge: a dimension to that edge. Spacing: centre to centre. Level: Horizontal.
5. Zero and 90 deg are relations, never dimensions. ""The same by intent"" is expressed once; ""the same by coincidence"" stays two
   values. Tangency is a relation wherever a curve blends into its neighbour. No accidental alignments, no Fixed relations.
6. The reference rule. The first feature goes on the origin and the standard planes, the origin on a symmetry plane when the part has
   one (a part that mounts on faces with its mounting corner there, a turned part's axis on a base-plane intersection). Every later
   feature is tied by relations to what it must follow, the way a person sketches: lines start on edges, vertices and midpoints of the
   geometry they belong to (Coincident, Collinear, Midpoint, Equal, Horizontal or Vertical to a vertex, AtIntersection, Tangent, each
   with s.Ref(edge or vertex); sw_guide sketch). A dimension to a plane only for a position fixed in space by design. Targets, most
   stable first: origin and standard planes; earlier sketch entities; planes made from core faces; core faces; core edges and vertices.
   Never fillet, chamfer, pattern-copy or detail geometry (R30, R31). Convert Entities only for the whole outline of a core face.
7. Baseline for locations: each feature's location from the same datum; a chain only inside a functional group (a pattern's pitch).
   A thickness is its own dimension: a wall, rail, rib, lip or step is dimensioned across the material, never left as the difference
   of two dimensions from a common edge, unless the function holds the far face from that datum (say so in the intent table).
8. Dimension what is specified, made and inspected: holes by diameter, rounds by radius, a hex across flats, a slot centre to centre
   and its width. Never to an arc's tangent point or a virtual sharp.
9. Rounds and chamfers are features unless the radius is the profile's shape (slot ends). Angles only when the angle is the design
   value; orientation is a relation.
10. Sketch plane and snaps. When a feature need not start on a face, sketch on a standard plane and snap to the core's edges projected
    onto it: a relation to an edge off the plane acts on its projection, and a standard plane never moves or splits. A
    point on a model edge slides along the edge's infinite line (an arc: its full circle), so it needs a second constraint. Midpoint of
    a model edge only on an edge nothing before the sketch can split: a split moves the point to the middle of one piece with no error
    and no dangling relation (P97); for ""centred on the part"" use Symmetric about a plane or the midpoint of a sketch line.
11. Construction geometry only for real datums (an axis, a symmetry line, a bolt circle, a pattern frame, a slot axis).
12. Names: snake_case, what it measures: hole_d, hole_pitch_x, slot_len_cc, hex_af, flange_d (suffixes _d _r _t _w _h _len _pitch
    _inset _af _ang _n).
13. When Close fails, read its ""Missing in"" list: each line is a decision the script did not state.
14. After the part builds: sw_check flex, then suppress, then health.
15. Parameters and equations are the exception. A dimension is a plain value in its sketch, changed there or with sw_set_dimensions.
    Make a parameter only when the user asks for one, or when one value is used in more than one place (a common wall, a fit, a
    screw size): then every use binds to it. No dimension is driven by an expression of others (""a"" + ""b"") unless the user asks:
    dimension the size that was designed, so nothing needs deriving.
15. Feature order: reference geometry; the core (base, main bosses, shell; a fillet that must keep an even wall goes before the shell,
    said in the intent table as the exception and named in Ft.Core); details, each tied to the core only; draft; patterns and mirrors; fillets and chamfers
    last, largest first, with nothing built on them (R30, R31; sw_check suppress tests it).
16. To change a sketch segment that later features use, draw its successor and s.Replace(old, new) (Replace Entity): their references
    move to the new segment. Delete and redraw breaks them (in a test, 5 of 8 relations dangled).
";
    }
}
