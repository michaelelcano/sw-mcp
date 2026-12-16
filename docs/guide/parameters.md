sw_guide parameters: named parameters, their notes, binding dimensions to them, and changing them

A parameter is a SOLIDWORKS global variable in the part's equation table. An equation "<dimension>" = <expression> links a
dimension to a parameter. The library writes both through IEquationMgr.Add2 (Add3 returns -1 on this install, PROBES P8). sw_guide
modeling-rules (R7, R23) lists which sizes deserve a parameter, and sw_guide outline shows how to find the one a request means.
Parameters are the exception, not the default (sw_guide modeling-rules, step 15): a dimension is a plain value in its sketch unless
the user asks for a parameter or the value is used in more than one place, and no dimension is driven by an expression of other
values unless the user asks.

1. Making them in sw_exec (all values are in document units: mm, degrees, counts):
     Par.Set("plate_w", 120, note: "plate width, along X");      writes "plate_w" = 120mm 'plate width, along X
     Par.SetAngle("edge_a", 45, note: "chamfer angle");           writes 45deg
     Par.SetCount("row_n", 2, note: "hole rows along Z");         writes a bare count
     Par.Expr("hole_pitch", "\"plate_w\" - 2 * \"hole_inset\"", note: "hole centre to centre");
   - A parameter name uses lower case letters, digits and _, starts with a letter, and is not an equation function or keyword
     (sin, cos, abs, sqr, int, pi, if, iif, max, min, mod, round, sum, and, or, not, true, false and the like).
   - The library stores the note as a 'comment after the value, and a ' inside it becomes a space. Say what the parameter is and
     along which axis. Calling Set on an existing name changes its value and keeps its note when none is given.
   - In an expression, every parameter name is in double quotes. SOLIDWORKS refuses an equation that names something that does not
     exist (Add2 returns -1, P8).
   - Par.Get(name) returns the value in mm, degrees or the count, and Par.Eval("\"plate_w\" / 2") evaluates an expression without
     keeping anything.

2. Using them in features. Every Ft call that takes a length, an angle or a count takes a number, a parameter name or an
   expression (Ft.Blind("plate_t"), Ft.LinearPattern(..., "row_n", "\"plate_d\" / 2 - 10")). A name or an expression links the
   feature's own dimension to it, whereas a plain number does not. The feature's line prints the link (depth@Plate = "plate_t").
   See sw_guide features.

3. Binding sketch dimensions. In an open sketch, call s.Length(r.Bottom, "plate_w", 120).Bind("plate_w"), and the library writes
   the link when the sketch closes (sw_guide sketch). Afterwards, or for a dimension that already exists, call:
     Par.Bind("plate_w@Base profile", "plate_w");                  replace: true changes an existing link
   - The dimension must be driving, not already linked (unless replace), and not a reference dimension. A dimension that was just
     unbound can read as driven until the next rebuild, so Bind rebuilds once and reads it again before refusing it.
   - The expression must already equal the dimension's value, or the bind fails with "would move geometry" and both values,
     printed with enough decimals to show the difference. Because binding never moves the model, set the value first and then
     bind. A difference within Sk.LengthTol (0.0005 mm) or Sk.AngleTol (0.005 deg) is rounding in the drawn size: Bind prints a
     line saying so and the link sets the exact value at the next rebuild. A count must match exactly.
   - Par.Rhs quotes a bare parameter name only. A composite expression must quote each name itself ("\"a\" - \"b\" / 2"), because
     a bare a - b / 2 cannot be evaluated (T4, T19a).
   - Par.Unbind("plate_w@Base profile") deletes the link and returns false when there was none. Par.UnbindAll("Plate") removes
     every link on a feature's dimensions.

4. Renaming and deleting. Par.Rename("hole_inset", "edge_inset") rewrites every equation that uses it and checks no value moved.
   Par.Delete("spare") refuses to delete the parameter while any equation uses it, and it lists the users. Ft.Delete removes the
   links on the dimensions it deletes first, because a deleted feature that still owns a linked dimension leaves a rebuild error
   "Equations" (P8).

5. sw_parameters runs out of process and needs no script.
   - list (the default) prints "Parameters: N", followed by one line per parameter:
       plate_w = 120 mm (length) 'plate width, along X; drives plate_w@Base profile; used in hole_pitch
       hole_pitch = "plate_w" - 2 * "hole_inset" -> 80 mm (length) 'hole centre to centre; drives hole_pitch@Hole profile
     It then prints "Other equations" for links that are expressions ("spacing@Hole rows" = "plate_d" / 2 - 10 -> 30).
     The kind shown is length, angle, count or number, taken from the unit in the text or from the dimensions the parameter drives.
   - set takes {"action": "set", "name": "plate_w", "value": 140}. A number uses the parameter's own unit, and a text value is an
     expression or an inch value ("0.1875in"). If the rebuild produces new errors, the tool restores the old equations and the
     answer starts with REVERTED (revert_on_error, default true). When a name matches no parameter and instead matches one
     dimension's own name or a full dimension name, set changes that dimension as sw_set_dimensions does, though a parameter wins
     over a dimension of the same name.
   - The other actions are add (name, value, kind as length, angle, count or number, and note), rename (name, new_name), delete
     (name), bind (dimension, name or value, and replace), and unbind (dimension). A count must be a whole number of at least 1.
   - share, link, refresh and unlink work on the equation file shared between parts (section 9): share and link take path and
     names (none: all), as Par.Share and Par.Link do; refresh and unlink take nothing.
   - Every change checkpoints first and ends with the measured change (sw_guide iterate).

6. sw_set_dimensions {"values": {"rib_h": 32}} sets dimensions that no parameter drives, in mm or degrees, by full name
   (D1@Sketch1) or by a bare name that only one dimension has, though a global variable of that name wins. The tool refuses a
   dimension linked to a parameter, because the next rebuild would put the equation's value back (P8). Passing follow_link: true
   sets the parameter instead when the link is to exactly one parameter. A global variable name takes a number or an equation
   text.

7. Inch values (M13, P42). The part stays in mm (MMGS), and you can write a parameter in inches:
     Sm.SetIn("sm_t", 0.25, "plate thickness, 1/4 in");   prints: Parameter sm_t = 0.25in (6.35 mm) 'plate thickness, 1/4 in.
   - It writes a plain decimal followed by in, refuses E notation, and fails unless Par.Get reads inches x 25.4 (Par.Get answers in mm).
   - On this seat (P42), "0.25in" gives 6.35 mm and survives sw_parameters and a reopen, and "0.25*1in" works. SOLIDWORKS accepts
     "1/4in" but reads it as 0.00984 mm, and it refuses "(1/4)in", "0.25 in" and "1/4 in". Never write a fraction.
   - sw_parameters set takes "0.1875in" as the value. Sheet-metal parameters (sm_t, sm_r, sm_k) need Sm.Sync after a change
     (sw_guide sheet-metal).

8. Things to know about the table:
   - A linked dimension reads DrivenState 1, like a reference dimension, but the equation table tells them apart (P8).
   - Renaming a linked dimension or its sketch rewrites the equation text (P8), so binding before a rename is safe.
   - After a save and reopen, SOLIDWORKS writes global variables as "w"= 120mm (no blank before =), so compare equations without
     blanks (P19, P37).
   - Never read IEquationMgr.get_Disabled or call set_Disabled. EvaluateAll returning -1 is not a fault (P47, sw_guide api-quirks).
   - sw_exec puts the equation table back after a failing script, but not a link to an equation file (section 9).

9. Sharing parameters between parts (DESIGN X5). One equation file per project, a .txt file in the project folder, holds the shared
   global variables, one "name" = value 'note line each. The part that owns the values writes it and is not linked to it; each
   part that uses them links it:
     Par.Share(@"<project folder>\<project>.equations.txt", "plate_w", "plate_t");   none named: every parameter of the part
     Par.Link(@"<project folder>\<project>.equations.txt");       the whole file; names given must be in it
     Par.Refresh();      reads the linked file again and prints the values that changed
     Par.Unlink();       ends the link; the variables stay in the part with their values
     Par.Import(path, names...);   copies the values (and the variables they use) once and links nothing
   - The file holds values and expressions of its own variables only. Share refuses a variable that names a dimension, since
     another part does not have it, and one that uses a variable neither shared in the same call nor already in the file.
     Sharing a name the file already has replaces that line, and the other lines stay.
   - Share writes only a new file or one this server wrote before (it is in %LOCALAPPDATA%\sw-mcp\created.txt), and never at the
     root of a drive or of the project folder: an existing file it has no record of writing is the user's, and is refused. A file it makes
     is recorded there. sw_parameters share, which knows the work folder and the project folder, puts the file in a project's folder
     inside the project folder or in the work folder, and also rewrites an existing file in the work folder.
   - Linking appends the file's equations to the part's own and writes nothing into the file, and a change made in the part to a
     linked variable does not take (PROBES P75b). So the file is the one place a shared value changes: Par.Set and sw_parameters
     set refuse a linked variable, and the owner changes it and shares it again. A linked part picks the change up at its next
     rebuild (P75); Par.Refresh reads it at once and says what changed.
   - Link refuses a part that has its own variable of a name the file defines: the file's equation would take its place, and
     the part could then no longer change it (PROBES P91). For parts built
     separately with the same variables (a module's parts each carrying wall, lip_drop ...), share them once from the part that
     owns them, then in each other part
       Par.LinkTakeOver(@"<project folder>\<project>.equations.txt");     sw_parameters {"action": "link", "path": ..., "take_over": true}
     links the file, and SOLIDWORKS puts the file's equation where the part's own copy of the same name stood, so the equations
     that use it keep working. The file must give each one the value the part had, and every other equation of the part must
     read as before; if not, nothing is linked, the part's equations are put back as they were and the line names the values
     that differ. Import is for a part that should keep its own copies.
   - Link sets IEquationMgr.FilePath and LinkToFile and reads the file. The file and the part's own equations must
     read as before and each variable of the file must be in the part: if not, Link puts the file back, removes the link and
     fails. If SOLIDWORKS does not keep the link, a NOTE says so and the values are copied in instead.
   - Unlink keeps every value: if SOLIDWORKS takes the file's equations away with the link, Unlink writes them back as the part's
     own, and it fails with the link put back if any value would change.
   - The SOLIDWORKS help warns against sharing one linked file between models; P75b linked one file into two parts and lost
     nothing. Not yet tried: editing a linked equation in SOLIDWORKS' own Equations dialog.
   - A failure later in the same script puts the equations back but not the link: call Link last in a script, or use
     sw_parameters action link. sw_parameters list prints the linked file on its last line.
