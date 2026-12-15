sw_guide api-quirks: what SOLIDWORKS 2027 SP0 does through the API that the help does not say, each with its probe in docs/PROBES.md

The library already works around all of these quirks, so they matter when you write raw-API code in sw_exec (look signatures up
with sw_api_docs).

1. Never do.
   - Never call ISketchRelationManager.AddRelation, because it causes an AccessViolation inside SOLIDWORKS. Relations go through
     selection and IModelDoc2.SketchAddConstraints [Faults].
   - A native fault skips the script's own finally blocks, so preferences and sketch-manager state are restored by sw-mcp.exe
     around the script, never only by the script itself [Faults].
   - Never set IMassProperty2.AccuracyLevel, because it changes document state [P18].
   - Never close a document from a script (ISldWorks.CloseDoc) while one of its motion studies is showing, and never answer the
     prompt "Update Initial Animation State" after its document has closed: that crashed SOLIDWORKS (access violation in its
     animation module). A study a script makes or activates stays showing. Leave it with
     IMotionStudyManager.ActivateMotionStudy("Model") (IMotionStudy has no Deactivate), change the model only on the Model tab,
     and end the script there. The prompt comes when a study is shown whose start keys no longer match the model, and it can
     open inside the script at any later call, which then waits for sw_dialog. sw_session close, deliver and restore bring
     the Model tab forward themselves and answer that prompt No (the animation is left as it is) while the document is still
     open [P100].
   - IEquationMgr.set_Disabled deleted an equation, and get_Disabled reads true for every index except 0 on a clean part.
     EvaluateAll returning -1 and Status provide no health signal [P47].
   - Never run a script with toggle 100 on, because a "make driven?" prompt blocks SOLIDWORKS, or with toggle 10 on, because
     SOLIDWORKS opens a dialog for each dimension [P1, P6].
   - Never call RunCommand(1787) to exit a sketch and discard edits, because it opens a dialog in the host. Undo a sketch edit by
     reopening the saved file [P23].

2. Sketch frames and selection.
   - Sketch axes map to model coordinates as Front x = +X and y = +Y, Top x = +X and y = -Z with normal +Y, and Right x = -Z and y
     = +Y. Sketch creators take sketch coordinates in metres with z = 0 [P12]. On a top face (+Y), sketch y equals model -Z, and
     on a bottom face (-Y), sketch y equals model +Z [P14].
   - The origin is selected with SelectByID2("Point1@Origin", "EXTSKETCHPOINT", ...). "Origin" and SKETCHPOINT do not select it,
     and GetSketchPoints2 leaves it out [P5].
   - Builder mode (AddToDB on, AutoInference off) adds only what a composite creator builds in. In the default mode, every line
     gets H or V, and with AddToDB and inference on, center rectangles and slots snap to an earlier sketch's points and create a
     reference to that sketch [P3, P1].
   - Two CreateLine calls whose end and start coincide share one point, and SOLIDWORKS adds no Coincident relation [P3].
   - SOLIDWORKS does not list CreateSketchSlot's own constraints as relations, so build slots from lines and arcs [P3].
   - CreateArc with dir 1 runs counter-clockwise from the first point. CreateTangentArc adds no Tangent relation in builder mode
     [Phase 2, P33].
   - CreatePolygon takes a corner, and setting inscribed to true makes the circle touch the flats [Phase 2].
   - Running Convert Entities on a face gives "offset edge" relations and a 0 mm D1, whereas converting edge by edge gives plain
     convert relations [P14].

3. Relations and status.
   - An unknown sg id adds nothing and raises no error, so check that the relation count grew [P2].
   - sgMERGEPOINTS merges two points and lists no relation [P2]. It did not merge a circle's centre with a CenterRect's centre
     drawn at the same place, and the two points still read the same position, so check the merge in GetSketchPoints2 (one id
     gone), not by position [2026-12-12].
   - A relation's COM identity changes between GetRelations calls, so match relations by type and the entities' GetID [P2].
   - GetRelations(0) also lists dimensions, where type 1 is linear and type 15 is diameter [P2].
   - SOLIDWORKS accepts a redundant but consistent relation without changing the status (Phase 1 saw one more relation, while P30
     saw none added). A contradicting relation gives status 4 [Phase 1, P30].
   - GetConstrainedStatus updates after each relation and dimension, where 2 means under, 3 means fully, and 4 means over [P4].
   - CheckFeatureUse takes 3 for boss, 11 for cut, and 6 for revolve, and it returns 0 for OK, 1 for EntXEnt, 4 for ThreeEnts, 6
     for WrongOpen, 9 for ManyOpen, and 11 for MixedContours. It fills the open and closed counts only when the result is 0. A cut
     takes one open chain, not two [P13, P34].
   - GetSketchRegions returns null when there is no closed area, and GetChildren returns null on an unused sketch, rather than an
     empty array [P34, P33].
   - GetSketchSegments lists arcs before lines [P33]. ClosestDistance returns a 3D distance [P33].
   - Calling GetType() on an interop object returns an int, so reflect with ((object)x).GetType() [P32, P33].
   - Segment and point GetID returns an int[2] that stays stable through edits, save, and reopen [P11]. IFeature.GetID survives
     renames [P32].

4. Dimensions.
   - With toggle 10 off, AddDimension2 returns the display dimension with no dialog. Text positions are in model coordinates [P1, P6].
   - With toggle 100 off and 101 on, an over-defining dimension comes back driven and the sketch stays fully defined [P1, P6].
   - FullName ends with @<doc>.Part, whereas doc.Parameter takes name@sketch [P1, P6].
   - SOLIDWORKS refuses a 0 mm horizontal or vertical dimension with no message [Phase 2].
   - An angular dimension measures the angle on the side of the text: text on the bisector of the rays towards the two lines'
     middles measures the angle between those rays, which can be the obtuse one (98 where 82 was meant) [Phase 1, 2026-12-12].
   - A pattern count is an integer dimension, so GetSystemValue3 returns the count rather than metres [P28].
   - An extrude's display dimensions start with its depth [P9], except when the sketch lies on an offset plane, where the plane's
     offset comes first [T1].
   - Dimensions are the slow part inside SOLIDWORKS, and a sketch with 13 dimensions took 19 s [Phase 1].

5. Equations.
   - IEquationMgr.Add3 returns -1, whereas Add2(-1, text, true) appends the equation [P8].
   - SOLIDWORKS refuses an equation that names something missing and returns -1 [P8].
   - A linked dimension reads DrivenState 1, like a reference dimension [P8].
   - The next rebuild undoes any SetSystemValue3 call on a linked dimension [P8].
   - Renaming a dimension or its sketch rewrites the equations [P8].
   - Deleting a feature that owns a linked dimension leaves a rebuild error "Equations", so remove its equations first [P8].
   - To restore a changed variable, rewrite it in place with set_Equation, because deleting and re-adding it fails once other
     equations name it [Phase 1].
   - After a reopen, global variables read as "w"= 120mm with no blank before = [P19, P37].
   - Names in an expression must be quoted, as in "a" - "b" / 2 [T4, T19a].
   - "0.25in" works in an MMGS part, "1/4in" reads 0.00984 mm, and "0.25 in" is refused [P42].
   - IEquationMgr.FilePath, LinkToFile and UpdateValuesFromExternalEquationFile link a model's equations to a text file: the
     file's equations are appended to the model's own, none of the model's are written into the file, a rebuild reads a changed
     file, and set_Equation on a linked equation does not take [P75, P75b]. sw_exec's rollback puts the equations back but not
     LinkToFile, and what unlinking does to the appended equations is not probed yet (Par.Unlink checks it) [2026-12-12].

6. Features.
   - GetTypeName2 returns Extrusion for the first boss and ICE for later bosses and every cut [t12g].
   - In FeatureExtrusion3 and FeatureCut4, setting Ddir1 to true means the draft tapers outward [t12g].
   - A cut from a face sketch runs into the material, FeatureCut4 with end type 9 and both directions returns null, and up to next
     needs the direction flag [P21]. On an offset plane at the top face, reverse false cuts down and reverse true returns null
     [T1].
   - ModifyDefinition returns false when the result would fail [P19].
   - GetRefAxisParams gives the two end points in either order [P28].
   - HoleWizard5 needs the sketch points selected rather than the sketch, or it returns null. Value4 and Value5 do not make the
     countersink, so set NearSideCounterSink through IWizardHoleFeatureData2 afterwards. Small positive Value3 and Value6 to
     Value12 return null [P69, T4].
   - SOLIDWORKS refuses ReorderFeature into a folder that holds the moved feature's parent [P22]. GetOwnerFeature names no folder.
     The tree walk lists a folder's features up to an end marker named after its first name, 'Folder1___EndTag___' [P35].

7. Reading and saving.
   - sw_exec's rebuild after a script drops the selection [P68].
   - BlankSketch and UnblankSketch mark the part changed, and ForceRebuild3 also marks it changed even when nothing changed [P22, P32].
   - GetPartBox counts visible sketches, so read each body's GetExtremePoint instead [P38].
   - IBody2.GetMassProperties can be about 1 ppm off the document-level value [P18].
   - SaveAs3 with options 11 (Silent, Copy, AvoidRebuildOnSave) keeps the open document's title, path, and unsaved flag [P37].
   - STEP in a coordinate system is exact, whereas STL is moved to positive space [P26].
   - IDrawingDoc.Create3rdAngleViews2(path) returns False and makes no view unless the model is open in its own window; open
     it with sw_session open before the drawing is made. CreateDrawViewFromModelView3 loads the file itself [P101].

8. Sheet metal (all in sw_guide sheet-metal's library).
   - Feature data must be typed, because late-bound AccessSelections throws and no change takes effect [P39, P39b].
   - You can set the K-factor only at creation, through Initialize with CreateCustomBendAllowance [P39c]. No display dimension
     holds the thickness, so values are pushed and never linked [P39].
   - A closed base flange on the Top Plane grows down, where y runs from -t to 0 [P39].
   - Each edge flange takes one edge. InsertSheetMetalEdgeFlange renames its profile sketch to a default name [P39e, T19a].
   - A flange height linked to sm_t follows a thickness change only after a second rebuild [T19a].
   - A sketched bend after a cut returns null unless you append the fixed face to the selection after SetFixedFace [P41b, P41c].
     It gets its own K of 0.5 [T19].
   - The flat's bend lines are not in bend order, so pair them through FlatPatternSketchSegments2 while flattened [P41d, P41e].

9. Session. The Makers licence re-check failed exactly 4 h after SOLIDWORKS started, and only the user can sign in again [Phase 2].
