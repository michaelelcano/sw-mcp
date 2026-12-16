// Tool definitions: status, inspect, exec, set_dimensions, render, export, dialog, api_docs, session.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SwMcp
{
    public static partial class Tools
    {
        public const string Instructions =
            "Drives the SOLIDWORKS session running on this Windows machine. Work in small steps and trust only measured results: " +
            "1) sw_status to see what is open. 2) sw_inspect to read the feature tree, dimensions and bodies. " +
            "3) change the model with sw_parameters (named parameters, the usual way once a part is parametric), sw_set_dimensions (existing dimensions) or sw_exec (C# against the SOLIDWORKS API; look up signatures with sw_api_docs, never guess them). " +
            "4) read the 'Measured change' block every mutating tool returns: an API call returning true does not mean the geometry changed. " +
            "After the first build, change the model in place (sw_parameters, sw_set_dimensions, short Sk.Edit or Ft.Edit scripts); never re-run the build script. Every edit checkpoints first; sw_session restore undoes one. " +
            "5) sw_render to look at the result. If a call reports a blocking dialog, answer it with sw_dialog. " +
            "API units are metres and radians; this server reports millimetres, degrees and grams. " +
            "Never save over a file the user already had (sw_session save refuses unless the user said so); save new work under a new name. " +
            "sw_exec and sw_set_dimensions refuse to change a document this server did not create: work on a copy. If a call reports SOLIDWORKS CRASHED, stop and tell the user; only the user restarts SOLIDWORKS. " +
            "sw_exec runs scripts inside SOLIDWORKS when sw_status reports the in-process host loaded (sw_session load_host); without it, scripts that sketch are refused. Open and close a sketch within one script. " +
            "Build new parts with the library in sw_exec: read sw_guide modeling-rules first, and start from sw_inspect outline when a part exists. " +
            // A9 (DESIGN wording; the 4.10 sentence is after item 4 above). Merged at integration from the rough and guide writers' patches.
            "When the user has drawn a sketch, read it with sw_inspect sketch detail adopt and sw_render sketch, state your reading in one or two lines, then adopt it (Rough.Read, s.Trace, Rough.Keep) on a checkpoint. " +
            "Adopt it in one sw_exec script; never edit, merge or build from the user's sketch itself. " +
            "A sketch or PropertyManager page open in SOLIDWORKS is the user's: until it is closed only " + UserEdit.AllowedText + " run, and every other tool refuses. sw_guide iterate, adopt and outline give the procedures.";

        static string Q(string s) { return s.Replace('\'', '"'); }
        static Tool T(string name, string desc, string schema, int timeoutMs, Func<Dictionary<string, object>, ToolResult> f) { return T(name, desc, schema, timeoutMs, f, true); }
        // guarded: run the whole call under CommandInProgress. sw_exec manages the flag itself (it pauses with the flag off first).
        static Tool T(string name, string desc, string schema, int timeoutMs, Func<Dictionary<string, object>, ToolResult> f, bool guarded)
        {
            Tool t = new Tool(); t.Name = name; t.Description = desc; t.SchemaJson = Q(schema);
            t.Run = delegate(Dictionary<string, object> a)
            {
                return (ToolResult)Sw.Run(name, TimeoutMs(a, timeoutMs), delegate { return guarded ? Fast(name, delegate { return f(a); }) : f(a); });
            };
            return t;
        }
        // The call's time limit: timeout_s (at most 600 s) or the tool's default.
        static int TimeoutMs(Dictionary<string, object> a, int def) { int s = A.I(a, "timeout_s", 0); return s > 0 ? Math.Min(600, s) * 1000 : def; }

        // CommandInProgress makes out-of-process API calls roughly 25x faster and was the workaround for out-of-process sketch
        // crashes reported on 2026 SP4. Balanced: on at the outermost call, off when it ends (Sw.GuardEnter / GuardExit).
        static ToolResult Fast(string name, Func<ToolResult> f)
        {
            Sw.GuardEnter(name);
            try { return f(); }
            finally { Sw.GuardExit(); }
        }

        public static List<Tool> All()
        {
            List<Tool> l = new List<Tool>();

            Tool status = new Tool(); status.Name = "sw_status";
            status.Description = "Start here. Reports whether SOLIDWORKS is running, its version, the open documents, a measured summary of the active one (bodies, volume, bounding box, rebuild problems, sketch status), any open dialog or active command, whether the in-process script host (SwMcpHost) is loaded, and the result of an earlier call that timed out. " +
                "A call that outlives its time limit is not stopped: it goes on inside SOLIDWORKS and its result is kept for the next sw_status. wait_s: wait up to that many seconds (600 at most) for such a call to end; the wait stops early when it ends or a dialog opens.";
            status.SchemaJson = Q("{'type':'object','properties':{'wait_s':{'type':'integer','description':'wait up to this many seconds (at most 600) for a call that outlived its time limit; default 0'}}}"); status.Run = Status; l.Add(status);

            l.Add(T("sw_inspect",
                "Read the active document. sections: any of summary, cutlist (a multibody panel part: one row per group of identical bodies, L x W x T, material, grain, banding, holes), bends (sheet metal: one line per bend in fold order with its feature, angle, direction as the flat is seen, inside radius, K, bend allowance and deduction, and the distances to the outer edges for the backgauge; the part is flattened, read and folded again), features (tree in order: each feature's sketch and plane, end condition and direction, and its own dimensions with names, values and parameter links, e.g. `Plate [Extrusion] sketch 'Base profile' on Top Plane; blind; depth@Plate = 6 mm = \"plate_t\"`; sketches with plane, status and users; suppression and errors; depends: true adds each feature's parents and children), dimensions (every dimension with its full name such as D1@Sketch1 and value), bodies, faces (planar/cylindrical faces with area, normal and box, for picking), outline (a part in a few lines: a header with the up axis and the last sw_check health verdict; the parameters, each with the dimensions it drives and their axis tags [X] [Y] [Z] [in plane] [\u00D8] [R] [ang] [n]; then one line per feature in tree order with its own dimensions and its sketch's dimensions folded in, a user folder on one line, and the flags (new) for a feature added outside this server, (default name), (suppressed) and rebuild errors; with feature, that one feature's line and its sketch's full read-back), sketches (one line per sketch: plane, the feature that uses it, status, segments, open chains and closed contours, hidden), sketch (the full read-back of the sketch named in feature: entities in sketch coordinates, relations, dimensions and status; detail adopt adds the rough-sketch read-back, read only: chains, contours and what to constrain), equations, parameters (named parameters with kind, note and the dimensions each drives), properties, configurations, selection (each selected object: a dimension with its full name, value, parameter link and axis tag; a face or an edge with what it is, its box and the Pick call that selects it again, then its owner feature's outline line; sketch entities, vertices and features), components (an assembly read back by lib/AsmRead.cs: each component with its instance name, file, fixed or floating, fully placed or what is free, and the position of its origin; each mate with its name, type, the two entities by component and datum, value, parameter binding and status; the linked equation file), drawing (sheets, views, dimension counts). Default: summary, features; an assembly: summary (component count) and components. feature: for features and dimensions, limit to names containing this text; for outline and sketch, one feature or sketch by name, with case, spaces and underscores ignored (a name that matches several is refused, naming them).",
                "{'type':'object','properties':{'sections':{'type':'array','items':{'type':'string'}},'feature':{'type':'string'},'detail':{'type':'string','enum':['adopt'],'description':'sketch: adopt adds the rough-sketch read-back (read only)'},'depends':{'type':'boolean','description':'features: add uses/used by'},'max_lines':{'type':'integer','description':'default 400'}}}",
                60000, Inspect));

            l.Add(T("sw_exec",
                "Compile and run C# against the live SOLIDWORKS API, then report the measured change to the active document. The code is the body of a method: `app` is ISldWorks, `doc` is the active IModelDoc2 (null if none); use print(x) for output and optionally `return` a value. " +
                "Namespaces System, System.Linq, System.Collections.Generic, SolidWorks.Interop.sldworks and .swconst are imported. C# 5 only: no $\"\" strings, no ?. operator, no `out var`. API lengths are metres and angles radians: use mm(25) and deg(30). " +
                "COM methods return object: cast with `as IFeature` or `(object[])`. Indexed COM properties are called as get_X(i)/set_X(i, v). " +
                "Helpers: Faces() all faces of the solid bodies; PlanarFace(nx,ny,nz) the outermost planar face facing that direction; Select(entity) / Select(entity, append); Feat(name); Fail(message) to abort. " +
                "Sketches and features: use the modeling library compiled into every script (Sk.Begin(plane or face, \"purpose name\"), entities drawn at their final size, relations, named dimensions, s.Close(); Ft.Extrude, Ft.Revolve, Ft.Fillet, Ft.LinearPattern...; screw holes are Ft.Hole(name, points, Ft.Cbore(\"M3\", \"screw_d\", \"cbore_d\", \"cbore_h\", chamfer)) on the points of a closed sketch, sizes linked to parameters; Ft.Shell(name, faces, thickness); Par.Set for parameters, d.Bind(\"param\") to link a dimension). " +
                "Before the first build read sw_guide modeling-rules; sw_guide sketch, parameters, features, pick, checks and recipes give the library's calls with examples, api-quirks the API's traps. " +
                "Define every sketch with intent, the way a careful modeler would: first decide the datums (what the origin and base planes are to the part: a mating face, a symmetry plane, an axis), the parameters a designer would change, and the facts that are always true. " +
                "Zero, level, in line, square, tangent, equal and centred are relations (Horizontal, Vertical, Coincident, Tangent, Equal, Midpoint, Symmetric), never dimensions; sizes and locations are named dimensions measured from the datum the design works from (locations baseline, not chained; a wall or other thickness as its own dimension), plain values in the sketch (a parameter only when the user asks or one value is used in several places, no expression-driven dimensions unless asked), holes by diameter, never to a tangent point or an arbitrary corner; " +
                "the same size twice is one parameter or Equal. Count what is left: the dimensions you plan must equal the free degrees of freedom. " +
                "Close() refuses an under-defined sketch and lists exactly what is still free (s.Missing() shows the same at any point): decide what each item means for the design, never fill the gap with whatever dimension closes the sketch. Automatic dimensioning (FullyDefineSketch, AutoDimension) is refused. " +
                "Look up exact signatures with sw_api_docs first. If the code throws or calls Fail, the features it had added are deleted again (pass keep_on_error true to keep them), so call Fail when a result is null or wrong; a failure undoes the whole call, so build a long part in several calls. members: optional extra methods or classes placed beside the code. " +
                "Open and close a sketch in the same script: never leave one open between calls. " +
                "When the SwMcpHost add-in is loaded (sw_status says so; sw_session action load_host loads it) the whole script runs inside SOLIDWORKS as one call on its main thread (fast, and SOLIDWORKS cannot run its message loop between the script's API calls). " +
                "There the script is part of SOLIDWORKS: an endless loop hangs it and endless recursion kills it, so bound every loop; an unhandled exception on a thread, task or timer the script starts, Environment.Exit, FailFast or Process Kill take SOLIDWORKS down; MessageBox, ShowDialog or console reads block its window; Application.DoEvents runs its message loop mid-script. " +
                "Scripts that start threads, tasks or timers or call those methods are refused while the host is loaded. " +
                "After every script the host closes a sketch that is still open (reported as SKETCH LEFT OPEN, an error even when the script succeeded; what was drawn is kept) and clears the selection, in the same call (keep_selection_after true keeps the selection when no sketch was left open). " +
                "Without the host the script runs out of process, and a script that calls InsertSketch, Insert3DSketch or EditSketch is refused (SOLIDWORKS 2027 SP0 crashes on sketches opened from out of process) unless allow_out_of_process_sketch is true, which only the user should decide. " +
                "The selection is cleared before the code runs (keep_selection true keeps it). Refuses to run on a document this server did not create unless user_file_ok is true (only when the user asked for that document itself to be changed). " +
                "On a saved part this server created that already has features, the part is first copied into a checkpoint (checkpoint false skips it; sw_session restore goes back to it). A script that ran to the end on that part ends with the light result: rebuild problems first, the checkpoint, what changed (features, dimensions, equations, sketches), the measured change and one 800 x 600 iso image of the whole part (render false: none; render \"changed\": zoomed to what changed); a script that changed nothing keeps no checkpoint. " +
                "The part is not saved unless save is true: then a part this server created and saved once is saved after a script that ran cleanly (never the user's file; a part never saved needs sw_session save_as first). " +
                "timeout_s (default 120, at most 600): past it the server stops waiting but SOLIDWORKS goes on with the script; the answer says so and sw_status (wait_s) shows the result when it ends.",
                "{'type':'object','properties':{'code':{'type':'string'},'members':{'type':'string'},'rebuild':{'type':'boolean','description':'rebuild the model after the code runs (default true)'},'keep_on_error':{'type':'boolean'},'keep_selection':{'type':'boolean'},'user_file_ok':{'type':'boolean'},'allow_out_of_process_sketch':{'type':'boolean','description':'run a sketching script out of process although the in-process host is not loaded (crash risk on SOLIDWORKS 2027 SP0; only when the user accepts it)'},'keep_selection_after':{'type':'boolean','description':'in-process host only: keep the selection the script left (default false: cleared after the script; always cleared when a sketch had to be closed)'},'timeout_s':{'type':'integer','description':'default 120, at most 600; a longer script goes on in SOLIDWORKS and sw_status shows its result'},'checkpoint':{'type':'boolean','description':'copy the part into a checkpoint before the script (default true)'},'render':{'description':'false gives no image (default: one iso image of the whole part; \\\"changed\\\": zoomed to what changed)'},'save':{'type':'boolean','description':'after a script that ran cleanly, save the part if this server created it and it was saved once (default false)'}},'required':['code']}",
                120000, Exec, false));

            l.Add(T("sw_set_dimensions",
                "Change existing dimensions or global variables, rebuild, and report the change: rebuild problems first, the checkpoint taken before (checkpoint false skips it; sw_session restore goes back to it), what changed, the measured change and one 800 x 600 image of the changed area (render false: none). values maps a dimension full name (D1@Sketch1, from sw_inspect dimensions), or a dimension's own name when only one dimension in the part has it (a global variable of the same name wins, and the result says so; a name several dimensions share is refused with their full names), to a new value in mm or degrees, or a global variable name to a number or an equation text. A dimension linked to a parameter by an equation is refused (the equation would undo it) unless follow_link is true and the link is to one parameter, which is then set. If the rebuild produces new errors the old values are put back (revert_on_error, default true), each configuration's own value with all_configurations. Refuses a document this server did not create, and in an assembly or drawing a dimension that lives in a referenced document the server did not create, unless user_file_ok is true.",
                "{'type':'object','properties':{'values':{'type':'object'},'revert_on_error':{'type':'boolean'},'all_configurations':{'type':'boolean'},'follow_link':{'type':'boolean','description':'a dimension linked to one parameter (\\\"d@F\\\" = \\\"plate_w\\\") sets that parameter instead of being refused'},'user_file_ok':{'type':'boolean'},'checkpoint':{'type':'boolean','description':'copy the part into a checkpoint first (default true)'},'render':{'description':'false gives no image (default: one image of what changed)'}},'required':['values']}",
                180000, SetDimensions));

            l.Add(T("sw_parameters",
                "The part's named parameters (SOLIDWORKS global variables) and the dimensions linked to them. action list (default): every parameter with its value, kind (length, angle, count, number), note, the dimensions it drives and the equations that use it. " +
                "set: name to value (a number, in the parameter's own unit: mm, degrees or a count; or an expression text such as \"plate_w\" / 2); rebuilds, reports the measured change and puts the old equations back when the rebuild gets new errors (revert_on_error, default true). " +
                "When no parameter has the name, set takes a dimension's own name that only one dimension has, or a dimension's full name, and sets that dimension as sw_set_dimensions does; a parameter wins over dimensions of the same name, and the result says so. " +
                "add: name, value, kind (default length), note. rename: name, new_name (every equation that uses it follows). delete: name (refused while anything uses it). bind: dimension (full name, depth@Base) to name or value (an expression), which must already equal the dimension so nothing moves; replace true to change an existing link. unbind: dimension. " +
                "Parameters shared between parts (one equation file per project): share writes path (a .txt; names, default every parameter) from the part that owns the values, which is not linked; link links this part to path, so the file's variables come in and change only in the file (a part that already has its own variable of a name the file defines is refused, unless take_over is true: then its own copies are handed over to the file, which must give each the same value); refresh reads the linked file again and lists what changed; unlink ends the link and keeps every value. " +
                "Changes are refused on a document this server did not create unless user_file_ok is true. Every change copies the part into a checkpoint first (checkpoint false skips it; sw_session restore goes back to it) and ends with the light result: rebuild problems first, the checkpoint, what changed, the measured change and one 800 x 600 image of the changed area (render false: none).",
                "{'type':'object','properties':{'action':{'type':'string','enum':['list','set','add','rename','delete','bind','unbind','share','link','refresh','unlink']},'path':{'type':'string','description':'share, link: full path of the project equation file (.txt)'},'names':{'type':'array','items':{'type':'string'},'description':'share: the parameters to write (default every one); link: variables that must be in the file'},'name':{'type':'string'},'value':{},'kind':{'type':'string','enum':['length','angle','count','number']},'note':{'type':'string'},'new_name':{'type':'string'},'dimension':{'type':'string'},'replace':{'type':'boolean'},'take_over':{'type':'boolean','description':'link: hand over the own copies of the variables the file defines (same values only)'},'revert_on_error':{'type':'boolean'},'user_file_ok':{'type':'boolean'},'checkpoint':{'type':'boolean','description':'copy the part into a checkpoint first (default true)'},'render':{'description':'false gives no image (default: one image of what changed)'},'follow_link':{'type':'boolean','description':'set on a dimension name: passed to sw_set_dimensions'}}}",
                180000, Parameters));

            l.Add(T("sw_render",
                "Images of the active document rendered by SOLIDWORKS. views: any of iso, front, back, left, right, top, bottom, trimetric, dimetric, current (default iso; several views come back as one labelled sheet unless layout is separate). zoom_feature: zoom to one feature by name. zoom_box: [x1,y1,z1,x2,y2,z2] in mm. " +
                "The background is plain white and reference planes, axes and origins are hidden unless clean is false. The user's own view is put back afterwards. Drawings render the current sheet. " +
                "sketch: a sketch name or a list of names (parts only; case, spaces and underscores ignored): with no views the view is normal to the first sketch and zoomed to the sketches and the part; the named sketches are shown, hidden ones too, every other sketch is hidden, and their dimensions and relations are shown; planes, axes and origins stay hidden. Every sketch's visibility and every display setting is put back afterwards, and no sketch is opened. dimensions: true shows the feature dimensions. The result says so when rendering marked the document as changed. components: on an assembly, a component name or a list of names (its top-level components, as sw_inspect lists them; case, spaces and underscores ignored): those are shown and every other one hidden for the pictures only, the fitted views fit what is shown, and each component's visibility is put back afterwards; the assembly is never saved by it. Without components an assembly's views fit every visible component. up: y or z; the standard views follow the part's up axis (its coordinate system 'Print' from Part.Start, else SOLIDWORKS' view setting): with Z up, front looks at the part from +X with Z up the picture, as SOLIDWORKS' own Z-up views. section: {plane, offset, reverse} cuts the pictures with a display-only section view on a plane (Front Plane, Top Plane, Right Plane or a reference plane; offset in mm), removed afterwards. " +
                "Every render is also written as PNG files the user can open, by default in " + HostConfig.WorkDir + "\\renders (document name and time, never over an earlier file); save_to: a .png file or a folder (ending in \\) in the work folder or in a project's folder inside the project folder " + HostConfig.ProjectRoot + ", missing folders created there; the result names each file.",
                "{'type':'object','properties':{'views':{'type':'array','items':{'type':'string'}},'zoom_feature':{'type':'string'},'zoom_box':{'type':'array','items':{'type':'number'}},'width':{'type':'integer'},'height':{'type':'integer'},'layout':{'type':'string','enum':['sheet','separate']},'clean':{'type':'boolean'},'sketch':{'anyOf':[{'type':'string'},{'type':'array','items':{'type':'string'}}],'description':'a sketch name or a list of names'},'dimensions':{'type':'boolean','description':'show the feature dimensions'},'components':{'anyOf':[{'type':'string'},{'type':'array','items':{'type':'string'}}],'description':'assemblies: the components to show (the rest hidden for the pictures only)'},'up':{'type':'string','enum':['y','z'],'description':'up axis for the standard views; default from the part'},'section':{'type':'object','properties':{'plane':{'type':'string'},'offset':{'type':'number','description':'mm from the plane'},'reverse':{'type':'boolean'}},'description':'a display-only section for the pictures'},'save_to':{'type':'string','description':'a .png file or a folder for the PNG files, in the work folder or the project folder (default: the renders folder in the work folder)'}}}",
                120000, Render));

            l.Add(T("sw_export",
                "Export the active document and verify the file. path's extension picks the format: step/stp, stl, 3mf, x_t, igs, pdf (drawings), dxf, dwg, csv (table: bends, a sheet-metal part's bend list for the press brake; table: cutlist, the panels of a multibody part). bodies: only the named bodies of a part, each by the feature that made it (step, stl; with dxf_mode face one DXF per body, outline on CUT, holes on DRILL_<dia>_D<depth>, other holes in <file>.holes.csv); per_body: one file per body. " +
                "DXF from a part (dxf_mode): flat_pattern (sheet metal: bend lines on BEND_UP / BEND_DOWN, outline and holes on CUT, extents checked against the flat; units mm or in), face (the largest planar face, or the face facing dxf_normal [x,y,z]; the right choice for flat plate parts), view (annotation views named in dxf_views, e.g. *Front), or auto (flat pattern if sheet metal, else face). " +
                "The result lists entity counts and the drawing's extents compared with the model, so a wrong scale or an empty file is visible. verify_reimport (STEP only) opens the exported file and compares its volume and box with the model. " +
                "coordinate_system: STL, 3MF and STEP are written in the part's coordinate system 'Print' when it has one (the library's Part.Start makes it: Z up on the print bed), otherwise in model coordinates; none writes model coordinates; a name picks that coordinate system (step, stl, 3mf, x_t, igs). The result says which one was used, and for STL and STEP compares the file's size, centroid and box with the bodies in that frame.",
                "{'type':'object','properties':{'path':{'type':'string'},'dxf_mode':{'type':'string','enum':['auto','flat_pattern','face','view']},'dxf_normal':{'type':'array','items':{'type':'number'}},'dxf_views':{'type':'array','items':{'type':'string'}},'bend_lines':{'type':'boolean','description':'flat_pattern: default true; the DXF gets its bend lines on layers BEND_UP and BEND_DOWN, the rest on CUT'},'units':{'type':'string','enum':['mm','in'],'description':'flat-pattern DXF units, default mm'},'table':{'type':'string','enum':['bends','cutlist'],'description':'with a .csv path: the bend list of a sheet-metal part, or the cut list of a multibody panel part'},'bodies':{'type':'array','items':{'type':'string'}},'per_body':{'type':'boolean'},'verify_reimport':{'type':'boolean'},'overwrite':{'type':'boolean'},'coordinate_system':{'type':'string'}},'required':['path']}",
                240000, Export));

            Tool dialog = new Tool(); dialog.Name = "sw_dialog";
            dialog.Description = "See and answer SOLIDWORKS dialogs without going through the API (works while an API call is blocked). action: list (default) shows open dialogs with their text and buttons; press clicks the button named in button (or 'close') on the dialog whose title contains title (default: the first); a button that saves (Save..., or Yes on a dialog that asks about saving; recognised in an English SOLIDWORKS only) is only pressed with user_file_ok true, when the user asked for it; screenshot returns a picture of the SOLIDWORKS window, for PropertyManager pages and windows that list cannot read.";
            dialog.SchemaJson = Q("{'type':'object','properties':{'action':{'type':'string','enum':['list','press','screenshot']},'button':{'type':'string'},'title':{'type':'string'},'user_file_ok':{'type':'boolean'}}}");
            dialog.Run = Dialog; l.Add(dialog);

            Tool docs = new Tool(); docs.Name = "sw_api_docs";
            docs.Description = "Exact signatures from the installed SOLIDWORKS API (the interop assemblies of this machine's version). query forms: 'IFeatureManager.FeatureExtrusion3' (members, * wildcards allowed: 'IModelDoc2.*Rebuild*'), 'IFeatureManager' (member names of a type), 'enum:swEndConditions_e' or 'enum:swUserPreferenceToggle_e:*Plane*' (values), or a bare word such as 'Fillet' (search types and members). Several queries may be given separated by ';'.";
            docs.SchemaJson = Q("{'type':'object','properties':{'query':{'type':'string'},'max_lines':{'type':'integer'}},'required':['query']}");
            docs.Run = ApiDocs.Run; l.Add(docs);

            Tool session = new Tool(); session.Name = "sw_session";
            session.Description = "Documents and the application. action: list; start (launch SOLIDWORKS if it is not running and wait until it is ready); open (path; a file this server did not create opens read-only unless read_only is false); new (kind part|assembly|drawing, optional template path, paper such as A3 for drawings; a part or assembly whose template is not in mm is set to MMGS and the result says so); units_mm (sets MMGS on the active part or assembly, which this server must have made; nothing moves); activate (name: full title, path, or a name without extension that only one open document has; when two open documents share a title, give the full path: activate, close and restore then act on that file only); close (name, required: it never closes the active document by default; refuses when there are unsaved changes unless discard is true, and discarding changes in a document this server did not create also needs user_file_ok); close_scratch (only when the user asks: without names it lists the never-saved PartN documents this server made in this SOLIDWORKS session; with names it closes exactly those, discard true for one with changes; it never closes the user's own documents); save_as (path: saves the active document under a new name; a missing folder inside the work folder or the project folder is created; with copy true it writes a copy and leaves the open document alone, which is the way to work on a copy of a user's file; refuses to overwrite unless overwrite is true, never writes over an open document's file, and replaces a file this server did not create only with user_file_ok); save (only for documents this server created, unless user_file_ok is true because the user asked); rebuild; undo (steps; SOLIDWORKS' own undo, which after API edits can step back further than expected, so read the measured change it reports; restore a checkpoint instead); " +
                "checkpoint (label optional, not a number: a copy of the active part, which this server created or delivered, kept with its work files; sw_exec, sw_set_dimensions and sw_parameters take one themselves before they change such a part unless checkpoint is false; the last 20 per part are kept); checkpoints (the active part's, oldest first, with label and volume); " +
                "restore (name: a checkpoint's number or label, default the latest; checkpoints the current state first, closes the part discarding its changes, copies the checkpoint over its file, opens it again and checks it against the checkpoint's snapshot; refused while a sketch or PropertyManager page is open, and when the part was changed in SOLIDWORKS since this server's last call unless discard_user_changes is true, which only the user's own request allows; render false: no image); " +
                "deliver (a part this server built: saves it, copies it to path, a project's folder inside the project folder " + HostConfig.ProjectRoot + " (a folder ending in \\ or the .SLDPRT to write), and records the copy as this server's; missing folders there are created, the project folder itself included (never a file at its root) and the result lists them; overwrite true replaces a file it delivered before, but never one changed in the project folder since it delivered it (that is the user's edit: refused, deliver to another path); then closes the work copy and opens the delivered file, the master from then on, unless reopen is false; name picks the document, default the active one; the result names the file to open; " +
                "an assembly this server built goes by Pack and Go into the folder path names (a folder ending in \\, or the .SLDASM under its own file name): the assembly and every component, one folder, " +
                "references kept; it is saved first, every file written is listed, and an assembly that uses a file this server did not create is refused with the list (a user's file is never copied); " +
                "then the work assembly is closed, the delivered one opened read-only to check that every component is there and comes from that folder, closed again, and the work assembly opened again (it stays the copy this server edits; reopen false skips the check); " +
                "overwrite is refused the same way for any file in the folder changed in the project folder since this server delivered it; timeout_s (default 240) bounds Pack and Go and the check for a large assembly); " +
                "load_host (load the SwMcpHost add-in into SOLIDWORKS with ISldWorks.LoadAddIn so sw_exec runs scripts inside SOLIDWORKS; the user must have registered it once with register-host.ps1 (beside sw-mcp.exe) from an elevated PowerShell; always SwMcpHost.dll next to sw-mcp.exe, path is ignored); unload_host (UnloadAddIn of that host only; the DLL itself stays loaded until SOLIDWORKS exits).";
            session.SchemaJson = Q("{'type':'object','properties':{'action':{'type':'string','enum':['list','start','open','new','activate','close','close_scratch','save_as','save','rebuild','undo','deliver','load_host','unload_host','checkpoint','checkpoints','restore','units_mm']},'path':{'type':'string'},'name':{'type':'string'},'kind':{'type':'string'},'template':{'type':'string'},'paper':{'type':'string'},'read_only':{'type':'boolean'},'discard':{'type':'boolean'},'copy':{'type':'boolean'},'overwrite':{'type':'boolean'},'user_file_ok':{'type':'boolean'},'names':{'type':'array','items':{'type':'string'},'description':'close_scratch: the scratch parts to close'},'steps':{'type':'integer'},'reopen':{'type':'boolean'},'label':{'type':'string','description':'checkpoint: a name for it (not a number)'},'discard_user_changes':{'type':'boolean','description':'restore: throw away changes made in SOLIDWORKS since this server last looked at the part (only when the user asked)'},'render':{'description':'restore: false gives no image (default: one image of what changed)'}},'required':['action']}");
            session.Run = Session.Run; l.Add(session);
            // Tools defined in their own files register here (a partial method with no body in any file is compiled away).
            Register_Check(l);
            Register_Changes(l);
            Register_Guide(l);
            Register_More(l);
            return l;
        }

        static partial void Register_Check(List<Tool> l);   // src/Check.cs: sw_check (health, flex, compare, interference, bends)
        static partial void Register_Changes(List<Tool> l); // src/Changes.cs: sw_changes (D5b)
        static partial void Register_Guide(List<Tool> l);   // src/Guide.cs: sw_guide (H1)
        static partial void Register_More(List<Tool> l);    // spare hook for a tool file that is not sw_check

        // ---------------------------------------------------------------- status
        // wait_s (issue 8): waits for a call that outlived its time limit, in steps of 2 s, and stops early when it ends, a dialog of
        // SOLIDWORKS opens (it would wait for an answer, which only sw_dialog can give) or SOLIDWORKS is gone. null when nothing was
        // waited for; else one line saying how long and why it stopped. This runs on the stdio thread, not the COM thread.
        static string StatusWait(Dictionary<string, object> a, int[] pids)
        {
            int waitS = A.I(a, "wait_s", 0); if (waitS <= 0) return null;
            if (Sw.PendingText() == null) return "wait_s: no call was running, so nothing was waited for.";
            long limit = Math.Min(600, waitS) * 1000L; Stopwatch w = Stopwatch.StartNew(); string why = null;
            while (true)
            {
                int dialogs = 0; foreach (int pid in pids) dialogs += Win.Dialogs(pid).Count;
                if (dialogs > 0) { why = "a dialog is open"; break; }
                long left = limit - w.ElapsedMilliseconds; if (left <= 0) break;
                if (Sw.WaitPending((int)Math.Min(2000, left))) { why = "the call ended"; break; }
                if (Sw.RunningPids().Length == 0) { why = "SOLIDWORKS is no longer running"; break; }
            }
            string s = "Waited " + (w.ElapsedMilliseconds / 1000.0).ToString("0", CultureInfo.InvariantCulture) + " s (wait_s " + Math.Min(600, waitS) + ")";
            if (why == null) return s + ": the call is still running.";
            return s + ": " + why + (why == "the call ended" ? "." : "; the call has not ended.");
        }

        static ToolResult Status(Dictionary<string, object> a)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(HostConfig.Line() + "\n"); // host, project folder and work folder (4.14)
            string lost = Sw.LostNote(); if (lost != null) sb.Append(lost);
            string late = Sw.TakeLateResult(); if (late != null) sb.Append(late + "\n");
            int[] pids = Sw.RunningPids();
            string otherSession = Sw.OtherSessionPids().Length > 0 && pids.Length == 0 ? " One runs in another Windows session, which this server cannot drive." : "";
            if (pids.Length == 0) return new ToolResult().Text(sb + (lost != null
                ? "SOLIDWORKS is not running." + otherSession + " This server does not restart it after a crash: the user starts it again, then call sw_status. Do not use sw_session start for this."
                : "SOLIDWORKS is not running." + (otherSession != "" ? otherSession + " sw_session start refuses while it runs there." : " Use sw_session with action start.")));
            string waited = StatusWait(a, pids);
            foreach (int pid in pids) foreach (DialogInfo d in Win.Dialogs(pid)) sb.Append("OPEN DIALOG " + d + " (answer with sw_dialog)\n");
            Sw.WaitPending(1500); if (late == null) { late = Sw.TakeLateResult(); if (late != null) sb.Insert(0, late + "\n"); }
            if (waited != null) sb.Append(waited + "\n");
            string pend = Sw.PendingText();
            if (pend != null) return new ToolResult().Text(sb + "SOLIDWORKS (pid " + pids[0] + ") is busy: " + pend + ". " + Sw.BlockingText());
            if (!Sw.LaunchComplete()) sb.Append("SOLIDWORKS is still starting (launch not complete).\n");
            Func<object> read = delegate
            {
                Sw.GuardEnter("sw_status");
                try
                {
                    ISldWorks app = Sw.App; StringBuilder s = new StringBuilder();
                    string rev = app.RevisionNumber(); int major = 0; int.TryParse(rev.Split('.')[0], out major);
                    s.Append("SOLIDWORKS " + (major > 8 ? (major - 8 + 2000).ToString() : "?") + " (revision " + rev + ", pid " + Sw.Pid + ", " + (app.Visible ? "visible" : "hidden") + ")\n");
                    try { int cmd; string pm; bool ui; app.GetRunningCommandInfo(out cmd, out pm, out ui); if (!string.IsNullOrEmpty(pm) || ui) s.Append("ACTIVE COMMAND: id " + cmd + (string.IsNullOrEmpty(pm) ? "" : ", PropertyManager page '" + pm + "'") + ". API calls can fail until it is closed.\n"); } catch { }
                    try { s.Append(UserEdit.StatusLines(app)); } catch (Exception sle) { if (Sw.LooksDead(sle)) throw; } // DESIGN 4.11: SKETCH OPEN FOR EDITING: 'Sketch5' (UNDER DEFINED) in <title>
                    IModelDoc2 active = app.ActiveDoc as IModelDoc2; object[] docs = app.GetDocuments() as object[];
                    s.Append("Open documents: " + (docs == null ? 0 : docs.Length) + "\n");
                    if (docs != null) foreach (object o in docs)
                    {
                        IModelDoc2 d = (IModelDoc2)o; string title = d.GetTitle();
                        s.Append((Session.SameDoc(active, d) ? "  * " : "    ") + title + " (" + Measure.TypeName(d.GetType()) + (d.GetSaveFlag() ? ", unsaved changes" : "") + (d.Visible ? "" : ", not visible") + (Session.IsCreated(d) ? ", created by this server" : "") + ") " + d.GetPathName() + "\n");
                    }
                    if (active != null) s.Append("Active: " + Measure.Describe(Measure.Take(active)));
                    s.Append(Host.StatusLine() + "\n");
                    string found = Sw.GuardFoundOn; Sw.GuardFoundOn = null;
                    if (found != null) s.Append("NOTE: CommandInProgress was found ON at " + found + " (left on by another client or by a call that never finished); this server switches it off at the end of every call.\n");
                    return s.ToString();
                }
                finally { Sw.GuardExit(); }
            };
            string body;
            try { body = (string)Sw.Run("sw_status", 20000, read); }
            catch (CrashException e)
            {
                // SOLIDWORKS was restarted since the last call: say so, then read the new session (sw_status only reads).
                if (Sw.RunningPids().Length == 0) throw;
                sb.Append(e.Message + "\n"); body = (string)Sw.Run("sw_status", 20000, read);
            }
            return new ToolResult().Text(sb + body);
        }

        // ---------------------------------------------------------------- inspect
        class Lines
        {
            public StringBuilder Sb = new StringBuilder(); public int Count, Max, Dropped;
            public void Add(string s) { if (Count < Max) { Sb.Append(s).Append('\n'); Count++; } else Dropped++; }
        }

        // I2: a dimension name whose third part names a document the way a file does (bracket.SLDPRT, Assem1.sldasm) or with no
        // extension (Assem1, the document itself) is retried the way SOLIDWORKS spells it: bracket.Part, Assem1.Assembly. Null: no other
        // spelling to try. A part's own names are made local first (PartLocal).
        static string DimNameAlt(IModelDoc2 doc, string name)
        {
            string[] p = name.Split('@'); if (p.Length < 3) return null;
            string last = p[p.Length - 1].Trim(), l = last.ToLowerInvariant(), fixedLast = null;
            if (l.EndsWith(".sldprt")) fixedLast = last.Substring(0, last.Length - 7) + ".Part";
            else if (l.EndsWith(".sldasm")) fixedLast = last.Substring(0, last.Length - 7) + ".Assembly";
            else if (l.EndsWith(".slddrw")) fixedLast = last.Substring(0, last.Length - 7) + ".Drawing";
            else if (l.IndexOf('.') < 0 && string.Equals(last, DocBase(doc.GetTitle()), StringComparison.OrdinalIgnoreCase))
            {
                int ty = doc.GetType(); fixedLast = last + (ty == 2 ? ".Assembly" : ty == 3 ? ".Drawing" : ".Part");
            }
            if (fixedLast == null) return null;
            p[p.Length - 1] = fixedLast; return string.Join("@", p);
        }

        // In a part, a dimension name whose third part is the part itself, however spelled (t15_block.SLDPRT, t15_block.Part,
        // t15_block), is the part's own name D1@Sketch1, the form its equations use (t15 2026-12-12: SOLIDWORKS found
        // bw@Block sketch@t15_block.SLDPRT, but the link check compared the long form with the equation and missed it). Else unchanged.
        internal static string PartLocal(IModelDoc2 doc, string name)
        {
            string[] p = (name ?? "").Split('@');
            if (p.Length != 3 || doc == null || doc.GetType() != 1) return name;
            return string.Equals(DocBase(p[2]), DocBase(doc.GetTitle()), StringComparison.Ordinal) ? p[0] + "@" + p[1] : name;
        }

        // D1@Sketch1@Part1.Part -> D1@Sketch1
        static string ShortName(string full) { string[] p = full.Split('@'); return p.Length >= 2 ? p[0] + "@" + p[1] : full; }

        static string DimText(IDimension d)
        {
            int type = d.GetType(); double[] v = d.GetSystemValue3(1, null) as double[]; double x = v == null || v.Length == 0 ? 0 : v[0];
            if (type == 1) return Measure.N(x * 180.0 / Math.PI) + " deg";
            if (type == 2) return Measure.N(x) + " (count)";
            return Measure.N(x * 1000.0) + " mm";
        }

        static string Pt(ISketchPoint p, bool z) { return "(" + Measure.N(p.X * 1000) + ", " + Measure.N(p.Y * 1000) + (z ? ", " + Measure.N(p.Z * 1000) : "") + ")"; }
        static string SegName(int ty) { return (Enum.GetName(typeof(swSketchSegments_e), ty) ?? "segment").Replace("swSketch", "").ToLowerInvariant(); }

        // One sketch segment as text; a segment that cannot be read is reported as such instead of failing the whole call.
        static string SegmentText(object so, bool z)
        {
            int ty = -1;
            try
            {
                ISketchSegment s = (ISketchSegment)so; ty = s.GetType(); string con = s.ConstructionGeometry ? " (construction)" : "";
                if (ty == 0) { ISketchLine l = (ISketchLine)so; return "line " + Pt(l.GetStartPoint2() as ISketchPoint, z) + " to " + Pt(l.GetEndPoint2() as ISketchPoint, z) + ", length " + Measure.N(s.GetLength() * 1000) + con; }
                if (ty == 1)
                {
                    ISketchArc ar = (ISketchArc)so; bool circle = ar.IsCircle() == 1;
                    string line = (circle ? "circle" : "arc") + " centre " + Pt(ar.GetCenterPoint2() as ISketchPoint, z) + ", radius " + Measure.N(ar.GetRadius() * 1000);
                    if (!circle) line += ", from " + Pt(ar.GetStartPoint2() as ISketchPoint, z) + " to " + Pt(ar.GetEndPoint2() as ISketchPoint, z);
                    return line + con;
                }
                string len = ""; try { len = ", length " + Measure.N(s.GetLength() * 1000); } catch { }
                return SegName(ty) + len + con;
            }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; return (ty >= 0 ? SegName(ty) : "segment") + " (unreadable: " + Sw.Describe(e) + ")"; }
        }

        static ToolResult Inspect(Dictionary<string, object> a)
        {
            IModelDoc2 doc = Sw.RequireDoc();
            // X3: an assembly reads by default as its summary and the assembly read-back (components, mates, linked equation file);
            // its feature tree is the same components and mates again, so it comes only when asked for.
            List<string> sec = A.L(a, "sections"); if (sec.Count == 0) { sec.Add("summary"); sec.Add(doc.GetType() == 2 ? "components" : "features"); }
            for (int i = 0; i < sec.Count; i++) sec[i] = sec[i].ToLowerInvariant();
            string filter = A.S(a, "feature", "").ToLowerInvariant(), rawFeature = A.S(a, "feature", "").Trim();
            string detail = A.S(a, "detail", "").Trim().ToLowerInvariant();
            if (detail != "" && detail != "adopt") return ToolResult.Error("detail takes one value, adopt (with sections [\"sketch\"] and feature: the sketch's name). Nothing was read.");
            Lines o = new Lines(); o.Max = A.I(a, "max_lines", 400);
            bool wantF = sec.Contains("features"), wantD = sec.Contains("dimensions"); HashSet<string> seenDims = new HashSet<string>();

            if (sec.Contains("summary")) { Snap s = Measure.Take(doc); o.Add(Measure.Describe(s).TrimEnd() + (s.Path != "" ? "\n  path: " + s.Path : "\n  path: (never saved)")); }

            // D4: the compact outline (parameters, then one line per feature with axis tags), or one feature expanded
            if (sec.Contains("outline"))
            {
                string err; List<string> ol = OutlineLines(doc, rawFeature, out err);
                if (ol == null) return ToolResult.Error(err + " Nothing was read.");
                foreach (string line in ol) o.Add(line);
            }

            if (wantF || wantD)
            {
                o.Add(wantF ? "Features (indented = owned by the feature above):" : "Dimensions:");
                bool depends = A.B(a, "depends", false);
                Dictionary<string, string> links = null;
                try { links = WithLib(doc, new StringBuilder(), delegate { return SwLib.Ft.DimLinks(); }); } catch { links = new Dictionary<string, string>(); }
                Measure.Walk(doc, delegate(IFeature f, int depth)
                {
                    string type = f.GetTypeName2();
                    // A user folder (FtrFolder) is listed by name, its end marker is not (t18, 2026-12-11: 'Rough sketches' was missing).
                    if (type == "FtrFolder") { if (wantF && f.Name.IndexOf("___EndTag___", StringComparison.OrdinalIgnoreCase) < 0 && (filter == "" || f.Name.ToLowerInvariant().IndexOf(filter) >= 0)) o.Add(new string(' ', 2 + depth * 2) + f.Name + " [folder]"); return; }
                    if (Measure.Hidden(type)) return;
                    string name = f.Name; if (filter != "" && name.ToLowerInvariant().IndexOf(filter) < 0) return;
                    bool isSketch = type == "ProfileFeature" || type == "3DProfileFeature";
                    if (wantF)
                    {
                        string line = new string(' ', 2 + depth * 2) + name + " [" + type + "]";
                        try { bool[] sup = f.IsSuppressed2(1, null) as bool[]; if (sup != null && sup.Length > 0 && sup[0]) line += " SUPPRESSED"; } catch { }
                        try { bool warn; int code = f.GetErrorCode2(out warn); if (code != 0) line += (warn ? " warning: " : " ERROR: ") + Measure.ErrorName(code); } catch { }
                        // D2: what the feature is made from and how, its own dimensions with their links (lib/FtRead.cs)
                        string how = null; try { how = WithLib(doc, new StringBuilder(), delegate { return SwLib.Ft.Describe(f, links, depends); }); } catch (Exception ex) { how = "(not read: " + ex.Message + ")"; }
                        if (!string.IsNullOrEmpty(how)) line += " " + how;
                        o.Add(line);
                    }
                    // a feature's own dimensions are on its line; sketches list theirs below it
                    if (wantD && (!wantF || isSketch))
                    {
                        IDisplayDimension dd = f.GetFirstDisplayDimension() as IDisplayDimension; int guard = 0;
                        while (dd != null && guard++ < 2000)
                        {
                            try { IDimension d = dd.GetDimension2(0); if (d != null) { string dn = ShortName(d.FullName); if (seenDims.Add(dn)) { string ln; o.Add(new string(' ', (wantF ? 6 : 2) + depth * 2) + dn + " = " + DimText(d) + (links.TryGetValue(dn, out ln) ? " = " + ln : "")); } } } catch { }
                            dd = f.GetNextDisplayDimension(dd) as IDisplayDimension;
                        }
                    }
                });
            }

            if (sec.Contains("bodies") || sec.Contains("faces"))
            {
                if (doc.GetType() != 1) o.Add("Bodies: only parts have bodies here.");
                else
                {
                    object[] bodies = ((IPartDoc)doc).GetBodies2(-1, true) as object[];
                    o.Add("Bodies: " + (bodies == null ? 0 : bodies.Length));
                    int bi = 0;
                    if (bodies != null) foreach (object bo in bodies)
                    {
                        IBody2 b = (IBody2)bo; double[] bx = b.GetBodyBox() as double[]; double[] mm = null;
                        if (bx != null) { mm = new double[6]; for (int i = 0; i < 6; i++) mm[i] = bx[i] * 1000; }
                        string sm = ""; try { if (b.IsSheetMetal()) sm = ", sheet metal"; } catch { }
                        o.Add("  body " + bi + " '" + b.Name + "' " + (b.GetType() == 0 ? "solid" : "surface") + sm + ", " + b.GetFaceCount() + " faces, box " + Measure.BoxText(mm));
                        if (sec.Contains("faces"))
                        {
                            object[] faces = b.GetFaces() as object[]; int fi = 0;
                            if (faces != null) foreach (object fo in faces)
                            {
                                IFace2 f = (IFace2)fo; ISurface su = f.GetSurface() as ISurface; double[] fb = f.GetBox() as double[];
                                string kind = su == null ? "?" : su.IsPlane() ? "plane" : su.IsCylinder() ? "cylinder" : su.IsCone() ? "cone" : su.IsSphere() ? "sphere" : su.IsTorus() ? "torus" : "other";
                                string extra = "";
                                if (kind == "plane") { double[] n = f.Normal as double[]; if (n != null) extra = " normal (" + Measure.N(n[0]) + ", " + Measure.N(n[1]) + ", " + Measure.N(n[2]) + ")"; }
                                if (kind == "cylinder") { try { double[] cp = su.CylinderParams as double[]; if (cp != null) extra = " radius " + Measure.N(cp[6] * 1000) + " mm, axis (" + Measure.N(cp[3]) + ", " + Measure.N(cp[4]) + ", " + Measure.N(cp[5]) + ") through (" + Measure.N(cp[0] * 1000) + ", " + Measure.N(cp[1] * 1000) + ", " + Measure.N(cp[2] * 1000) + ")"; } catch { } }
                                string box = fb == null ? "" : " box (" + Measure.N(fb[0] * 1000) + ", " + Measure.N(fb[1] * 1000) + ", " + Measure.N(fb[2] * 1000) + ")-(" + Measure.N(fb[3] * 1000) + ", " + Measure.N(fb[4] * 1000) + ", " + Measure.N(fb[5] * 1000) + ")";
                                string owner = ""; try { IFeature of = f.GetFeature() as IFeature; if (of != null) owner = " from " + of.Name; } catch { }
                                o.Add("    face " + bi + "." + fi + " " + kind + " area " + Measure.N(f.GetArea() * 1e6) + " mm2" + extra + box + owner);
                                fi++;
                            }
                        }
                        bi++;
                    }
                }
            }

            // D9: one line per sketch (lib/Track.cs reads each one)
            if (sec.Contains("sketches")) foreach (string line in SketchesLines(doc)) o.Add(line);

            if (sec.Contains("sketch"))
            {
                // Names match loosely (D4, M2: case, spaces and underscores folded): exact folded names first, else names containing the
                // text. Two sketches with the same folded name are refused, and detail adopt reads exactly one sketch.
                bool exactHit = false; List<IFeature> sks = new List<IFeature>();
                if (rawFeature != "") sks = FindLoose(doc, rawFeature, true, out exactHit);
                if (sks.Count > 1 && (exactHit || detail == "adopt"))
                    return ToolResult.Error("'" + rawFeature + "' matches " + sks.Count + " sketches: " + NameList(sks) + ". Give the full name. Nothing was read.");
                if (rawFeature == "") o.Add("Sketch: pass feature with the sketch name (for example Sketch1).");
                else if (sks.Count == 0)
                {
                    // P33: an error when it was the only section asked for, as for outline and sw_render
                    if (sec.Count == 1) return ToolResult.Error("No sketch is named like '" + rawFeature + "' (case, spaces and underscores are ignored). Nothing was read.");
                    o.Add("Sketch: no sketch is named like '" + rawFeature + "' (case, spaces and underscores are ignored).");
                }
                foreach (IFeature f in sks)
                {
                    ISketch sk = null; try { sk = f.GetSpecificFeature2() as ISketch; } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
                    if (sk == null) { o.Add("Sketch '" + f.Name + "': could not be read."); continue; }
                    bool is3d = false, read = false; try { is3d = sk.Is3D(); } catch { }
                    if (!is3d && detail == "adopt")
                    {
                        // D8: the D1 block, then the rough-sketch read-back (lib/SkRough.cs): model terms, contours and gaps, the user's relations,
                        // observations. Read-only: nothing is applied to the sketch.
                        IFeature rf = f; List<string> rough = null;
                        try { rough = WithLib(doc, new StringBuilder(), delegate { return SwLib.SkRough.Read(doc, rf).Lines(); }); }
                        catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; o.Add("Sketch '" + f.Name + "': the adopt read-back failed (" + Sw.Describe(e) + "); the plain read-back follows."); }
                        if (rough != null) { foreach (string line in rough) o.Add(line); read = true; }
                    }
                    if (!is3d && !read)
                    {
                        // 2D: the library's read-back (docs/DESIGN.md D1): entity ids, relations by name, named dimensions and their links.
                        try { foreach (string line in SwLib.SkRead.Describe(doc, f, false)) o.Add(line); read = true; }
                        catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; o.Add("Sketch '" + f.Name + "': the read-back failed (" + Sw.Describe(e) + "); plain listing follows."); }
                    }
                    if (is3d && detail == "adopt") o.Add("Sketch '" + f.Name + "': a 3D sketch is not read for adoption (only 2D sketches are); the plain listing follows.");
                    if (!read)
                    {
                        object[] segs = null; try { segs = sk.GetSketchSegments() as object[]; } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
                        int rel = -1, dangling = 0; try { rel = sk.RelationManager.GetRelationsCount(0); dangling = sk.RelationManager.GetRelationsCount(1); } catch { }
                        string st = "?"; try { st = Measure.ConstraintName(sk.GetConstrainedStatus()); } catch { }
                        o.Add("Sketch '" + f.Name + "' " + (is3d ? "3D" : "2D") + ", " + st + ", " + (segs == null ? 0 : segs.Length) + " segments, " + rel + " relations" + (dangling > 0 ? " (" + dangling + " DANGLING)" : "") + ". " + (is3d ? "Coordinates are model x, y, z in mm." : "Coordinates are in the sketch's own plane, mm."));
                        if (segs != null) foreach (object so in segs) o.Add("  " + SegmentText(so, is3d));
                    }
                }
            }

            if (sec.Contains("parameters") && doc.GetType() != 3) foreach (string line in ParameterLines(doc)) o.Add(line);

            // N4: the bend list of a sheet-metal part; the part is flattened, read and folded again (the library's Sm.Bends)
            if (sec.Contains("bends"))
            {
                if (doc.GetType() != 1) o.Add("Bends: only a part has bends.");
                else
                {
                    StringBuilder bo = new StringBuilder(); string fail = null;
                    try { WithLib(doc, bo, delegate { return SwLib.Sm.Bends(true); }); } catch (SwLib.__ScriptFail e) { fail = e.Message; }
                    foreach (string line in bo.ToString().Split('\n')) if (line.Trim() != "") o.Add(line.TrimEnd('\r'));
                    if (fail != null) o.Add("Bends: " + fail);
                }
            }

            if (sec.Contains("cutlist")) foreach (string cl in CutList.Lines(doc)) o.Add(cl);
            if (sec.Contains("equations"))
            {
                IEquationMgr eq = doc.GetEquationMgr(); int n = eq == null ? 0 : eq.GetCount();
                o.Add("Equations and global variables: " + n);
                for (int i = 0; i < n; i++) { string v = ""; try { v = "  -> " + Measure.N(eq.get_Value(i)); } catch { } o.Add("  " + eq.get_Equation(i) + v + (eq.get_GlobalVariable(i) ? "  (global variable)" : "")); }
            }

            if (sec.Contains("properties"))
            {
                List<string> cfgs = new List<string>(); cfgs.Add("");
                try { IConfiguration c = doc.ConfigurationManager.ActiveConfiguration; if (c != null) cfgs.Add(c.Name); } catch { }
                foreach (string cfg in cfgs)
                {
                    ICustomPropertyManager pm = doc.Extension.get_CustomPropertyManager(cfg); string[] names = pm == null ? null : pm.GetNames() as string[];
                    o.Add("Custom properties (" + (cfg == "" ? "document" : "configuration " + cfg) + "): " + (names == null ? 0 : names.Length));
                    if (names != null) foreach (string nm in names) { string val, res; bool was; pm.Get5(nm, false, out val, out res, out was); o.Add("  " + nm + " = " + val + (res != val ? "  -> " + res : "")); }
                }
                if (doc.GetType() == 1) { try { string db; string mat = ((IPartDoc)doc).GetMaterialPropertyName2("", out db); o.Add("Material: " + (string.IsNullOrEmpty(mat) ? "(none)" : mat)); } catch { } }
            }

            if (sec.Contains("configurations"))
            {
                string[] names = doc.GetConfigurationNames() as string[]; string act = ""; try { act = doc.ConfigurationManager.ActiveConfiguration.Name; } catch { }
                o.Add("Configurations: " + (names == null ? 0 : names.Length)); if (names != null) foreach (string n in names) o.Add("  " + n + (n == act ? " (active)" : ""));
            }

            // D6: each selected object with what it is, the Pick call that selects it again, and the owner feature's outline line
            if (sec.Contains("selection")) foreach (string line in SelectionLines(doc)) o.Add(line);

            if (sec.Contains("components"))
            {
                if (doc.GetType() != 2) o.Add("Components: not an assembly.");
                else
                {
                    // X3: the library's assembly read-back (lib/AsmRead.cs, out of process and read-only): each component with its file,
                    // fixed or floating, placement and position; each mate with its entities, value, binding and status; the linked
                    // equation file. When it fails, the plain component list below still says what is in the assembly.
                    List<string> asmLines = null; string why = null; StringBuilder ao = new StringBuilder();
                    try { asmLines = WithLib(doc, ao, delegate { return SwLib.AsmRead.Lines(doc); }); }
                    catch (SwLib.__ScriptFail e) { why = e.Message; }
                    catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; why = Sw.Describe(e); }
                    o.Add("Assembly read-back (components, mates, linked equation file):");
                    if (asmLines != null) foreach (string line in asmLines) o.Add(line);
                    foreach (string line in ao.ToString().Split('\n')) if (line.Trim() != "") o.Add(line.TrimEnd('\r'));
                    if (asmLines == null)
                    {
                        o.Add("  (the read-back failed: " + (why ?? "no lines").TrimEnd('.', ' ') + "; the plain component list follows)");
                        object[] comps = ((IAssemblyDoc)doc).GetComponents(false) as object[]; o.Add("Components: " + (comps == null ? 0 : comps.Length));
                        if (comps != null) foreach (object co in comps) { IComponent2 c = (IComponent2)co; o.Add("  " + c.Name2 + (c.IsSuppressed() ? " SUPPRESSED" : "") + "  " + c.GetPathName()); }
                    }
                }
            }

            if (sec.Contains("drawing"))
            {
                if (doc.GetType() != 3) o.Add("Drawing: not a drawing.");
                else
                {
                    IDrawingDoc dr = (IDrawingDoc)doc; string[] names = dr.GetSheetNames() as string[]; string cur = ""; try { cur = ((ISheet)dr.GetCurrentSheet()).GetName(); } catch { }
                    if (names != null) foreach (string n in names)
                    {
                        ISheet sh = dr.get_Sheet(n); double w = 0, h = 0; try { sh.GetSize(ref w, ref h); } catch { }
                        o.Add("Sheet '" + n + "'" + (n == cur ? " (current)" : "") + " " + Measure.N(w * 1000) + " x " + Measure.N(h * 1000) + " mm");
                        object[] vs = sh.GetViews() as object[];
                        if (vs != null) foreach (object vo in vs)
                        {
                            IView v = (IView)vo; double[] ol = v.GetOutline() as double[]; string model = ""; try { model = Path.GetFileName(v.GetReferencedModelName() ?? ""); } catch { }
                            o.Add("  view '" + v.Name + "' type " + (Enum.GetName(typeof(swDrawingViewTypes_e), v.Type) ?? v.Type.ToString()).Replace("swDrawing", "") + " scale " + Measure.N(v.ScaleDecimal) + " model " + model
                                + (ol != null ? " outline (" + Measure.N(ol[0] * 1000) + ", " + Measure.N(ol[1] * 1000) + ")-(" + Measure.N(ol[2] * 1000) + ", " + Measure.N(ol[3] * 1000) + ") mm" : "") + " dimensions " + v.GetDisplayDimensionCount());
                        }
                    }
                }
            }
            if (o.Dropped > 0) o.Sb.Append("... " + o.Dropped + " more lines not shown (raise max_lines or use the feature filter)\n");
            return new ToolResult().Text(o.Sb.ToString());
        }

        // ---------------------------------------------------------------- inspect: outline, sketches, selection (docs/DESIGN.md D4, D6, D9)
        // Out of process and read-only: nothing is selected, opened or written, so these run on the user's own files too.
        static bool IsSketchType(string t) { return t == "ProfileFeature" || t == "3DProfileFeature"; }
        static string TypeOf(IFeature f) { try { return f.GetTypeName2() ?? ""; } catch { return ""; } }
        static string NameOf(IFeature f) { try { return f.Name ?? ""; } catch { return ""; } }
        static int IdOf(IFeature f) { try { return f.GetID(); } catch { return 0; } }
        static string NameList(List<IFeature> fs) { List<string> n = new List<string>(); foreach (IFeature f in fs) n.Add("'" + NameOf(f) + "'"); return string.Join(", ", n.ToArray()); }

        // A member through IDispatch, for API members this build has not probed; null when the object does not have it.
        static object LateGet(object o, string property)
        {
            if (o == null) return null;
            try { return o.GetType().InvokeMember(property, System.Reflection.BindingFlags.GetProperty, null, o, null); } catch { return null; }
        }
        static object LateCall(object o, string method, params object[] args)
        {
            if (o == null) return null;
            try { return o.GetType().InvokeMember(method, System.Reflection.BindingFlags.InvokeMethod, null, o, args.Length == 0 ? null : args); } catch { return null; }
        }

        // M2: case, spaces and underscores are folded, so rib_left, Rib Left and rib left all name 'Rib left'.
        static string Fold(string s)
        {
            StringBuilder b = new StringBuilder();
            foreach (char ch in s ?? "") if (ch != ' ' && ch != '_') b.Append(char.ToLowerInvariant(ch));
            return b.ToString();
        }

        // Features named like text, in definition order: the exact folded name first (exact true), else names that contain the folded
        // text. sketchesOnly: sketches only; otherwise any feature but the system folders.
        static List<IFeature> FindLoose(IModelDoc2 doc, string text, bool sketchesOnly, out bool exact)
        {
            string want = Fold(text); List<IFeature> same = new List<IFeature>(), part = new List<IFeature>();
            if (want != "")
                Measure.Walk(doc, delegate(IFeature f, int depth)
                {
                    string ty = TypeOf(f);
                    if (sketchesOnly ? !IsSketchType(ty) : Measure.Hidden(ty)) return;
                    string nm = Fold(NameOf(f));
                    if (nm == want) same.Add(f); else if (nm.IndexOf(want, StringComparison.Ordinal) >= 0) part.Add(f);
                });
            exact = same.Count > 0;
            if (same.Count > 1)
            {
                // 'Bend fillet' and 'Bend_fillet' fold alike: the name as typed (case aside) picks one of them
                List<IFeature> typed = new List<IFeature>();
                foreach (IFeature sf in same) if (string.Equals(NameOf(sf).Trim(), (text ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) typed.Add(sf);
                if (typed.Count == 1) return typed;
            }
            return exact ? same : part;
        }

        // The one feature (or sketch) named like text; null with the reason in err when there is none or more than one (all are named).
        static IFeature FindOne(IModelDoc2 doc, string text, bool sketchesOnly, out string err)
        {
            err = null; bool exact; List<IFeature> hits = FindLoose(doc, text, sketchesOnly, out exact); string what = sketchesOnly ? "sketch" : "feature";
            if (hits.Count == 1) return hits[0];
            if (hits.Count == 0) err = "No " + what + " is named like '" + text + "' (case, spaces and underscores are ignored).";
            else err = "'" + text + "' matches " + hits.Count + " " + what + (sketchesOnly ? "es" : "s") + ": " + NameList(hits) + ". Give the full name.";
            return null;
        }

        // What the outline needs once per call: equation links, every dimension's axis tag, sketch transforms and dimension entities.
        class OCtx
        {
            public IModelDoc2 Doc;
            public Dictionary<string, string> Links;                                                                  // "depth@Bracket" -> "\"width\""
            public Dictionary<string, string> Tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);  // "leg_b@L profile" -> "[Y]"
            public Dictionary<string, SwLib.SkXf> Xf = new Dictionary<string, SwLib.SkXf>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, Dictionary<string, object[]>> Ents = new Dictionary<string, Dictionary<string, object[]>>(StringComparer.OrdinalIgnoreCase);
            public HashSet<int> Known;                                                                                // null: no record
            public Dictionary<string, string> Notes;                                                                  // C10: feature -> note (comments)
        }

        // The feature ids this server recorded after its last call on the document (D5b; src/Changes.cs gives the body); a feature not
        // among them was added in SOLIDWORKS and is marked (new). With no body in any file the call is compiled away and nothing is marked.
        static partial void Outline_KnownIds(IModelDoc2 doc, ref HashSet<int> ids);

        static OCtx OutlineContext(IModelDoc2 doc)
        {
            OCtx c = new OCtx(); c.Doc = doc;
            try { c.Links = WithLib(doc, new StringBuilder(), delegate { return SwLib.Ft.DimLinks(); }); }
            catch (Exception ex) { if (Sw.LooksDead(ex) || Sw.ServerFault(ex)) throw; }
            if (c.Links == null) c.Links = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try { c.Notes = WithLib(doc, new StringBuilder(), delegate { return SwLib.Ft.Notes(); }); }
            catch (Exception ex) { if (Sw.LooksDead(ex) || Sw.ServerFault(ex)) throw; }
            HashSet<int> known = null; Outline_KnownIds(doc, ref known); c.Known = known;
            Measure.Walk(doc, delegate(IFeature f, int depth)
            {
                string type = TypeOf(f); if (Measure.Hidden(type)) return;
                string name = NameOf(f); int linear = 0, guard = 0;
                IDisplayDimension dd = null; try { dd = f.GetFirstDisplayDimension() as IDisplayDimension; } catch { }
                while (dd != null && guard++ < 2000)
                {
                    try
                    {
                        IDimension d = dd.GetDimension2(0); string[] p = d == null ? new string[0] : ShortName(d.FullName).Split('@');
                        if (p.Length == 2 && string.Equals(p[1], name, StringComparison.OrdinalIgnoreCase) && !c.Tags.ContainsKey(p[0] + "@" + p[1]))
                        {
                            int pt = -1; try { pt = d.GetType(); } catch { }
                            c.Tags[p[0] + "@" + p[1]] = DimTag(c, f, type, dd, d, pt == 0 ? linear : -1);
                            if (pt == 0) linear++;
                        }
                    }
                    catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
                    try { dd = f.GetNextDisplayDimension(dd) as IDisplayDimension; } catch { dd = null; }
                }
            });
            return c;
        }

        // The model axis a dimension measures along (D4): [X], [Y] or [Z]; [in plane] for an oblique length in a sketch; [Ø], [R], [ang]
        // and [n] for diameters, radii, angles and counts; [wall] and [chamfer] for thicknesses and chamfer sizes; [?] when it cannot be
        // told. linearIndex: the dimension's place among the feature's own lengths (a pattern's first length is direction 1).
        static string DimTag(OCtx c, IFeature f, string type, IDisplayDimension dd, IDimension d, int linearIndex)
        {
            int pt = -1, t2 = 0; try { pt = d.GetType(); } catch { } try { t2 = dd.Type2; } catch { }   // swDimensionParamType_e; swDimensionType_e
            if (pt == 2) return "[n]";
            if (pt == 1 || t2 == 3) return "[ang]";
            if (t2 == 6) return "[\u00D8]";
            if (t2 == 5) return "[R]";
            if (IsSketchType(type)) return SketchDimTag(c, f, d, t2);
            if (type.IndexOf("Fillet", StringComparison.OrdinalIgnoreCase) >= 0) return "[R]";
            if (type.IndexOf("Chamfer", StringComparison.OrdinalIgnoreCase) >= 0) return "[chamfer]";
            if (type == "Shell") return "[wall]";
            if (type == "RefPlane") return AxisTag(EntityDirection(f), "[?]");
            object def = null; try { if (type != "RefAxis") def = f.GetDefinition(); } catch { }
            IExtrudeFeatureData2 ex = def as IExtrudeFeatureData2;
            if (ex != null)
            {
                // a thin feature's wall is not along the sketch normal; depth, depth2 and the start offset are (P19)
                try
                {
                    if (ex.IsThinFeature())
                    {
                        double v = ((double[])d.GetSystemValue3(1, null))[0]; object w1 = LateCall(ex, "GetWallThickness", true), w2 = LateCall(ex, "GetWallThickness", false);
                        if ((w1 is double && Math.Abs(v - (double)w1) < 1e-9) || (w2 is double && Math.Abs(v - (double)w2) < 1e-9)) return "[wall]";
                    }
                }
                catch { }
                SwLib.SkXf x = XfFor(c, f); return x == null ? "[?]" : AxisTag(x.Axis(2), "[?]");
            }
            if (def is IRevolveFeatureData2) return "[wall]";   // a revolve's only length is a thin wall
            if (type == "LPattern" && linearIndex >= 0)
            {
                double[] v = EntityDirection(LateGet(def, linearIndex == 0 ? "D1Axis" : "D2Axis"));
                return v == null ? "[?]" : AxisTag(v, "[along " + SwLib.SkXf.AxisName(Unit(v)) + "]");
            }
            return "[?]";
        }

        static double[] Unit(double[] v)
        {
            if (v == null || v.Length < 3) return new double[] { 0, 0, 0 };
            double l = Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]); if (!(l > 1e-12)) return v;
            double[] r = new double[3]; for (int i = 0; i < 3; i++) { r[i] = v[i] / l; if (Math.Abs(r[i]) < 1e-9) r[i] = 0; if (Math.Abs(Math.Abs(r[i]) - 1) < 1e-9) r[i] = Math.Sign(r[i]); }
            return r;
        }

        // [X], [Y] or [Z] when v lies along a model axis (either sense, within 0.08 degrees), else otherwise.
        static string AxisTag(double[] v, string otherwise)
        {
            if (v == null || v.Length < 3) return otherwise;
            double l = Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]); if (!(l > 1e-12)) return otherwise;
            string[] n = { "[X]", "[Y]", "[Z]" };
            for (int i = 0; i < 3; i++) if (Math.Abs(v[i]) / l > 1 - 1e-6) return n[i];
            return otherwise;
        }

        // A model direction from a plane (its normal), an axis, a straight edge or sketch line, or a planar face (its normal); null otherwise.
        static double[] EntityDirection(object o)
        {
            if (o == null) return null;
            try
            {
                IFeature f = o as IFeature; if (f != null) { string ft = TypeOf(f); if (ft == "RefPlane" || ft == "RefAxis") o = f.GetSpecificFeature2(); }
                IRefPlane rp = o as IRefPlane; if (rp != null) { double[] t = ((MathTransform)rp.Transform).ArrayData as double[]; return new double[] { t[6], t[7], t[8] }; }
                IRefAxis ra = o as IRefAxis; if (ra != null) { double[] p = ra.GetRefAxisParams() as double[]; return new double[] { p[3] - p[0], p[4] - p[1], p[5] - p[2] }; }
                IEdge e = o as IEdge; if (e != null) { ICurve cu = e.GetCurve() as ICurve; if (cu == null || !cu.IsLine()) return null; double[] lp = cu.LineParams as double[]; return new double[] { lp[3], lp[4], lp[5] }; }
                IFace2 fa = o as IFace2; if (fa != null) { ISurface s = fa.GetSurface() as ISurface; return s != null && s.IsPlane() ? fa.Normal as double[] : null; }
                ISketchSegment sg = o as ISketchSegment;
                if (sg != null && sg.GetType() == 0)
                {
                    ISketchLine l = (ISketchLine)sg; ISketchPoint a = (ISketchPoint)l.GetStartPoint2(), b = (ISketchPoint)l.GetEndPoint2(); ISketch sk = sg.GetSketch() as ISketch;
                    if (sk == null || sk.Is3D()) return new double[] { b.X - a.X, b.Y - a.Y, b.Z - a.Z };
                    SwLib.SkXf x = new SwLib.SkXf(sk); double[] pa = x.ToModel(a.X * 1000, a.Y * 1000), pb = x.ToModel(b.X * 1000, b.Y * 1000);
                    return new double[] { pb[0] - pa[0], pb[1] - pa[1], pb[2] - pa[2] };
                }
            }
            catch (Exception ex) { if (Sw.LooksDead(ex) || Sw.ServerFault(ex)) throw; }
            return null;
        }

        static List<IFeature> SubSketches(IFeature f)
        {
            List<IFeature> r = new List<IFeature>(); IFeature s = null; try { s = f.GetFirstSubFeature() as IFeature; } catch { }
            int guard = 0;
            while (s != null && guard++ < 500) { if (IsSketchType(TypeOf(s))) r.Add(s); try { s = s.GetNextSubFeature() as IFeature; } catch { s = null; } }
            return r;
        }

        // The 2D sketch a feature is made from (itself, an absorbed sketch, else a parent sketch) as a transform; null for none or 3D.
        static SwLib.SkXf XfFor(OCtx c, IFeature f)
        {
            IFeature sk = IsSketchType(TypeOf(f)) ? f : null;
            if (sk == null) { List<IFeature> subs = SubSketches(f); if (subs.Count > 0) sk = subs[0]; }
            if (sk == null)
            {
                object[] ps = null; try { ps = f.GetParents() as object[]; } catch { }
                if (ps != null) foreach (object o in ps) { IFeature p = o as IFeature; if (p != null && IsSketchType(TypeOf(p))) { sk = p; break; } }
            }
            if (sk == null || TypeOf(sk) != "ProfileFeature") return null;
            string key = NameOf(sk); SwLib.SkXf x;
            if (c.Xf.TryGetValue(key, out x)) return x;
            try { x = new SwLib.SkXf((ISketch)sk.GetSpecificFeature2()); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; x = null; }
            c.Xf[key] = x; return x;
        }

        // A sketch dimension: horizontal and vertical ones through the sketch transform (SkXf); aligned ones from what they measure (a line's
        // two ends, two points, a point and a line, two parallel lines, a point and a plane); else IDimension.DimensionLineDirection (P22).
        static string SketchDimTag(OCtx c, IFeature f, IDimension d, int t2)
        {
            ISketch sk = null; try { sk = f.GetSpecificFeature2() as ISketch; } catch { }
            if (sk == null) return "[?]";
            bool is3d = false; try { is3d = sk.Is3D(); } catch { }
            SwLib.SkXf x = is3d ? null : XfFor(c, f);
            if (!is3d && x == null) return "[?]";
            if (!is3d && (t2 == 11 || t2 == 7)) return AxisTag(x.Axis(0), "[in plane]");   // horizontal linear, horizontal ordinate
            if (!is3d && (t2 == 12 || t2 == 8)) return AxisTag(x.Axis(1), "[in plane]");   // vertical linear, vertical ordinate
            if (t2 == 4) return "[arc]";                                                    // arc length
            object[] es = DimEntities(c, f, sk, ShortName(d.FullName));
            double[] v = es == null ? null : MeasuredDirection(sk, x, es);
            if (v == null) v = DimLineDirection(d, x);
            if (v == null) return "[?]";
            return AxisTag(v, is3d ? "[along " + SwLib.SkXf.AxisName(Unit(v)) + "]" : "[in plane]");
        }

        // The entities of a sketch's dimensions (each is one of the sketch's relations, as SkRead reads them), by short name.
        static object[] DimEntities(OCtx c, IFeature skf, ISketch sk, string shortName)
        {
            string key = NameOf(skf); Dictionary<string, object[]> m;
            if (!c.Ents.TryGetValue(key, out m))
            {
                m = new Dictionary<string, object[]>(StringComparer.OrdinalIgnoreCase); c.Ents[key] = m;
                object[] rels = null; try { rels = sk.RelationManager.GetRelations(0) as object[]; } catch { }
                if (rels != null) foreach (object ro in rels)
                {
                    ISketchRelation r = ro as ISketchRelation; if (r == null) continue;
                    try
                    {
                        IDisplayDimension rdd = r.GetDisplayDimension() as IDisplayDimension; IDimension rd = rdd == null ? null : rdd.GetDimension2(0);
                        object[] es = rd == null ? null : r.GetEntities() as object[];
                        if (es != null) m[ShortName(rd.FullName)] = es;
                    }
                    catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
                }
            }
            object[] hit; return m.TryGetValue(shortName, out hit) ? hit : null;
        }

        static string OwnerOf(object sketch) { try { IFeature f = sketch as IFeature; return f == null ? null : f.Name; } catch { return null; } }

        // A point of a dimension's entity in the sketch's own coordinates (mm, z 0), or model mm for a 3D sketch (x null). A point of
        // another sketch goes through both transforms; the origin is the model origin; anything else is read as the sketch's own (P22).
        static double[] SkPoint(ISketch own, SwLib.SkXf x, ISketchPoint p)
        {
            double px = p.X * 1000, py = p.Y * 1000, pz = p.Z * 1000;
            if (x == null) return new double[] { px, py, pz };
            ISketch ps = null; try { ps = p.GetSketch() as ISketch; } catch { }
            string pn = OwnerOf(ps), on = OwnerOf(own);
            if (pn != null && string.Equals(pn, "Origin", StringComparison.OrdinalIgnoreCase)) { double[] q = x.FromModel(0, 0, 0); return new double[] { q[0], q[1], 0 }; }
            if (pn != null && on != null && ps != null && !string.Equals(pn, on, StringComparison.OrdinalIgnoreCase))
            {
                bool other3d = false; try { other3d = ps.Is3D(); } catch { }
                double[] m = other3d ? new double[] { px, py, pz } : new SwLib.SkXf(ps).ToModel(px, py);
                double[] q = x.FromModel(m[0], m[1], m[2]); return new double[] { q[0], q[1], 0 };
            }
            return new double[] { px, py, 0 };
        }

        static double[] ToModelDir(SwLib.SkXf x, double[] d)
        {
            double[] a = x.Axis(0), b = x.Axis(1); return new double[] { d[0] * a[0] + d[1] * b[0], d[0] * a[1] + d[1] * b[1], d[0] * a[2] + d[1] * b[2] };
        }

        // The direction a dimension measures along, from its entities; model terms. null when the entities do not say.
        static double[] MeasuredDirection(ISketch sk, SwLib.SkXf x, object[] es)
        {
            List<double[]> pts = new List<double[]>(), lines = new List<double[]>(), normals = new List<double[]>();
            foreach (object e in es)
            {
                ISketchPoint p = e as ISketchPoint; if (p != null) { pts.Add(SkPoint(sk, x, p)); continue; }
                ISketchSegment s = e as ISketchSegment;
                if (s != null)
                {
                    int t = -1; try { t = s.GetType(); } catch { }
                    if (t == 0) { ISketchLine l = (ISketchLine)s; double[] a = SkPoint(sk, x, (ISketchPoint)l.GetStartPoint2()), b = SkPoint(sk, x, (ISketchPoint)l.GetEndPoint2()); lines.Add(new double[] { a[0], a[1], a[2], b[0], b[1], b[2] }); }
                    else if (t == 1) pts.Add(SkPoint(sk, x, (ISketchPoint)((ISketchArc)s).GetCenterPoint2()));
                    else return null;
                    continue;
                }
                IFeature pf = e as IFeature;
                if (pf != null && x != null && TypeOf(pf) == "RefPlane")
                {
                    double[] n = EntityDirection(pf); if (n == null) return null;
                    double[] ax = x.Axis(0), ay = x.Axis(1); normals.Add(new double[] { n[0] * ax[0] + n[1] * ax[1] + n[2] * ax[2], n[0] * ay[0] + n[1] * ay[1] + n[2] * ay[2], 0 });
                    continue;
                }
                return null; // model geometry: left to the dimension line's direction
            }
            double[] dir = null;
            if (lines.Count == 1 && pts.Count == 0 && normals.Count == 0) dir = new double[] { lines[0][3] - lines[0][0], lines[0][4] - lines[0][1], lines[0][5] - lines[0][2] };
            else if (pts.Count == 2 && lines.Count == 0 && normals.Count == 0) dir = new double[] { pts[1][0] - pts[0][0], pts[1][1] - pts[0][1], pts[1][2] - pts[0][2] };
            else if (lines.Count >= 1 && pts.Count + lines.Count == 2 && normals.Count == 0) dir = Across(lines[0], pts.Count == 1 ? pts[0] : new double[] { lines[1][0], lines[1][1], lines[1][2] });
            else if (normals.Count == 1 && pts.Count + lines.Count == 1) dir = normals[0];
            if (dir == null) return null;
            return x == null ? dir : ToModelDir(x, dir);
        }

        // From the line (a -> b) square to it towards p; for p on the line, the in-plane square of a 2D line.
        static double[] Across(double[] line, double[] p)
        {
            double[] u = { line[3] - line[0], line[4] - line[1], line[5] - line[2] }; double uu = u[0] * u[0] + u[1] * u[1] + u[2] * u[2]; if (!(uu > 1e-18)) return null;
            double[] w = { p[0] - line[0], p[1] - line[1], p[2] - line[2] }; double k = (w[0] * u[0] + w[1] * u[1] + w[2] * u[2]) / uu;
            double[] r = { w[0] - k * u[0], w[1] - k * u[1], w[2] - k * u[2] };
            if (r[0] * r[0] + r[1] * r[1] + r[2] * r[2] > 1e-12) return r;
            return Math.Abs(u[2]) < 1e-12 ? new double[] { -u[1], u[0], 0 } : null;
        }

        // IDimension.DimensionLineDirection, unprobed (P22 prints it): a vector with no z is read as sketch x, y, anything else as model.
        static double[] DimLineDirection(IDimension d, SwLib.SkXf x)
        {
            MathVector mv = LateGet(d, "DimensionLineDirection") as MathVector; if (mv == null) return null;
            double[] v = null; try { v = mv.ArrayData as double[]; } catch { }
            if (v == null || v.Length < 3 || !(Math.Abs(v[0]) + Math.Abs(v[1]) + Math.Abs(v[2]) > 1e-12)) return null;
            return x != null && Math.Abs(v[2]) < 1e-12 ? ToModelDir(x, v) : v;
        }

        // ---- the outline
        static readonly System.Text.RegularExpressions.Regex DimPartRx = new System.Text.RegularExpressions.Regex(@"^([^=;@]+@[^=;]+?) = ", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        static readonly System.Text.RegularExpressions.Regex DimCountRx = new System.Text.RegularExpressions.Regex(@"^\d+ dimensions?$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        // D2's line (lib/FtRead.cs) with the axis tag after each of the feature's own dimensions. For a sketch the dimension count is
        // dropped: its dimensions follow by name.
        static string TaggedDescribe(OCtx c, IFeature f, bool isSketch)
        {
            string d;
            try { d = WithLib(c.Doc, new StringBuilder(), delegate { return SwLib.Ft.Describe(f, c.Links, false); }); }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; return "(not read: " + e.Message + ")"; }
            if (string.IsNullOrEmpty(d)) return "";
            List<string> keep = new List<string>();
            foreach (string part in d.Split(new string[] { "; " }, StringSplitOptions.None))
            {
                if (isSketch && DimCountRx.IsMatch(part)) continue;
                System.Text.RegularExpressions.Match m = DimPartRx.Match(part); string tag;
                keep.Add(m.Success && c.Tags.TryGetValue(m.Groups[1].Value.Trim(), out tag) ? part + " " + tag : part);
            }
            return string.Join("; ", keep.ToArray());
        }

        // A sketch's own dimensions as "leg_a = 60 mm = \"leg_a\" [X]", joined with ", ".
        static string SketchDims(OCtx c, IFeature sk)
        {
            List<string> r = new List<string>(); string name = NameOf(sk); int guard = 0;
            IDisplayDimension dd = null; try { dd = sk.GetFirstDisplayDimension() as IDisplayDimension; } catch { }
            while (dd != null && guard++ < 2000)
            {
                try
                {
                    IDimension d = dd.GetDimension2(0); string sn = d == null ? "" : ShortName(d.FullName); string[] p = sn.Split('@');
                    if (d != null && p.Length == 2 && string.Equals(p[1], name, StringComparison.OrdinalIgnoreCase)) r.Add(p[0] + " = " + DimValueText(c, dd, d, sn));
                }
                catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
                try { dd = sk.GetNextDisplayDimension(dd) as IDisplayDimension; } catch { dd = null; }
            }
            return string.Join(", ", r.ToArray());
        }

        // "40 mm = \"leg_b\" [Y]": value, link (or reference) and axis tag of one dimension.
        static string DimValueText(OCtx c, IDisplayDimension dd, IDimension d, string sn)
        {
            bool ang; double v = SwLib.SkRead.DimValue(d, dd, out ang); int pt = 0, drv = 0; try { pt = d.GetType(); } catch { } try { drv = d.DrivenState; } catch { }
            string link, tag, t = SwLib.Ctx.N(v) + (pt == 2 ? "" : ang ? " deg" : " mm");
            if (c.Links.TryGetValue(sn, out link)) t += " = " + link; else if (drv == 1) t += " (reference)";
            if (c.Tags.TryGetValue(sn, out tag)) t += " " + tag;
            return t;
        }

        // The type as the outline shows it: the Instant3D type ICE (every cut, and bosses after the first) read through GetTypeName.
        static string ShownType(IFeature f, string type)
        {
            if (type != "ICE") return type;
            string old = LateCall(f, "GetTypeName") as string;
            return string.IsNullOrEmpty(old) || old == "ICE" ? type : old;
        }

        // One feature's outline line: name, type, marks, D2 with axis tags, then the dimensions of the sketch it is made from.
        static string OutlineLine(OCtx c, IFeature f)
        {
            string type = TypeOf(f), name = NameOf(f); bool isSk = IsSketchType(type); int id = IdOf(f);
            StringBuilder b = new StringBuilder("  " + name + " [" + ShownType(f, type) + "]");
            if (c.Known != null && id != 0 && !c.Known.Contains(id)) b.Append(" (new)");
            if (SwLib.Sk.DefaultFeatureName.IsMatch(name)) b.Append(" (default name)");
            try { bool[] sup = f.IsSuppressed2(1, null) as bool[]; if (sup != null && sup.Length > 0 && sup[0]) b.Append(" (suppressed)"); } catch { }
            try { bool warn; int code = f.GetErrorCode2(out warn); if (code != 0) b.Append((warn ? " warning: " : " ERROR: ") + Measure.ErrorName(code)); } catch { }
            string how = TaggedDescribe(c, f, isSk); if (how != "") b.Append(" " + how);
            string noteText; if (c.Notes != null && c.Notes.TryGetValue(name, out noteText)) b.Append("; note: \"" + noteText + "\"");
            if (isSk) { string dims = SketchDims(c, f); if (dims != "") b.Append("; " + dims); }
            else foreach (IFeature sk in SubSketches(f))
            {
                string dims = SketchDims(c, sk); if (dims != "") b.Append("; " + dims);
                int st = 0; try { st = ((ISketch)sk.GetSpecificFeature2()).GetConstrainedStatus(); } catch { }
                if (st != 3 && st != 0) b.Append("; sketch '" + NameOf(sk) + "' " + SwLib.SkRead.StatusName(st));
            }
            return b.ToString();
        }

        // The tree as the outline shows it, top level in GetNextFeature order: a sketch at the feature that absorbed it, the default
        // planes and the origin on one line, a user folder (FtrFolder) on one line with its count and contents.
        static List<string> FeatureOutline(OCtx c)
        {
            List<string> o = new List<string>(); List<IFeature> top = new List<IFeature>();
            IFeature f = c.Doc.FirstFeature() as IFeature; int guard = 0;
            while (f != null && guard++ < 20000) { top.Add(f); try { f = f.GetNextFeature() as IFeature; } catch { f = null; } }
            HashSet<int> absorbed = new HashSet<int>(), inFolder = new HashSet<int>();
            foreach (IFeature t in top) if (!IsSketchType(TypeOf(t))) foreach (IFeature s in SubSketches(t)) absorbed.Add(IdOf(s));
            Dictionary<int, List<IFeature>> folders = FolderMap(top);
            foreach (List<IFeature> l in folders.Values) foreach (IFeature x in l) inFolder.Add(IdOf(x));
            List<string> refs = new List<string>(); int refsAt = -1;
            for (int i = 0; i < top.Count; i++)
            {
                IFeature t = top[i]; string type = TypeOf(t), name = NameOf(t); int id = IdOf(t);
                if (type == "FtrFolder")
                {
                    List<IFeature> inside; if (!folders.TryGetValue(id, out inside)) continue;   // an end marker, or a folder read as empty twice
                    List<string> names = new List<string>();
                    foreach (IFeature x in inside)
                    {
                        string xt = TypeOf(x);
                        if (Measure.Hidden(xt) || (IsSketchType(xt) && absorbed.Contains(IdOf(x)))) continue;
                        names.Add(NameOf(x));
                    }
                    o.Add("  [folder] " + name + ": " + names.Count + (names.Count == 1 ? " item" : " items") + (names.Count > 0 ? " (" + string.Join(", ", names.ToArray()) + ")" : ""));
                    continue;
                }
                if (Measure.Hidden(type) || inFolder.Contains(id) || absorbed.Contains(id)) continue;
                if (type == "OriginProfileFeature" || (type == "RefPlane" && IsStandardPlane(t))) { refs.Add(name); if (refsAt < 0) { refsAt = o.Count; o.Add(""); } continue; }
                o.Add(OutlineLine(c, t));
            }
            if (refsAt >= 0) o[refsAt] = "  " + string.Join(", ", refs.ToArray()) + " [reference]";
            return o;
        }

        // A default plane: no parents and no dimensions of its own.
        static bool IsStandardPlane(IFeature p)
        {
            try { object[] ps = p.GetParents() as object[]; if (ps != null && ps.Length > 0) return false; return p.GetFirstDisplayDimension() == null; } catch { return false; }
        }

        // Each user folder's features, by the folder's id: the features between the folder and its end marker (GetNextFeature lists them
        // there; P35), the folder's own sub-features (lib/Track.cs enters them), and IFeature.GetOwnerFeature for anything outside a
        // folder (P35: it gives no folder for a filed feature). A folder's end marker is a second FtrFolder entry named
        // '<first default name>___EndTag___' (P35: 'Folder1___EndTag___', then 'Folder1___EndTag___0').
        static Dictionary<int, List<IFeature>> FolderMap(List<IFeature> top)
        {
            Dictionary<int, List<IFeature>> m = new Dictionary<int, List<IFeature>>(); Dictionary<int, HashSet<int>> seen = new Dictionary<int, HashSet<int>>();
            List<int> order = new List<int>();
            foreach (IFeature t in top)
            {
                if (TypeOf(t) != "FtrFolder") continue;
                int fid = IdOf(t); m[fid] = new List<IFeature>(); seen[fid] = new HashSet<int>(); order.Add(fid);
                IFeature s = null; try { s = t.GetFirstSubFeature() as IFeature; } catch { }
                int guard = 0;
                while (s != null && guard++ < 5000) { if (seen[fid].Add(IdOf(s))) m[fid].Add(s); try { s = s.GetNextSubFeature() as IFeature; } catch { s = null; } }
            }
            if (order.Count == 0) return m;
            List<int> open = new List<int>();
            foreach (IFeature t in top)
            {
                if (TypeOf(t) == "FtrFolder")
                {
                    if (NameOf(t).IndexOf("___EndTag___", StringComparison.OrdinalIgnoreCase) >= 0) { if (open.Count > 0) open.RemoveAt(open.Count - 1); }
                    else open.Add(IdOf(t));
                    continue;
                }
                int fid = 0; bool has = false;
                if (open.Count > 0) { fid = open[open.Count - 1]; has = true; }
                else { IFeature own = LateCall(t, "GetOwnerFeature") as IFeature; if (own != null && TypeOf(own) == "FtrFolder") { fid = IdOf(own); has = true; } }
                if (!has || !m.ContainsKey(fid)) continue;
                if (seen[fid].Add(IdOf(t))) m[fid].Add(t);
            }
            // a folder that owns nothing by either reading: an end marker when an earlier folder owns features; drop it from the map
            List<int> empty = new List<int>(); foreach (int fid in order) if (m[fid].Count == 0) empty.Add(fid);
            foreach (int fid in empty)
            {
                bool marker = false; foreach (int other in order) { if (other == fid) break; if (m.ContainsKey(other) && m[other].Count > 0) marker = true; }
                if (marker || IsEndMarkerName(top, fid)) m.Remove(fid);
            }
            return m;
        }

        static bool IsEndMarkerName(List<IFeature> top, int fid)
        {
            foreach (IFeature t in top) if (IdOf(t) == fid) return NameOf(t).IndexOf("___EndTag___", StringComparison.OrdinalIgnoreCase) >= 0;
            return false;
        }

        // ---- the header: up axis (M1) and the last sw_check health verdict (E1), while the document has not changed since
        static readonly Dictionary<string, KeyValuePair<int, string>> healthSeen = new Dictionary<string, KeyValuePair<int, string>>();
        static string HealthKey(IModelDoc2 doc)
        {
            try { return Changes.KeyOf(doc); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }   // D5b's key for the part
            string t = ""; try { t = doc.GetTitle() ?? ""; } catch { }
            return "#" + Sw.Pid + "|" + t.ToLowerInvariant();
        }
        // sw_check health (src/CheckHealth.cs) records the verdict of a whole-part check here, with the document's update stamp.
        internal static void HealthSeen(IModelDoc2 doc, string verdict)
        {
            int stamp = 0; try { stamp = doc.GetUpdateStamp(); } catch { }
            lock (healthSeen) healthSeen[HealthKey(doc)] = new KeyValuePair<int, string>(stamp, verdict);
        }
        static string HealthText(IModelDoc2 doc)
        {
            KeyValuePair<int, string> h; bool had; lock (healthSeen) had = healthSeen.TryGetValue(HealthKey(doc), out h);
            if (!had) return "health not run";
            int stamp = 0; try { stamp = doc.GetUpdateStamp(); } catch { }
            return stamp == h.Key ? h.Value : "health not run since the last change (" + h.Value + " before it)";
        }

        static string OutlineHeader(IModelDoc2 doc)
        {
            string up = null;
            try { double[] ax = WithLib(doc, new StringBuilder(), delegate { return SwLib.Part.Axes(doc, "Print"); }); up = SwLib.SkXf.AxisName(new double[] { ax[6], ax[7], ax[8] }); }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
            return "Outline of " + doc.GetTitle() + ": up = " + (up ?? "+Y (assumed: no 'Print' coordinate system)") + "; " + HealthText(doc) + ".";
        }

        static string ParOutline(OCtx c, SwLib.ParInfo p)
        {
            string v = SwLib.Ctx.N(p.Value) + p.Unit, e = (p.Expression ?? "").Trim();
            StringBuilder b = new StringBuilder(p.Name + " = " + (p.IsPlain() ? v : e + " = " + v));
            List<string> d = new List<string>();
            foreach (string dn in p.Drives) { string tag; d.Add(dn + (c.Tags.TryGetValue(ShortName(dn), out tag) ? " " + tag : "")); }
            b.Append(d.Count > 0 ? " -> " + string.Join(", ", d.ToArray()) : " -> nothing");
            if (p.UsedBy.Count > 0) b.Append("; used in " + string.Join(", ", p.UsedBy.ToArray()));
            return b.ToString();
        }

        // D4: header, parameters (value, what each drives, its axis), then the features. feature: one feature's line and the D1 block of
        // its sketch instead. null (with err) when feature names no feature or more than one.
        static List<string> OutlineLines(IModelDoc2 doc, string feature, out string err)
        {
            err = null; List<string> o = new List<string>();
            if (doc.GetType() != 1) { o.Add("Outline: parts only; the active document is " + (doc.GetType() == 2 ? "an assembly" : "a drawing") + "."); return o; }
            OCtx c = OutlineContext(doc);
            if (feature != "")
            {
                IFeature hit = FindOne(doc, feature, false, out err); if (hit == null) return null;
                o.Add(OutlineLine(c, hit));
                List<IFeature> sks = new List<IFeature>();
                if (IsSketchType(TypeOf(hit))) sks.Add(hit);
                else
                {
                    sks.AddRange(SubSketches(hit));
                    if (sks.Count == 0)
                    {
                        object[] ps = null; try { ps = hit.GetParents() as object[]; } catch { }
                        if (ps != null) foreach (object x in ps) { IFeature p = x as IFeature; if (p != null && IsSketchType(TypeOf(p))) sks.Add(p); }
                    }
                }
                foreach (IFeature sk in sks)
                {
                    try { foreach (string line in SwLib.SkRead.Describe(doc, sk, false)) o.Add("  " + line); }
                    catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; o.Add("  Sketch '" + NameOf(sk) + "': not read (" + Sw.Describe(e) + ")."); }
                }
                return o;
            }
            o.Add(OutlineHeader(doc));
            List<SwLib.ParInfo> pars = null;
            try { pars = WithLib(doc, new StringBuilder(), delegate { return SwLib.ParRead.List(); }); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
            if (pars == null || pars.Count == 0) o.Add("Parameters: none.");
            else { o.Add("Parameters (" + pars.Count + "):"); foreach (SwLib.ParInfo p in pars) o.Add("  " + ParOutline(c, p)); }
            o.Add("Features (tree order; a feature's own dimensions, then its sketch's):");
            o.AddRange(FeatureOutline(c));
            return o;
        }

        // ---- D9: one line per sketch in tree order, from lib/Track.cs (Track.Sketch, the fingerprint D5a shares)
        static List<string> SketchesLines(IModelDoc2 doc)
        {
            List<string> o = new List<string>(); List<IFeature> sks = new List<IFeature>();
            Measure.Walk(doc, delegate(IFeature f, int depth) { if (IsSketchType(TypeOf(f))) sks.Add(f); });
            o.Add("Sketches: " + sks.Count);
            foreach (IFeature sf in sks)
            {
                IFeature one = sf;
                try { SwLib.SketchPrint p = WithLib(doc, new StringBuilder(), delegate { return SwLib.Track.Sketch(doc, one); }); o.Add("  " + SketchPrintLine(doc, p)); }
                catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; o.Add("  " + NameOf(sf) + ": not read (" + Sw.Describe(e) + ")"); }
            }
            return o;
        }

        // "Sketch5 (default name) on Front Plane, not used, UNDER DEFINED, 6 segments, 1 open chain"
        static string SketchPrintLine(IModelDoc2 doc, SwLib.SketchPrint p)
        {
            string name = p.Name ?? "?"; StringBuilder b = new StringBuilder(name);
            if (SwLib.Sk.DefaultFeatureName.IsMatch(name)) b.Append(" (default name)");
            string plane = (p.Plane ?? "").Trim(); if (plane.StartsWith("on ", StringComparison.Ordinal)) plane = plane.Substring(3);
            string used = (p.UsedBy ?? "").Trim();
            b.Append((p.Is3D ? " (3D)" : " on " + (plane == "" ? "?" : plane)) + ", " + (used == "" || used.StartsWith("not used", StringComparison.OrdinalIgnoreCase) ? "not used" : used.StartsWith("used by", StringComparison.OrdinalIgnoreCase) ? used : "used by " + used));
            b.Append(", " + (string.IsNullOrEmpty(p.Status) ? "status not read" : p.Status) + ", " + p.Segments + (p.Segments == 1 ? " segment" : " segments"));
            string contours = p.ContourText(); if (contours != "") b.Append(", " + contours);
            if (p.Rough) b.Append(", kept as a rough sketch");
            string w = SwLib.SkRead.Waiver(doc, name); if (w != null) b.Append(", waiver: " + w);
            if (p.Hidden) b.Append(", hidden");
            if (p.OpenForEditing) b.Append(", OPEN FOR EDITING");
            return b.ToString();
        }

        // ---- D6: the selection
        static List<IFace2> SolidFaces(IModelDoc2 doc)
        {
            List<IFace2> r = new List<IFace2>(); IPartDoc part = doc as IPartDoc; if (part == null) return r;
            object[] bs = part.GetBodies2(0, true) as object[];   // visible solid bodies: the ones Pick searches
            if (bs != null) foreach (object b in bs) { object[] fs = ((IBody2)b).GetFaces() as object[]; if (fs != null) foreach (object x in fs) r.Add((IFace2)x); }
            return r;
        }

        static bool SameEnt(object a, object b)
        {
            if (a == null || b == null) return false; if (ReferenceEquals(a, b)) return true;
            try { return Sw.App.IsSame(a, b) == 1; } catch { return false; }
        }

        // A point well inside a face (model mm): the centre of its largest display triangle, put back on the surface; else the point of
        // the face nearest its box centre.
        static double[] FacePoint(IFace2 f)
        {
            try
            {
                float[] t = f.GetTessTriangles(true) as float[];
                if (t != null && t.Length >= 9)
                {
                    int best = 0; double bestA = -1;
                    for (int i = 0; i + 8 < t.Length; i += 9)
                    {
                        double ux = t[i + 3] - t[i], uy = t[i + 4] - t[i + 1], uz = t[i + 5] - t[i + 2], vx = t[i + 6] - t[i], vy = t[i + 7] - t[i + 1], vz = t[i + 8] - t[i + 2];
                        double cx = uy * vz - uz * vy, cy = uz * vx - ux * vz, cz = ux * vy - uy * vx, ar = cx * cx + cy * cy + cz * cz;
                        if (ar > bestA) { bestA = ar; best = i; }
                    }
                    double px = (t[best] + t[best + 3] + t[best + 6]) / 3.0, py = (t[best + 1] + t[best + 4] + t[best + 7]) / 3.0, pz = (t[best + 2] + t[best + 5] + t[best + 8]) / 3.0;
                    double[] q = f.GetClosestPointOn(px, py, pz) as double[];
                    return q != null && q.Length >= 3 ? new double[] { q[0] * 1000, q[1] * 1000, q[2] * 1000 } : new double[] { px * 1000, py * 1000, pz * 1000 };
                }
            }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
            try
            {
                double[] bx = f.GetBox() as double[]; double[] q = f.GetClosestPointOn((bx[0] + bx[3]) / 2, (bx[1] + bx[4]) / 2, (bx[2] + bx[5]) / 2) as double[];
                return new double[] { q[0] * 1000, q[1] * 1000, q[2] * 1000 };
            }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
            return null;
        }

        // The lib/Pick.cs call that finds this face again: Pick.Face(nx, ny, nz) for the only planar face facing a model axis, else
        // Pick.FaceAt(x, y, z) with a point inside it.
        static string FaceCall(IFace2 f, List<IFace2> all)
        {
            try
            {
                ISurface s = f.GetSurface() as ISurface; double[] n = f.Normal as double[];
                if (s != null && s.IsPlane() && n != null)
                {
                    int axis = -1; for (int k = 0; k < 3; k++) if (Math.Abs(Math.Abs(n[k]) - 1) < 1e-9) axis = k;
                    if (axis >= 0)
                    {
                        int[] u = { 0, 0, 0 }; u[axis] = n[axis] > 0 ? 1 : -1; int same = 0;
                        foreach (IFace2 g in all)
                        {
                            ISurface gs = g.GetSurface() as ISurface; double[] gn = g.Normal as double[];
                            if (gs != null && gs.IsPlane() && gn != null && gn[0] * u[0] + gn[1] * u[1] + gn[2] * u[2] >= 1 - 1e-9) same++;
                        }
                        if (same == 1) return "Pick.Face(" + u[0] + ", " + u[1] + ", " + u[2] + ")";
                    }
                }
            }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
            double[] p = FacePoint(f);
            return p == null ? null : "Pick.FaceAt(" + SwLib.Ctx.N(p[0]) + ", " + SwLib.Ctx.N(p[1]) + ", " + SwLib.Ctx.N(p[2]) + ")";
        }

        static string FaceShort(IFace2 f)
        {
            string k = "face", own = "";
            try
            {
                ISurface s = f.GetSurface() as ISurface;
                if (s != null && s.IsPlane()) k = "planar face facing model " + SwLib.SkXf.AxisName(Unit(f.Normal as double[]));
                else if (s != null && s.IsCylinder()) { double[] cp = s.CylinderParams as double[]; k = "cylindrical face \u00D8" + SwLib.Ctx.N(cp[6] * 2000); }
                IFeature of = f.GetFeature() as IFeature; if (of != null) own = " (" + of.Name + ")";
            }
            catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
            return k + own;
        }

        // The outline line (D4) of the feature that owns each face, once per feature, under a selected face or edge (D6).
        static void AddOwners(List<string> o, OCtx c, IFace2[] faces)
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (IFace2 f in faces)
            {
                IFeature of = null; try { of = f.GetFeature() as IFeature; } catch { }
                if (of != null && seen.Add(NameOf(of))) o.Add("     owner:" + OutlineLine(c, of).Substring(1));
            }
        }

        static List<string> SelectionLines(IModelDoc2 doc)
        {
            List<string> o = new List<string>();
            ISelectionMgr sm = doc.SelectionManager as ISelectionMgr; int n = sm == null ? 0 : sm.GetSelectedObjectCount2(-1);
            o.Add("Selected objects: " + n);
            OCtx c = null; List<IFace2> all = null;
            for (int i = 1; i <= n; i++)
            {
                int t = 0; object so = null; string head = "  " + i + ": ";
                try { t = sm.GetSelectedObjectType3(i, -1); so = sm.GetSelectedObject6(i, -1); } catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; }
                string kind = (Enum.GetName(typeof(swSelectType_e), t) ?? ("type " + t)).Replace("swSel", "").ToLowerInvariant();
                try
                {
                    if (c == null && so != null) c = OutlineContext(doc);
                    IDisplayDimension dd = so as IDisplayDimension;
                    if (dd != null)
                    {
                        IDimension d = dd.GetDimension2(0); string sn = d == null ? "" : ShortName(d.FullName);
                        o.Add(head + (d == null ? "dimension (not read)" : "dimension " + sn + " = " + DimValueText(c, dd, d, sn)));
                        continue;
                    }
                    IFace2 fa = so as IFace2;
                    if (fa != null)
                    {
                        if (all == null) all = SolidFaces(doc);
                        IFace2 face = fa; string desc = WithLib(doc, new StringBuilder(), delegate { return SwLib.Pick.Describe(face); });
                        double[] box = null; try { double[] bx = fa.GetBox() as double[]; if (bx != null) { box = new double[6]; for (int k = 0; k < 6; k++) box[k] = bx[k] * 1000; } } catch { }
                        string call = FaceCall(fa, all);
                        o.Add(head + desc + ", box " + Measure.BoxText(box) + (call != null ? "; select again: " + call : ""));
                        AddOwners(o, c, new IFace2[] { fa });
                        continue;
                    }
                    IEdge ed = so as IEdge;
                    if (ed != null)
                    {
                        if (all == null) all = SolidFaces(doc);
                        IEdge edge = ed; string desc = WithLib(doc, new StringBuilder(), delegate { return SwLib.Pick.Describe(edge); });
                        List<IFace2> two = new List<IFace2>(); object[] adj = null; try { adj = ed.GetTwoAdjacentFaces2() as object[]; } catch { }
                        if (adj != null) foreach (object x in adj) { IFace2 g = x as IFace2; if (g != null) two.Add(g); }
                        List<string> fd = new List<string>(); foreach (IFace2 g in two) fd.Add(FaceShort(g));
                        string call = two.Count == 2 ? EdgeCall(ed, two[0], two[1], all) : null;
                        o.Add(head + desc + (fd.Count > 0 ? ", between the " + string.Join(" and the ", fd.ToArray()) : "") + (call != null ? "; select again: " + call : ""));
                        AddOwners(o, c, two.ToArray());
                        continue;
                    }
                    IVertex vx = so as IVertex;
                    if (vx != null)
                    {
                        double[] p = vx.GetPoint() as double[];
                        if (p == null || p.Length < 3) { o.Add(head + "vertex (SOLIDWORKS gave no point for it)"); continue; }
                        string at = SwLib.Ctx.N(p[0] * 1000) + ", " + SwLib.Ctx.N(p[1] * 1000) + ", " + SwLib.Ctx.N(p[2] * 1000);
                        o.Add(head + "vertex (" + at + "); select again: Pick.Vertex(" + at + ")");
                        continue;
                    }
                    ISketchSegment ss = so as ISketchSegment;
                    if (ss != null)
                    {
                        ISketch sk = ss.GetSketch() as ISketch; bool is3d = false; try { is3d = sk != null && sk.Is3D(); } catch { }
                        o.Add(head + "sketch segment " + SwLib.SkRead.SegId(ss) + " of '" + (OwnerOf(sk) ?? "?") + "': " + SegmentText(ss, is3d) + (is3d ? " (model mm)" : " (sketch mm)"));
                        continue;
                    }
                    ISketchPoint sp = so as ISketchPoint;
                    if (sp != null)
                    {
                        ISketch sk = sp.GetSketch() as ISketch; bool is3d = false; try { is3d = sk != null && sk.Is3D(); } catch { }
                        o.Add(head + "sketch point " + SwLib.SkRead.PtId(sp) + " of '" + (OwnerOf(sk) ?? "?") + "' " + Pt(sp, is3d) + (is3d ? " (model mm)" : " (sketch mm)"));
                        continue;
                    }
                    IFeature sf = so as IFeature;
                    if (sf != null) { o.Add(head + "feature" + OutlineLine(c, sf).Substring(1)); continue; }
                    o.Add(head + kind);
                }
                catch (Exception e) { if (Sw.LooksDead(e) || Sw.ServerFault(e)) throw; o.Add(head + kind + " (not read: " + Sw.Describe(e) + ")"); }
            }
            return o;
        }

        // Pick.EdgesBetween(<face a>, <face b>, 1)[0], or [i] in face a's edge order when the two faces share more than one edge.
        static string EdgeCall(IEdge e, IFace2 a, IFace2 b, List<IFace2> all)
        {
            string ca = FaceCall(a, all), cb = FaceCall(b, all); if (ca == null || cb == null) return null;
            int idx = -1, cnt = 0; object[] es = null; try { es = a.GetEdges() as object[]; } catch { }
            if (es != null) foreach (object x in es)
            {
                IEdge g = x as IEdge; if (g == null) continue;
                object[] gf = null; try { gf = g.GetTwoAdjacentFaces2() as object[]; } catch { }
                bool touches = false; if (gf != null) foreach (object y in gf) if (SameEnt(y, b)) touches = true;
                if (!touches) continue;
                if (SameEnt(g, e)) idx = cnt;
                cnt++;
            }
            if (idx < 0) return null;
            return "Pick.EdgesBetween(" + ca + ", " + cb + (cnt == 1 ? ", 1)[0]" : ")[" + idx + "]");
        }

        // ---------------------------------------------------------------- set dimensions
        static string DocBase(string s)
        {
            s = (s ?? "").Trim().ToLowerInvariant();
            foreach (string x in new string[] { ".part", ".assembly", ".drawing", ".sldprt", ".sldasm", ".slddrw" }) if (s.EndsWith(x, StringComparison.Ordinal)) return s.Substring(0, s.Length - x.Length);
            return s;
        }
        // In an assembly or drawing a dimension name can point into a referenced document (D1@Sketch1@bracket-1@Assem1,
        // D1@Sketch1@bracket.Part). Returns that document when this server did not create it; null when the dimension belongs to
        // the document itself or to a document the server made. A part's dimensions are always its own.
        static IComponent2 GetComponentNamed(IModelDoc2 doc, string name)
        {
            try { return ((IAssemblyDoc)doc).GetComponentByName(name) as IComponent2; } catch { return null; }
        }
        static string ForeignOwner(IModelDoc2 doc, string given, IDimension d)
        {
            int type = doc.GetType(); if (type != 2 && type != 3) return null;
            string own = DocBase(doc.GetTitle());
            if (type == 3) { try { string sh = ((ISheet)((IDrawingDoc)doc).GetCurrentSheet()).GetName().ToLowerInvariant(); if (own.EndsWith(" - " + sh, StringComparison.Ordinal)) own = own.Substring(0, own.Length - sh.Length - 3); } catch { } }
            string full = ""; try { full = d.FullName ?? ""; } catch { }
            string[] gp = given.Split('@'), fp = full.Split('@');
            // Decide ownership by the kind of document the third segment names, not by its base name alone:
            // a drawing and the part it shows usually share a base name (bracket.SLDDRW / bracket.SLDPRT).
            string seg = gp.Length > 2 ? gp[2].Trim() : fp.Length > 2 ? fp[2].Trim() : null;
            if (seg == null) return null;                                   // Name@Feature: the document's own dimension
            string segl = seg.ToLowerInvariant();
            bool segIsAsm = segl.EndsWith(".assembly", StringComparison.Ordinal) || segl.EndsWith(".sldasm", StringComparison.Ordinal);
            bool segIsDrw = segl.EndsWith(".drawing", StringComparison.Ordinal) || segl.EndsWith(".slddrw", StringComparison.Ordinal);
            if (type == 3 && segIsDrw) return null;                         // the drawing's own annotation dimension
            if (type == 2 && segIsAsm && DocBase(seg) == own && GetComponentNamed(doc, seg) == null) return null; // the assembly's own dimension
            string target = seg;
            IModelDoc2 m = null; string tb = DocBase(target);
            if (type == 2) { try { IComponent2 c = ((IAssemblyDoc)doc).GetComponentByName(target) as IComponent2; if (c != null) m = c.GetModelDoc2() as IModelDoc2; } catch { } }
            if (m == null)
            {
                // An open document of that name; for a component instance name (bracket-1) also without the instance number.
                object[] docs = Sw.App.GetDocuments() as object[]; List<IModelDoc2> hits = new List<IModelDoc2>();
                string inst = System.Text.RegularExpressions.Regex.Replace(tb, @"-\d+$", "");
                if (docs != null) foreach (object o in docs) { IModelDoc2 x = (IModelDoc2)o; if (DocBase(x.GetTitle()) == tb) hits.Add(x); }
                if (hits.Count == 0 && docs != null) foreach (object o in docs) { IModelDoc2 x = (IModelDoc2)o; if (DocBase(x.GetTitle()) == inst) hits.Add(x); }
                if (hits.Count == 1) m = hits[0];
            }
            if (m != null && Session.IsCreated(m)) return null;
            string mp = ""; if (m != null) { try { mp = m.GetPathName(); } catch { } }
            return "'" + target + "'" + (m != null ? " (" + m.GetTitle() + (mp != "" ? ", " + mp : "") + ")" : "");
        }

        static ToolResult SetDimensions(Dictionary<string, object> a)
        {
            IModelDoc2 doc = Sw.RequireDoc();
            string refuse = Session.UserFileRefusal(doc, a, "sw_set_dimensions"); if (refuse != null) return ToolResult.Error(refuse);
            object vo; a.TryGetValue("values", out vo); Dictionary<string, object> values = vo as Dictionary<string, object>;
            if (values == null || values.Count == 0) return ToolResult.Error("values must be an object such as {\"D1@Sketch1\": 25}.");
            bool revert = A.B(a, "revert_on_error", true), allCfg = A.B(a, "all_configurations", false); int cfgOpt = allCfg ? 2 : 1;
            // With all_configurations, each configuration's own old value is kept so a revert puts back exactly what was there.
            string[] cfgNames = null; List<double[]> oldPer = new List<double[]>();
            if (allCfg) { cfgNames = doc.GetConfigurationNames() as string[]; if (cfgNames == null || cfgNames.Length == 0) return ToolResult.Error("Could not list the configurations. Nothing was changed."); }
            IEquationMgr eq = doc.GetEquationMgr();

            // Resolve everything before changing anything.
            List<string> names = new List<string>(); List<IDimension> dims = new List<IDimension>(); List<int> eqIndex = new List<int>(); List<string> oldText = new List<string>(); List<double> oldVal = new List<double>(); List<string> newEq = new List<string>(); List<double> newVal = new List<double>();
            List<string> notes = new List<string>(), owners = new List<string>();
            foreach (KeyValuePair<string, object> kv in values)
            {
                string name = kv.Key.Trim(); IDimension d = null;
                // K3: a name without @ is a global variable when one has it (the variable wins, and the answer says so), else the one
                // dimension whose own name it is; several dimensions of that name are refused with their full names.
                int gIdx = -1;
                if (name.IndexOf('@') < 0)
                {
                    string bare0 = name.Trim('"'); gIdx = GlobalIndex(eq, bare0);
                    List<string> same = DimsNamed(doc, bare0);
                    if (gIdx >= 0 && same.Count > 0) notes.Add("'" + bare0 + "' is a global variable, which wins over the dimension" + (same.Count > 1 ? "s" : "") + " of the same name (" + string.Join(", ", same.ToArray()) + "): the variable is set.");
                    else if (gIdx < 0 && same.Count > 1) return ToolResult.Error(AmbiguousName(bare0, same));
                    else if (gIdx < 0 && same.Count == 1) { notes.Add("'" + bare0 + "' is the dimension " + same[0] + ", the only one with that name."); name = same[0]; }
                }
                if (name.IndexOf('@') > 0)
                {
                    string local = PartLocal(doc, name);
                    if (local != name) { notes.Add("'" + name + "' is read as " + local + ", the part's own name for it."); name = local; }
                    try { d = doc.Parameter(name) as IDimension; } catch { }
                    if (d == null) { string alt = DimNameAlt(doc, name); if (alt != null) { try { d = doc.Parameter(alt) as IDimension; } catch { } if (d != null) { notes.Add("'" + name + "' is read as " + alt + " (SOLIDWORKS names a document in a dimension by .Part, .Assembly or .Drawing)."); name = alt; } } }
                    if (d == null) return ToolResult.Error("No dimension named '" + name + "'. Nothing was changed. List names with sw_inspect sections=[\"dimensions\"].");
                }
                if (d != null && !A.B(a, "user_file_ok", false))
                {
                    string other = ForeignOwner(doc, name, d);
                    if (other != null) return ToolResult.Error("REFUSED: " + name + " belongs to " + other + ", a document referenced by " + doc.GetTitle() + " that this server did not create. Changing it would change the user's file (in memory, and on disk once anything saves it). Nothing was changed. Work on copies, or pass user_file_ok true only if the user asked for that document to be changed.");
                }
                string follow = null;
                if (d != null)
                {
                    string linked = LinkedRefusal(doc, name, A.B(a, "follow_link", false), out follow);
                    if (linked != null) return ToolResult.Error((notes.Count > 0 ? string.Join("\n", notes.ToArray()) + "\n" : "") + linked);
                }
                if (d != null && follow != null)
                {
                    double fv; if (!double.TryParse(Convert.ToString(kv.Value, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out fv)) return ToolResult.Error("Value for " + name + " is not a number. Nothing was changed.");
                    int fi = -1; int fn = eq.GetCount();
                    for (int i = 0; i < fn; i++) { string l2, r2; if (eq.get_GlobalVariable(i) && SwLib.Par.SplitEquation(eq.get_Equation(i), out l2, out r2) && string.Equals(l2, follow, StringComparison.OrdinalIgnoreCase)) { fi = i; break; } }
                    if (names.Exists(x => string.Equals(x, follow, StringComparison.OrdinalIgnoreCase))) return ToolResult.Error(follow + " is set twice (directly and through " + name + "). Nothing was changed.");
                    oldPer.Add(null); names.Add(follow); dims.Add(null); eqIndex.Add(fi); oldText.Add(eq.get_Equation(fi)); oldVal.Add(0); newVal.Add(0);
                    newEq.Add(GlobalText(eq.get_Equation(fi), follow, fv.ToString("R", CultureInfo.InvariantCulture)));
                    continue;
                }
                if (d != null)
                {
                    double v; if (!double.TryParse(Convert.ToString(kv.Value, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return ToolResult.Error("Value for " + name + " is not a number. Nothing was changed.");
                    if (names.Exists(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase))) return ToolResult.Error(name + " is set twice (by its full name and by its own name). Nothing was changed.");
                    int type = d.GetType(); double sys = type == 1 ? v * Math.PI / 180.0 : type == 2 ? v : v / 1000.0;
                    double[] cur = d.GetSystemValue3(1, null) as double[];
                    double[] per = null;
                    if (allCfg) { per = d.GetSystemValue3(3, cfgNames) as double[]; if (per == null || per.Length != cfgNames.Length) return ToolResult.Error("Could not read the value of " + name + " in each configuration. Nothing was changed."); }
                    oldPer.Add(per);
                    names.Add(name); dims.Add(d); eqIndex.Add(-1); oldVal.Add(cur == null ? 0 : cur[0]); oldText.Add(DimText(d)); newVal.Add(sys); newEq.Add(null);
                    string[] parts = name.Split('@'); if (parts.Length > 1 && !owners.Contains(parts[1])) owners.Add(parts[1]);
                }
                else
                {
                    string bare = name.Trim('"'); int idx = gIdx;
                    if (idx < 0) return ToolResult.Error("'" + name + "' is neither a dimension (Name@Feature, or a name only one dimension has) nor a global variable. Nothing was changed.");
                    string rhs = Convert.ToString(kv.Value, CultureInfo.InvariantCulture);
                    oldPer.Add(null); names.Add(bare); dims.Add(null); eqIndex.Add(idx); oldText.Add(eq.get_Equation(idx)); oldVal.Add(0); newVal.Add(0); newEq.Add(GlobalText(eq.get_Equation(idx), bare, rhs));
                }
            }

            Snap before = Measure.Take(doc); StringBuilder sb = new StringBuilder();
            foreach (string nt in notes) sb.Append(nt + "\n");
            // K1: a checkpoint first (checkpoint false skips it); K2: the D5a snapshot the light result compares with.
            SwLib.TrackSnap deepBefore = Light.Before(doc);
            CheckpointTaken cp = Session.AutoCheckpoint(doc, a, "sw_set_dimensions", "before sw_set_dimensions " + ValuesLabel(values), false, false, before, deepBefore);
            if (cp != null && cp.Refusal != null) return ToolResult.Error(cp.Refusal);
            int quiet = Light.ErrorsOff(Sw.App); bool ok; Snap after;
            try
            {
                for (int i = 0; i < names.Count; i++)
                {
                    if (dims[i] != null) { int r = dims[i].SetSystemValue3(newVal[i], cfgOpt, null); sb.Append(names[i] + ": " + oldText[i] + " -> " + DimText(dims[i]) + (r != 0 ? "  (SetSystemValue3 returned " + (Enum.GetName(typeof(swSetValueReturnStatus_e), r) ?? r.ToString()) + ")" : "") + "\n"); }
                    else { eq.set_Equation(eqIndex[i], newEq[i]); sb.Append(oldText[i] + "  ->  " + eq.get_Equation(eqIndex[i]) + "\n"); }
                }
                ok = doc.EditRebuild3(); after = Measure.Take(doc);
                List<string> newProblems = new List<string>(); HashSet<string> bp = new HashSet<string>(before.Problems);
                foreach (string p in after.Problems) if (!bp.Contains(p) && p.StartsWith("ERROR")) newProblems.Add(p);
                if (newProblems.Count > 0 && revert)
                {
                    for (int i = 0; i < names.Count; i++)
                    {
                        if (dims[i] == null) eq.set_Equation(eqIndex[i], oldText[i]);
                        else if (oldPer[i] != null) for (int k = 0; k < cfgNames.Length; k++) dims[i].SetSystemValue3(oldPer[i][k], 3, new string[] { cfgNames[k] }); // swSpecifyConfiguration
                        else dims[i].SetSystemValue3(oldVal[i], 1, null);
                    }
                    doc.EditRebuild3(); Snap back = Measure.Take(doc);
                    // Put back as it was: the checkpoint holds nothing new and goes; otherwise it stays as the way back.
                    bool clean = back.Problems.Count == before.Problems.Count && Math.Abs(back.Volume - before.Volume) <= Measure.Floor(before.Volume);
                    if (clean) Session.DropCheckpoint(cp);
                    return ToolResult.Error("REVERTED. The new values made the rebuild fail: " + string.Join("; ", newProblems.ToArray()) + "\nAttempted:\n" + sb + "After putting the old values back: " + (back.Problems.Count == 0 ? "no rebuild problems" : string.Join("; ", back.Problems.ToArray())) + ", volume " + Measure.N(back.Volume) + " mm3 (was " + Measure.N(before.Volume) + ")." +
                        (!clean && cp != null ? "\n" + cp.Line : ""));
                }
            }
            finally { Light.ErrorsBack(Sw.App, quiet); }
            ToolResult res = new ToolResult().Text(sb + Light.RebuildNote(ok, before, after) + Light.Result(doc, before, after, deepBefore, owners, cp));
            Light.Picture(res, doc, a); // D5b's snapshot is written after the job (Changes.Around: sw_set_dimensions is a tracked call)
            return res;
        }

        // The equation index of global variable name, or -1.
        static int GlobalIndex(IEquationMgr eq, string name)
        {
            int n = eq == null ? 0 : eq.GetCount();
            for (int i = 0; i < n; i++) { string e = eq.get_Equation(i) ?? ""; if (e.TrimStart().StartsWith("\"" + name + "\"", StringComparison.OrdinalIgnoreCase) && eq.get_GlobalVariable(i)) return i; }
            return -1;
        }

        // K3: the full names (Name@Feature) of the document's dimensions whose own name, before the @, is bare.
        static List<string> DimsNamed(IModelDoc2 doc, string bare)
        {
            List<string> r = new List<string>(); HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(bare)) return r;
            Measure.Walk(doc, delegate(IFeature f, int depth)
            {
                IDisplayDimension dd = null; try { dd = f.GetFirstDisplayDimension() as IDisplayDimension; } catch { }
                int guard = 0;
                while (dd != null && guard++ < 2000)
                {
                    try
                    {
                        IDimension dm = dd.GetDimension2(0);
                        if (dm != null) { string sn = ShortName(dm.FullName); int at = sn.IndexOf('@'); if (at > 0 && string.Equals(sn.Substring(0, at), bare, StringComparison.OrdinalIgnoreCase) && seen.Add(sn)) r.Add(sn); }
                    }
                    catch { }
                    try { dd = f.GetNextDisplayDimension(dd) as IDisplayDimension; } catch { dd = null; }
                }
            });
            return r;
        }

        static string AmbiguousName(string bare, List<string> full)
        {
            return "'" + bare + "' is the name of " + full.Count + " dimensions: " + string.Join(", ", full.ToArray()) + ". Give the full name (Name@Feature). Nothing was changed.";
        }

        // "angle@End chamfer = 30, plate_w = 140" for a checkpoint label, at most 80 characters.
        static string ValuesLabel(Dictionary<string, object> values)
        {
            List<string> l = new List<string>(); foreach (KeyValuePair<string, object> kv in values) l.Add(kv.Key.Trim() + " = " + Convert.ToString(kv.Value, CultureInfo.InvariantCulture));
            string s = string.Join(", ", l.ToArray()); return s.Length <= 80 ? s : s.Substring(0, 77) + "...";
        }

        // ---------------------------------------------------------------- dialog
        // Open documents, or -1 when SOLIDWORKS cannot be asked now (a call is pending, or it gave no answer in 5 s).
        static int OpenDocCount()
        {
            if (Sw.PendingText() != null) return -1;
            try { return (int)Sw.Run("sw_dialog", 5000, delegate { return (object)Sw.App.GetDocumentCount(); }); }
            catch (CrashException) { throw; }
            catch { return -1; }
        }
        static ToolResult Dialog(Dictionary<string, object> a)
        {
            string action = A.S(a, "action", "list"); int[] pids = Sw.RunningPids();
            if (pids.Length == 0) return ToolResult.Error("SOLIDWORKS is not running.");
            List<DialogInfo> all = new List<DialogInfo>(); foreach (int pid in pids) all.AddRange(Win.Dialogs(pid));
            if (action == "screenshot")
            {
                byte[] png = Shots.Window(pids[0]); if (png == null) return ToolResult.Error("Could not capture the SOLIDWORKS window (minimised or no main window).");
                return new ToolResult().Text("SOLIDWORKS window as it is on screen. " + (all.Count > 0 ? all.Count + " dialog(s) open." : "No standard dialog open.")).Image(png, "image/png");
            }
            if (action == "press")
            {
                string title = A.S(a, "title", "").ToLowerInvariant(), button = A.S(a, "button", "");
                if (button == "") return ToolResult.Error("button is required for press.");
                foreach (DialogInfo d in all)
                {
                    if (title != "" && d.Title.ToLowerInvariant().IndexOf(title) < 0) continue;
                    // "Update Initial Animation State" with no document open belongs to a document that has closed, and answering it
                    // crashed SOLIDWORKS 2027 SP0 (2026-12-15, Session.MotionCloseGuard). With a document open it is answered as any other.
                    if (d.Title.IndexOf(Session.AnimationPromptTitle, StringComparison.OrdinalIgnoreCase) >= 0 && OpenDocCount() == 0)
                        return ToolResult.Error("REFUSED: \"" + d.Title + "\" is open while no document is open, so it belongs to a document that has closed, and " + Session.AnimationCrash +
                            " (access violation in its animation module). Nothing was pressed. No safe answer is known: tell the user, who can answer it in SOLIDWORKS and start SOLIDWORKS again if it crashes (no document is open to lose).");
                    // A save prompt answered with Save or Yes writes files, possibly the user's own: only when the user asked.
                    // English UI only: the prompt is recognised by its English words (Save, Yes, Don't Save). SOLIDWORKS draws many of its
                    // prompts itself (buttons read through UI Automation, with no control id), so no mark of a save prompt holds in every
                    // language; on another UI language this guard does not see one (README, Requirements; DESIGN Z28).
                    string bl = button.Trim().ToLowerInvariant(), dt = (d.Title + " " + string.Join(" ", d.Texts.ToArray())).ToLowerInvariant();
                    bool discards = bl.StartsWith("don", StringComparison.Ordinal) || bl.StartsWith("do not", StringComparison.Ordinal) || bl.IndexOf("not save") >= 0 || bl.IndexOf("without sav") >= 0;
                    if (!A.B(a, "user_file_ok", false) && ((bl.IndexOf("save") >= 0 && !discards) || ((bl == "yes" || bl == "yes to all") && dt.IndexOf("save") >= 0)))
                        return ToolResult.Error("REFUSED: pressing '" + button + "' on " + d + " would save documents, possibly the user's own files. Nothing was pressed. Answer it another way (Cancel, or Don't Save / No to discard only when the documents are this server's), or pass user_file_ok true only if the user asked for this save.");
                    if (!Win.Press(d, button)) return ToolResult.Error("Dialog " + d + " has no button '" + button + "'.");
                    System.Threading.Thread.Sleep(500); Sw.WaitPending(6000);
                    List<DialogInfo> left = new List<DialogInfo>(); foreach (int pid in pids) left.AddRange(Win.Dialogs(pid));
                    StringBuilder s = new StringBuilder("Pressed '" + button + "' on \"" + d.Title + "\". ");
                    s.Append(left.Count == 0 ? "No dialogs remain." : "Still open: "); foreach (DialogInfo l in left) s.Append(l + " ");
                    string late = Sw.TakeLateResult(); if (late != null) s.Append("\n" + late); else { string p = Sw.PendingText(); if (p != null) s.Append("\nStill " + p + "."); }
                    return new ToolResult().Text(s.ToString());
                }
                return ToolResult.Error("No open dialog" + (title != "" ? " with a title containing '" + title + "'" : "") + ". " + Sw.BlockingText());
            }
            StringBuilder sb = new StringBuilder();
            if (all.Count == 0) sb.Append("No standard dialogs are open. ");
            else foreach (DialogInfo d in all)
            {
                sb.Append("Dialog " + d + "\n");
                if (d.Title.IndexOf(Session.AnimationPromptTitle, StringComparison.OrdinalIgnoreCase) >= 0)
                    sb.Append("  (No leaves the animation as it is. Answer it only while its document is open: " + Session.AnimationCrash + ".)\n");
            }
            foreach (int pid in pids) foreach (DialogInfo d in Win.Popups(pid)) sb.Append("Non-modal popup " + d + " (no title, no buttons, SOLIDWORKS not blocked: nothing to answer)\n");
            foreach (int pid in pids) if (!Win.MainWindowEnabled(pid)) { List<string> ow = Win.OtherWindows(pid); sb.Append("The main window is disabled (something modal is open)" + (ow.Count > 0 ? "; other windows: " + string.Join(", ", ow.ToArray()) : "") + "; use action screenshot to see it. "); }
            string pend = Sw.PendingText(); if (pend != null) sb.Append("API: " + pend + ".");
            return new ToolResult().Text(sb.ToString());
        }
    }
}
