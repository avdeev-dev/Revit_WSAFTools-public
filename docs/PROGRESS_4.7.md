# WFAS Tools 4.7.1–4.7.5 progress

Base 4.7.0: 276af5f9ef208c00b1a8d76aa8ba38df0138608b; CI 47697296254. User confirmed Command Strip works; UI refinements requested. No channel publication.

## 4.7.1 candidate
- Fixed right-side visibility actions outside horizontal scroll; preserve independent strip positions and all densities. Temporary View has muted purple inactive and stronger active colors; high contrast uses system brushes. Revit API action unchanged.
- All five visibility popups use column-major placement in full mode, retain logical order and search. Links sort by displayed alias; categories and filters by display name. Compact mode remains single column.
- Scoped WPF scrollbar template in FluentDialog and strip popups; native Track, keyboard/wheel/drag preserved by design, live input acceptance required. Small spacing improvements in visibility settings.
- Tests link actual column layout and scrollbar template; build pinned to 4.7.0 artifact, verify full update/rollback. Bootstrap untouched. One restart required for this candidate (both Loader/Core version markers advanced).

## 4.7.2 remaining
Full window inventory and migration, priority insulation systems, auto-insulation, links, tasks, filters, ribbon settings, remaining dialogs. Existing 45-file source inventory is not visual acceptance. Center update Bootstrap remains unchanged until safe migration path. No modifications to other products.

## 4.7.3 remaining
Regression tests, real Revit 2024.3.1 acceptance, dark/light/DPI, packaging and rollback. Check candidate CI before next edits. No claim of live Revit test.

## 4.7.1 CI
All four packages and UI inventory passed: 47746657504; Revit 2024 artifact 16027882714. Live acceptance pending.

## 4.7.2 checkpoint 1: system insulation
Migrated InsulationForm to owned modal WPF FluentDialog; scoped ComboBox/DataGrid styles, editable row DTOs, responsive layout and counters. Existing InsulationService, settings keys and rule validation retained. Repeated execution, selection, group by size, bulk values, remove confirmation, scopes, progress and cancel retained. WPF dispatcher pump replaces WinForms DoEvents; needs live Revit acceptance. Source-linked tests exercise row changes, template and combo selection. Version markers 4.7.2 are WIP, not completed global redesign. Remaining: auto-insulation and other dialogs, complete UI inventory and real host tests. CI packages for this checkpoint are WIP only.

## 4.7.2 checkpoint 1 CI
47747635588: four Revit target builds/packages and UI audit passed. Live insulation cancellation and WPF visual acceptance still pending.

## 4.7.2 checkpoint 2: auto-insulation
Owned WPF Fluent dialog replaces WinForms; shared tables and dropdowns, editable plain draft values, group options, visible rule count, explicit move up/down, add/remove and diameter generation, inline validation, save/cancel/apply-existing. Sorting disabled for rule grid; persisted order remains first-match precedence. Existing AutoInsulationCommand transaction and updater unchanged apart from dialog invocation. Existing missing type names preserved. Non-finite numeric values rejected (input safety). Shared text box template now forwards scrollbar visibility for multiline logs. Added source-linked tests for numeric parsing, rule ordering and defaults. Version remains 4.7.2 WIP, same 4.7.1 pinned seed. Live Revit tests pending. Linked files and remaining dialogs not yet migrated.

## 4.7.2 checkpoint 2 CI
47748414639: four packages and static UI audit passed. Runtime acceptance pending.

## 4.7.2 checkpoint 3: linked files
WPF modal LinkForm with three tabs, scoped typed checked lists, common table and combo styles, WPF warning and shared ViewPicker (old caller overload retained). Existing Revit services, post-command hide/reveal and settings format retained. Group distribution refresh explicitly available and automatic on tab exit. Workset application rejects a changed set of target link types until reread. WPF dispatcher replaces WinForms DoEvents for reload progress; UI remains disabled during reload. Added source-linked typed list tests. All other legacy windows and actual host acceptance remain pending. No channel publication.

Checkpoint 3 CI 47749752625: static audit passed, compile failed on all targets due to residual WinForms cursor constants in LinkForm. Replaced with WPF Wait/Arrow; new CI required.

## 4.7.2 checkpoint 4: task editor and settings
Modeless owned WPF task editor; preserve TaskItem clone, TaskStore, reminders, due dates, manual time and assignee values, preset lists, model links via existing TasksBridge, completion/deletion and subtasks. Per-row subtask remove; pending model link prevents premature save, late replies ignored after close. TkApp tracks and closes WPF editors on shutdown/hot core replacement; existing main task window and toast remain WinForms for now. Task settings migrated; native OS folder picker retained. Theme snapshot at opening for WPF editors (no live theme switching yet). Added source-linked date/time validation tests; time must be nonnegative and under 24 h. CI and real Revit modeless interaction pending. No changes to Command Strip or related products.

## 4.7.2 checkpoint 5: task list and removal of legacy docking
Owner clarified that Command Strip cards are primary and no dockable pane is permitted. The live loader already excludes historical pane helpers from compilation; retain the historical standalone fixtures only. Replace TkMainForm with an owned modeless WPF FluentDialog, invoked only by explicit "All tasks" action; remove AppBar registration, edge snapping, docking timer and position menu from the task list. Legacy dock settings remain serialized for compatibility but are not applied. Preserve list filters, search, sorted priorities and dates, completion, editing, model links, settings, refresh, background reads and physical floating bounds; block actions on stale source/project rows. Completion and navigation now use explicit selected-row buttons. Existing card strip, Revit bridge and Bootstrap unchanged. Theme snapshot at open, visual DPI and host acceptance pending. Source-linked filter smoke tests added; compile/CI pending. No channel promotion.

## 4.7.2 checkpoint 5 CI
47754126636: all four target builds/packages and UI audit passed; no live Revit acceptance.

## 4.7.2 checkpoint 6: view filters
Replaced VfForm fixed WinForms geometry with owned modal WPF FluentDialog, three navigation views, editable link/category tables, explicit RGB selection, ten preset operations, responsive two-column filter creation, typed workset category checklist, value entry, view picker and scrollable logs. Existing VfService, VfFilterService, VfStore and command transactions unchanged. Native OS color picker and editable WPF combo retained. Renaming and colors now use explicit buttons. Existing selection/name/group matching, settings format and transparency range retained. No DockablePane or Bootstrap changes. CI pending; visual acceptance including long names and small window sizes remains required.

## 4.7.2 checkpoint 7: copy with insertion
Owned WPF FluentDialog with distinct node summary, destination mode, linked/model level source, typed level checklist and count, bulk selection, sorting and system parameter section. Existing CopyInsertCommand and CopyInsertService unchanged; compatible ShowDialog/IDisposable adapter retained. Same copy_insert.ini keys, selected-level order and names, vertical-mode guard and options. Theme and small-height scrolling require visual acceptance; CI pending. Checkpoint 6 CI is in progress and must be rechecked before acceptance. No channel publication.

## 4.7.2 checkpoint 6–7 CI
47754589663 and 47754765720: all four target builds/packages and UI audit passed. No live Revit acceptance.

## 4.7.2 checkpoint 8: network reports
Migrated NetworkReportForm and NetworkGapForm to owned modal WPF FluentDialog with scrollable virtualized tables, typed row identity, summary, observation filter/count and explicit selection/export actions. Kept read-only graph/gap algorithms, exact thresholds, Excel export body, ID text representation and Revit selection after modal disposal. No changes to model, Bootstrap, channels or Command Strip. Native SaveFileDialog retained. CI and actual UI acceptance pending.

## 4.7.2 checkpoint 9: pipe alignment
Owned modal WPF FluentDialog with scrollable settings column, scoped table and explicit result/align actions, typed rows, wrapping descriptions/tooltips and log. Kept PipeAlignService geometry, transaction and confirmation, scope, whole-run option, tolerances and pipe_align.ini keys. Invalid/out-of-range numeric input rejects the action; changed search parameters invalidate prior results and require new analysis. Previously checked rows retain their state when toggling display of matching rows. Existing command adapter unchanged. CI pending (checkpoint 8 also pending); live Revit and DPI acceptance required.

## 4.7.2 checkpoint 8–9 CI
47755105587 and 47755296345: all target builds/packages and UI audit passed. Live Revit not tested.

## 4.7.2 checkpoint 10: riser numbering
Owned modal FluentDialog for numbering settings and level picker. Two scrollable sections, typed system table, mode/scope choices, editable parameter names, level checklist with bulk controls, explicit validation of start number and numeric ranges. Retain RiserCommand, RiserModel, RiserNumbering, RiserSettings format, modes, ordering, branching options and level logic. Changed system parameter requires new system search before commit. Existing ProgressForm not yet migrated. CI and real Revit acceptance pending.

## 4.7.2 checkpoint 11: openings
Owned modal FluentDialog with three independently scrollable sections for networks/constructions, box/clearances and offsets/fixed sizes. Preserve all OpeningOptions fields, exact scope and link identity, selected family, ten fixed-size rows, clearance thresholds and original placement services/command. Validate finite numbers and positive fixed dimensions before execution; keep original settings format. Also correct second riser column from 1 DIP to star sizing (caught by source review). CI pending; real model placement and DPI acceptance required. No publication.

## 4.7.2 checkpoint 11 CI
47756022718: four target builds/packages and UI audit passed.

## 4.7.2 checkpoint 12: family parameters
Priority changed by owner: family parameters, sections, PDF/DWG, then remaining dialogs. WPF FluentDialog for main family parameter editor and error report; typed per-group parameter choices, multi-selection, bulk assignments, auto-mark on edit, progress/stop, scrollable log, existing Excel export and selection retained. Preserve FamilyParamFiller, transaction, cancellation, settings and tokens. Dispatcher pump replaces WinForms DoEvents; practical cancellation and keyboard/DPI acceptance pending. Require refreshed grouping if system parameter changes. No release publication. CI pending.

## 4.7.2 checkpoint 13: sections
Migrated SectionForm to modal FluentDialog: geometry and view parameters, linked visibility/worksets, distance annotation. Typed link rows retain TypeName identity and saved flags. Same section.ini keys and defaults, scale, geometry ranges, template and annotation rules; explicit finite numeric validation. SectionCommand and SectionService unchanged. CI pending, no live model tests. No publication.

## 4.7.2 checkpoint 12 CI
47756678581: all four Revit builds/packages and audit passed.

## 4.7.2 checkpoint 14: PDF/DWG
Both export settings and destination picker migrated to owned WPF FluentDialog, with common/PDF/DWG navigation, favorites, path entry/browse, combined or separate PDFs and validated combined names. Existing ViewExportService, PdfOutputNames, defaults, file-size modes, temporary overrides/rollback, paths and save behavior retained. Native Windows folder browser remains. CI and real export/DPI acceptance pending. No release publication.

## 4.7.2 checkpoint 14 CI correction
47757041370 failed compilation on all targets (CS0104: TextBox in ViewExportFolderPicker). Replace broad Revit.UI import with UIApplication alias; no behavior change. Re-run pending.

## 4.7.2 checkpoint 15: schematic seed
FishForm moved to owned modal FluentDialog; linked source checklist and collapsible floor groups with per-floor and bulk selection, keyword filtering, separate scrollable geometry/format settings. Retain FishService, saved selection keys, defaults, axis, grouping and dimension limits. Add explicit numeric validation. CI and live schematic generation/DPI acceptance pending.

## 4.7.2 checkpoint 14–15 CI
47757415135 and 47757620373: all four target packages and UI audit passed. User requested interim install candidate: commit 000ef2d447b763353ba711d1d9af927ed58cdce3, Revit2024 artifact 16033320687. No release/channel promotion; practical Revit acceptance pending.

## 4.7.2 checkpoint 16: system legend
Migrated main legend editor to owned WPF FluentDialog with editable typed rows, system color swatches, explicit ordering, view selection, separate formatting settings and validated numeric dimensions. Keep legend analysis/build services, style settings file, color rules, row order and model interaction unchanged. CI pending. No channel promotion.

## 4.7.2 checkpoint 16 CI
47757993367: all four target packages and UI audit passed.

## 4.7.2 checkpoint 17: shared progress
Replaced WinForms ProgressForm internals with ordinary owned WPF FluentProgressView; kept IProgressSink, Show(owner), Close/Dispose, IsDisposed and CancelRequested adapter. Preserve main-thread execution, 100 ms dispatcher pump and OperationCanceledException cancellation. Escape and caption close request cancellation; actual disposal closes the window. Added source-linked light/dark smoke assertions for zero totals, bounded count and cancellation. No model algorithm/loader/channel changes. CI pending; live Revit cancellation/DPI acceptance remains required.

## 4.7.2 checkpoint 18: task reminders
WPF Fluent task toast with theme-aware palette, wrapped/scrollable long text and explicit action buttons. Preserve reminder identity, task/editor navigation, completion, snooze, notification sound, primary-monitor stacking and nonactivation. Retain WS_EX_NOACTIVATE/TOOLWINDOW and explicit WM_MOUSEACTIVATE guard. Track WPF windows independently of WinForms forms, close them on session disposal, restack after show/close and update theme without recreating them. No DockablePane/AppBar registration. CI pending; live Revit foreground focus, multi-notification stacking, DPI and reminder timing must be checked manually.

## 4.7.2 checkpoint 17–18 CI
47758492512 and 47758727513: all four target packages and UI audit passed.

## 4.7.2 checkpoint 19: auxiliary dialogs
Migrated QatSettingsCommand (grouped function list, search, explicit group selection, counts) and DocumentationAuditForm (virtualized typed findings table, pair selection, preserved Excel export) to owned WPF FluentDialog. Preserve QAT function keys, traversal order, saved format and permissions filter, annotation audit limits, source model and command semantics. Group selections apply to all functions in the group, including hidden search results. CI pending. MultiStripSettingsCommand already uses FluentDialog. Bootstrap UpdateWindow is already WPF but is a pinned separate UI snapshot; this build route deliberately reuses the unchanged Bootstrap. Further styling is deferred until a separate full-update package path with version and compatibility evidence is established. No loader/bootstrap changes or publication.

## 4.7.2 checkpoint 20: sheets and rename preview
Migrated ViewsToSheetForm and RenameViewsForm to owned FluentDialog. Preserve titleblock/viewport identity, three placement modes, parameter values, margin limits, INI files and the original SheetsService preview/placement rules. New typed preview and explicit numeric validation. No changes to transaction or model logic. CI pending, manual layout and rename acceptance pending.

## 4.7.2 checkpoint 21: automatic tags and dimensions
AutoTagForm now uses owned WPF FluentDialog; separate command modes with independent layouts, typed pipe-type tag mapping, bulk copy, scoped sections, scrollable dimension options and selection/deletion guard. Preserve all AtOptions fields, existing autotag.ini keys, supported tag/line/dimension identities and existing command/service semantics. Explicit integer range validation for the original zero-decimal numeric fields. No model or Bootstrap changes. CI pending; live Revit placement and manual visual checks required.

## 4.7.2 checkpoint 22: ribbon settings
Migrated RibbonSettingsCommand (ordinary Revit ribbon, not Command Strip) to owned FluentDialog with grouped nested functions, search, counts, expand/collapse, select all and tooltip preference. Preserve independent block and item choices, skip/filter rules, hidden-file names and format, loader refresh callback, settings panel exclusion. No loader, Bootstrap or channel changes. CI pending. Remaining audit must distinguish historical coordination forms, active auxiliary dialogs and native OS/Revit dialogs. Manual visual acceptance pending.

## 4.7.2 checkpoint 23: inline auxiliary dialogs
Source audit found inline WinForms dialogs missed by filename-based inventory. Migrated offset copy, pipe spacing and multi-build settings to owned FluentDialog. Added scoped FluentNumberField with finite, bounded, precision-aware validation. Preserve original option defaults/ranges, save timing, selection and geometry/transaction code. Remaining known inline forms: ModelAnglesCommand and BoxCorrectSettingsCommand; continue complete source audit. No Bootstrap or channel changes. CI pending.

## 4.7.2 checkpoint 20/22 CI
47759271935 and 47759822153: success; all target builds/packages and UI audit passed.

## 4.7.2 checkpoint 24: remaining known inline dialogs
Model angle selection and box correction settings migrated to owned WPF FluentDialog. Keep angle grouping/default selection, picking and restore paths; retain box settings-only versus execute actions, dimensions, two threshold validation and existing model services. Shared numeric field reused. No algorithm, loader or Bootstrap changes. CI pending. Full inventory still required; no visual acceptance claimed.

## 4.7.2 checkpoint 23–24 CI
47760157556: all four builds/packages and UI audit passed. 47760301923: UI audit passed but all four builds failed (CS0136, button local `back` conflicts with existing numeric rotation local). Rename button to restoreButton; no algorithm change. Re-run pending.

## 4.7.2 checkpoint 25: section return, opening check, tag alignment
Migrated SectionReturnSettingsCommand, OpeningCheckCommand settings and both TagAlign settings dialogs to owned WPF FluentDialog. Kept INI keys/format, defaults, selection quick-check path, Revit element picking, scope-dependent visibility, family filters, dimensions/ranges, save timing and tag-reference selection. Added bounded numeric validation via FluentNumberField. Removed WinForms form dependencies from these command windows; Revit TaskDialog and native selection remain unchanged. CI pending. Remaining WinForms forms are the two major analysis windows (ceiling-space and low-height), clear-height settings, and rotate-axis dialog. Bootstrap UpdateWindow remains a separate pinned snapshot; no changes there.

## 4.7.2 checkpoint 26: rotate-axis dialog and source audit
Migrated RotateAxisCommand's angle/branch settings to owned FluentDialog with bounded two-decimal inputs and mutual exclusion. Preserved the existing rotate-axis, connector traversal, transaction and connection validation algorithms. Reworked ui-audit.py to classify WPF FluentDialog, custom WPF windows, WinForms forms using FluentTheme, and remaining WinForms forms separately; it now reports exact outstanding files rather than treating palette application as completion. Static UI inventory remains non-visual. CI pending.

## 4.7.2 checkpoint 25–26 CI
47762369690 failed all four target builds due to namespace collisions introduced by WPF migration: Revit DB/UI names `Visibility`, `Grid`, `TextBox`, `ComboBox`; missing `new` on FilteredElementCollector; missing LINQ using in TagAlign. 47762500212 was launched against the same source set. Fixes are scoped aliases, constructor correction and using directive; no logic changes. Rebuild on commit 0a701 follow-up.


Follow-up static compile review found remaining qualified `Grid.SetColumn` calls in two files despite type aliases; updated to `WpfGrid.SetColumn`. The earlier 47762369690/47762500212 logs exposed namespace/constructor/LINQ errors. Commit 353f7034 contains the primary fixes; this follow-up removes the last two DB.Grid ambiguities before final build rerun.


## 4.7.2 checkpoint 25–26 CI verified
- Commit `f995242fdd5be053df090e85a4489f5c5a84f945`; run 47762773576 completed successfully.
- UI source audit: 46 window/dialog source files; 38 WPF FluentDialog; 5 custom WPF windows; 3 WinForms forms still under FluentTheme; 0 dockable pane registrations/providers.
- Revit compile/package matrix: 2024, 2025, 2026, 2027 all succeeded. The prior failures were fully traced to WPF/Revit API namespace collisions, the missing FilteredElementCollector constructor, missing LINQ import and two remaining Grid.SetColumn references; all corrected before this passing run.
- WPF migrations in this batch: SectionReturn settings, OpeningCheck settings (quick selected-box path unchanged), TagAlign together/settings, RotateAxis settings. Numeric bounds, selection flow, INI formats, ribbon updates and model services preserved.
- Remaining WinForms review targets: `src/Core/CeilingSpace/AbCeilingForm.cs`, `src/Core/ClearHeight/SettingsForm.cs`, `src/Core/LowHeight/LowHeightForm.cs`. They already call FluentTheme.Apply but are not yet accepted as full layout redesign; inspect and redesign individually rather than counting palette application as completion.
- Custom WPF windows still require manual review: Bootstrap UpdateWindow, CommandStrip StripWindow, TkToast and Rollback VersionHistoryWindow. Bootstrap/loader contract intentionally unchanged.
- Next: per-file redesign of the three remaining WinForms windows, then review custom WPF windows and shared control states; after that run regression/NextStart/hot-update/rollback package checks. No live Revit or visual DPI acceptance claimed.


## 4.7.3 WIP: first large settings dialog migration
Replaced the above-ceiling settings form with an owned WPF FluentDialog. Kept AbCeilingService, AbOptions, source/link transforms, INI key/value format, category/workset/level selection semantics, mark settings and the post-dialog PickBox flow unchanged. Added shared WPF RGB color picker; color edits commit only on confirmation. Build and live Revit validation pending.


## 4.7.3 WIP: low-height settings migration
Migrated the low-height settings form to owned WPF FluentDialog with four task-oriented pages. Kept LowHeightService, LhOptions, link/source transforms, dual-zone selection, workset/category/level semantics, INI key/value format, area PickBox flow and post-dialog analysis/draw path unchanged. Reused the WPF RGB color picker. Build and live Revit validation pending.


## 4.7.3 WIP: clear-height settings migration
Migrated the clear-height settings form to owned WPF FluentDialog with four pages, WPF DataGrid for room rules, typed checklists, editable discipline/source assignment rows, color picker and tile-template validation. Preserved CheckSettings and INI schema, room parameter semantics, source defaults, validation ranges, Revit-side RoomReader/PlanRegionTiles calls, and command analysis/transaction flow. Build and live Revit validation pending.


## 4.7.3 WPF migration compile fixes
The first SettingsForm compile exposed the Revit `Grid`/WPF `Grid` ambiguity and an unused non-generic IEnumerable helper. Added an explicit WPF Grid alias, removed the unused helper, and wired the bulk-height button to the rooms enable state. Moved low-height vertical threshold restore into the settings parse path. CI rerun pending.

A follow-up alias check caught an over-broad textual replacement in the WPF alias declaration itself; corrected it to `System.Windows.Controls.Grid` before the next CI run.


## 4.7.3 WIP: full settings migration and acceptance gate
- Version advanced to 4.7.3 on the isolated `dev/update-2.3-multiribbon-4.7.0` branch only; Stable/Alpha branches and the source repo remain untouched.
- Three remaining WinForms settings windows replaced with WPF FluentDialog: above-ceiling, low-height, and clear-height. Revit analysis services and transaction/model-write paths remain separate and unchanged. Existing INI keys, source/link identity, worksets, categories, levels, room rules, discipline overrides and area selection preserved.
- Shared RGB picker added; numeric inputs now have bounded WPF smoke coverage. Source audit is a hard gate: zero WinForms forms and zero native DockablePane registrations.
- Reviewed custom WPF windows: StripWindow is explicitly owned by Revit in CommandStripSession; FluentProgressView and VersionHistoryWindow are owned modal WPF flows; TkToast remains a transient no-activate reminder; Bootstrap UpdateWindow remains unchanged and is covered by the existing UI smoke harness.
- CI acceptance expanded to run actual UI smoke, next-start package verification, sequential same-loader hot update 4.7.1 -> 4.7.2 -> 4.7.3, changed-loader NextStart update, rollback, and Stable/Alpha identity switch. The hot fixture uses the exact pinned 4.7.1 Loader and Bootstrap plus real Core DLLs from prior/current builds; it is test-only and never published.
- Prior run 47765093404 exposed the final WPF/Revit API namespace ambiguities in ClearHeight (Visibility, Color); aliases corrected. Full 4-year CI rerun pending.
- No live Revit acceptance claimed: actual model behavior, visual DPI/multi-monitor layout, command strip placement and dock/undock behavior still require Revit 2024 test host.

Package smoke diagnostic: contract hashes matched exactly across Loader/Core and both hot Core versions; all 21 hot-update/storage assertions passed, including net48 isolated bridge, sequential activation, rollback and changed-loader rejection. The only remaining failure was the test-only Stable descriptor being written with Windows CRLF by Path.write_text; StateCodec intentionally requires canonical LF. The fixture now writes explicit LF bytes. Full rerun pending.


## 4.7.3 CI verification — 2026-12-07
- Branch HEAD before this documentation update: `dfba45dcae561158840bafa025012afa8be8e38a`; workflow run `47767950311` completed successfully for all four targets (Revit 2024, 2025, 2026, 2027) and UI audit.
- Build produced four WIP package artifacts; these are not promoted to Alpha or Stable and are not an end-user release.
- UI source audit: 47 dialog/window source files, 42 WPF FluentDialog, 5 custom WPF windows, 0 WinForms forms, 0 native DockablePane references.
- Smoke evidence in the build job: 24 WPF UI-state assertions; 21 real DLL hot-update metadata/storage assertions; sequential same-loader update, rollback and changed-loader rejection through isolated net48 bridge; 37 package/storage/selection assertions; 9 task persistence assertions. These are source/package/in-process tests and do not execute the Revit host or prove live docking.
- The build job explicitly reports no live Revit activation; native pane smoke states that native Revit docking was not tested. No claim of real-host docking, DPI/multi-monitor visual acceptance, or model-level engineering regression is made.
- Revit 2024 WIP artifact is available in Actions run 47767950311 as artifact `16036482385`; 2025 `16037087173`; 2026 `16037331600`; 2027 `16037815285`. Do not distribute as Stable.
- Next acceptance gate: install the 2024 WIP package in a disposable Revit 2024.3.1 environment, test light/dark theme, DPI 100/125/150/200%, multi-monitor movement, owner/close/reopen lifecycle, long labels and narrow/short windows, then run representative engineering commands against copied test models and verify geometry/results against 4.7.1. Only after that decide whether to promote to Alpha.


## 4.7.3 user-reported pipe spacing follow-up — 2026-12-07
- Follow-up is based on candidate HEAD `ce6b14f4a8c02017a1853f84dae89b4d73332435` on `dev/update-2.3-multiribbon-4.7.0`; VERSION remains 4.7.3. No Alpha, Stable, main, WFAS_Core, PBCord or Calculations changes.
- Root cause of the reported “Трубы не параллельны в пространстве” error: PipeSpacingCommand projected pipe axes to the active plan, then applied a separate 3D cross-product check at 1e-6. That second check rejected pipes whose plan projections are parallel but whose vertical slopes differ. The operation is explicitly plan-projected; complete 3D pipes are translated along a horizontal plan normal, preserving their slope.
- Ribbon change: remove the five pipe alignment/spacing commands from the Networks SplitButton and add them as direct compact buttons to the existing “Выравнивание” panel. The existing QAT settings/runtime already support direct panel buttons, so each command remains independently selectable for the Revit Quick Access Toolbar. Copy with insertion remains in “Сети”.
- Preview change: calculate the distance at the cursor's station along the selected pipe instead of using segment midpoints; supports reversed endpoint order and tiny accepted angular deviations. The displayed value is explicitly identified as axis-to-axis distance in the active plan projection, not clear surface-to-surface clearance.
- Added deterministic geometry tests for cursor-local measurement, reversed endpoints and sloped plan projections, plus a static ribbon/QAT audit. CI is configured to run both checks with the 4.7.3 candidate matrix.
- Implementation commit: `9455524106d095854cfc2de22ba518e25c6a83ac`. CI run `47783309003` completed successfully: UI audit, ribbon/QAT static audit, all 244 network/geometry/update assertions, and Revit 2024/2025/2026/2027 package builds. The 5 alignment-panel buttons and absence of the legacy SplitButton were verified statically. WIP artifact IDs: 2024 `16043702666`, 2025 `16042488254`, 2026 `16042572917`, 2027 `16043752359`. The 2024 package's four SHA256 entries were independently checked. No live Revit execution or model-level acceptance claimed.

- Manual acceptance still required in Revit 2024 on a copied model: sloped pipes with equal and different plan projections, connected runs/groups, actual dimensions versus the preview, button layout and each command's QAT execution. The preview currently reports axis-to-axis distance in the active plan projection; it is not the clear gap between outer pipe surfaces.


## 4.7.4 WIP — inherit elevation toggle stability — 2026-12-07
- User report: activating «Наследовать отметку» made the contextual Revit toggle blink weakly and fail to remain checked.
- Confirmed source cause in the 4.7.3 candidate: the loader invoked the native `RibbonToggleButton.CommandHandler.Execute` while `IsChecked` was false, but did not change `IsChecked` when a command handler existed. The 200 ms timer therefore continued to observe an unchecked button and invoked the command again after the 700 ms cooldown, repeatedly toggling it.
- Fix: emulate the normal toggle order by setting `IsChecked=true` before invoking the handler; latch one activation per visible contextual pipe-tab/button context; after invocation, only reassert the checked UI state and never invoke the command again in that same context. Reset the latch when the contextual button disappears, becomes unavailable, or the plugin mode is switched off/on. Keep the 700 ms delay only as a retry throttle when `CanExecute` is false.
- The plugin's own ribbon button now explicitly shows «Наследовать отметку: вкл» while the mode is enabled, matching the existing toggle conventions for «Автоизоляция» and «Мультипостроение».
- Added a pure activation-gate helper and deterministic regression tests for one-shot activation, stale `IsChecked`, context changes, hidden/disabled buttons and explicit reset. CI also runs a static audit that verifies the handler is invoked only after the checked state is set.
- Candidate version is bumped to 4.7.4 in both Core and Loader. The pinned hot-update smoke fixture versions are shifted to 4.7.5/4.7.6/4.7.7 to avoid colliding with the candidate version. No Alpha, Stable, main, WFAS_Core, PBCord or Calculations changes.
- First CI attempt `47786019347` compiled the Loader/Core but stopped in the hot-update fixture because `hotBaseVersion` remained 4.7.3 while the full candidate was 4.7.4. Corrected the fixture to `hotBaseVersion=4.7.4`, `hotVersion1=4.7.5`, `hotVersion2=4.7.6`, `changedLoaderVersion=4.7.7` in commit `c21fc42cdebd74ae721603695e63e2dc2a8db31c`.
- Final CI run `47786370128` completed successfully for Revit 2024, 2025, 2026 and 2027. UI audit and ribbon/static checks passed; the network/geometry/update harness reported 262 PASS assertions, including all 12 inherit-elevation gate tests. Revit 2024 package artifact `16045210906` (SHA256 outer ZIP `0ef0671536dc76b5b85e763c93d7aaa5d7b7adf44d39c1f1a63e847ea6a9a135`); 2025 `16043204984`; 2026 `16043848364`; 2027 `16044157695`. The 2024 package smoke verified Alpha descriptor, local-source discovery, next-start full update, rollback, EXE-free hot-update contracts, and 24 WPF state assertions.
- No live Revit execution or model-level acceptance claimed. Manual acceptance must verify the plugin toggle stays visibly on, the native contextual toggle remains checked during Pipe / Create Similar / re-entry after Esc, and the command is not toggled repeatedly.


## 4.7.4 WIP — exact 4.7.3 Alpha to 4.7.4 Alpha verification — 2026-12-07
- The package smoke baseline was moved from the older 4.7.1 fixture to the exact 4.7.3 WIP Alpha artifact produced by run `47783309003` (source commit `9455524106d095854cfc2de22ba518e25c6a83ac`). This verifies the actual upgrade path used by the 4.7.3 candidate.
- The first exact-baseline attempt exposed a hard-coded 4.7.1 assumption in `panehost/Verify/Program.cs`. The verifier now receives both baseline and candidate versions from `build.ps1`; it no longer assumes a fixed base version. The hot-update sequence is 4.7.4 -> 4.7.5 -> 4.7.6, with changed Loader 4.7.7.
- The WIP package README now derives its installed baseline version from `baseline.json`, so it correctly says 4.7.3 Alpha -> 4.7.4 candidate.
- Final CI run `47787890244` completed successfully: UI audit and all four Revit build/package jobs (2024, 2025, 2026, 2027). The UI/network test job reported 263 PASS lines, including 12 inherit-elevation gate assertions. Revit 2024 artifact `16045981967` (outer ZIP SHA256 `559cbe82d68e37f872bd5719e44edb71ed454f97660d2b5653226c03a4803dcd`; inner package SHA256 `3830d739baea84e41cff2136b2043e6409a1d7890d9a4617eb1ca98121715a6d`); 2025 `16046021873`; 2026 `16046071669`; 2027 `16046365417`.
- The 2024 package descriptor is `WFAS_Tools|2024|4.7.4|Alpha`; package smoke confirms the pinned 4.7.3 source, candidate identity, local-source discovery/download, NextStart full update and rollback. UI smoke includes 24 WPF state assertions.
- This is still a WIP Alpha candidate, not a Stable release. No live Revit host activation or model-level acceptance is claimed. Manual acceptance remains required for the native contextual toggle under Pipe, Esc/re-entry and Create Similar.


## 4.7.5 WIP — editable ComboBox Fluent theme — 2026-12-07
- User screenshots from the 4.7.4 build showed white editable fields in Pipe Align, Family Parameter Fill and View Export settings.
- Source diagnosis: these controls are WPF editable ComboBoxes. The shared `FluentTable.ThemeResources` themed the outer ComboBox and dropdown items, but did not theme the template's internal `PART_EditableTextBox` or dropdown ToggleButton. The Windows default template therefore retained a light editor surface inside dark dialogs.
- Central fix in `FluentTable.ThemeResources`: apply the owning dialog's Card/Ink/border palette to the editable text editor and dropdown toggle, including caret and text selection. Keep the native WPF ComboBox template, text editing, item selection, keyboard behavior and popup lifecycle; no form-specific overrides and no engineering logic changes.
- Affected existing call sites: PipeAlignForm system parameter selector; FamilyParamForm system and bulk parameter selectors; ViewExportCommands destination-folder selector. All already route through the shared ThemeResources helper.
- Added WPF smoke assertions for editable editor and dropdown surfaces in both light and dark palettes. Existing non-editable ComboBox popup/selection tests remain.
- Candidate version 4.7.5; package smoke baseline is the exact 4.7.4 Alpha WIP artifact from run 47787890244. Hot-update smoke sequence is 4.7.5 -> 4.7.6 -> 4.7.7 with changed Loader 4.7.8.
- WIP only. No Alpha/Stable branch, release, PBCord, Calculations or WFAS_Core changes. CI must pass all Revit 2024–2027 builds and the WPF smoke. Live visual acceptance in Revit is still required; no host test is claimed.


## 4.7.6 WIP — pipe spacing connector document identity — 2026-12-07
- User reproduced the message «Обнаружена внешняя связь соединителя» in «Выставить зазор у труб» and correctly noted that Revit does not permit physical pipe connections to elements in an RVT link.
- Root cause in the 4.7.5 candidate: `ReadState` compared `other.Owner.Document != doc`. This compares managed Document wrappers rather than Revit document identity. Autodesk documents `Document.GetHashCode()` as the same for Document instances representing the same document currently open in the Revit session (including Revit 2024).
- Fix: compare the owner and active document using their documented session hash identities; do not call `Connector.IsConnectedTo` for references owned by another document. Such non-local references are ignored as non-host physical edges instead of aborting the command.
- A connector is now treated as connected for move-planning only when a physical peer in the current document is found. The existing bidirectional graph audit, connector IDs, peer distances, group membership checks, Revit failure rollback and post-commit verification remain in place.
- Added deterministic tests for same-document wrapper identity and different-document identity, and static audit gates to prevent reintroduction of reference comparison or incorrect connected-state derivation.
- First CI compile exposed that the Core project uses explicit shared-source includes; added the new identity helper to `VKiPT.Utilities.Core.csproj` as well as the test project.
- Candidate version 4.7.6 in root and Loader version markers. Full-update baseline is the successful 4.7.4 WIP CI run 47787890244 (commit 55d5e35e3f23c8bee3dfcebdee0e186f687824d8), matching the user's installed 4.7.4 Alpha; smoke verifies direct 4.7.4 -> 4.7.6. Hot-update smoke sequence 4.7.6 -> 4.7.7 -> 4.7.8 with changed Loader 4.7.9.
- WIP only. No Alpha/Stable branch, release, PBCord, Calculations or WFAS_Core changes. CI and live Revit model acceptance are pending.

## 4.7.7 WIP — multi-ribbon persistence and anchored pipe spacing — 2026-12-07
- Confirmed multi-ribbon root cause: showTasks and showVisibility existed only in CommandStripSession; persisted files covered density, position, list mode and hidden buttons, but no active-section state. Loader removed its one-shot Idling hook before waiting for a document, and no startup restore call existed.
- Added versioned per-user command-strip-state.txt under the existing %APPDATA%/VKiPT_Utilities settings folder. Task and visibility strips are persisted independently when opened, toggled or closed. Startup keeps the Idling hook until the first active model, invokes the Core restore bridge, then unsubscribes. Permission checks remain authoritative; an unavailable strip does not overwrite the saved preference.
- Pipe spacing workflow now asks for the target centerline distance before any selection, then lets the user pick the pipe set, then pick a fixed pipe from that set. The fixed pipe remains in place; the selected pipes on both sides are arranged at the requested spacing in the active-plan projection. Existing slope preservation, group handling, connected-network snapshot/verification, pinned-element checks and transaction rollback remain.
- Removed the redundant pre-move confirmation and success popups. Warnings are deleted only inside this command's transaction; Error and DocumentCorruption failures still roll back. No global Revit warning suppression.
- Added deterministic anchor-geometry tests, versioned strip-state tests and static workflow audits. Candidate version 4.7.7, baseline 4.7.6 from successful CI run 47827397624 / commit 9ee5fd3ae7535fa85b11f27a94e45f0772dfc8ee; hot-update smoke 4.7.7 -> 4.7.8 -> 4.7.9, changed Loader 4.7.10.
- WIP only. No Alpha/Stable branch, release, PBCord, Calculations or WFAS_Core changes. Full CI and live Revit acceptance pending.


## 4.7.8 WIP — visibility worksets and AutoGap — 2026-12-07
- Link names in the visibility pane now remain full by default. A persisted per-user “Сокращение наименований” toggle opts into manually entered aliases; an empty alias always falls back to the full link name. The old automatic-shortening preview is removed from the settings table.
- Multi-ribbon labels are updated: “Видимость связи” → “Связанные файлы”; “РН связей” → “Рабочие наборы”. Internal keys remain unchanged so existing hidden-button preferences survive. The Worksets view now lists every host-model UserWorkset and toggles its visibility on the active view, not only worksets containing Revit link instances. Strip settings reload the updated name mode immediately.
- Pipe spacing settings are stored per user (gap, connected network, groups, straight run, manual fixed-pipe choice). The standard command opens the dialog prefilled with the last values. A new “Автозазор” direct ribbon/QAT command skips the settings dialog and uses those values, then prompts for pipe selection and, only when enabled, a manual fixed pipe.
- When manual fixed-pipe selection is disabled, auto-anchor chooses the leftmost pipe for screen-vertical runs and the bottommost pipe for screen-horizontal runs. The pure geometry helper and versioned options codec have regression tests. Existing connection/group verification, rollback and transaction-scoped warning handling remain.
- Candidate version/Loader 4.7.8. Baseline 4.7.7 is the successful CI artifact from run 47873575539 / commit 5eae0aa140d55a7241d4e07a8c3e4f1e83318953. Hot-update smoke pair 4.7.9 → 4.7.10; changed Loader 4.7.11. Loader changes because the new ribbon command has a proxy entrypoint. WIP only; no Alpha/Stable branch, release, PBCord, Calculations or WFAS_Core changes. Full CI and live Revit acceptance pending.


## 4.7.8 WIP — clean Revit 2024 first-install package — 2026-12-08
- Added a separate full first-install package alongside the existing LOCAL_UPDATE archive. It uses the exact Bootstrap, manifest, Loader/Core seed ZIP and release descriptor from the successful Revit 2024 CI candidate; Alpha is explicitly opted in. It does not reuse the legacy installer, MetadataWorker, PowerShell or manual DLL copying.
- The employee-facing installer is a PowerShell-free BAT. It verifies the package SHA256 inventory, checks that Revit is closed, refuses to overwrite user/global WFAS installs or the standalone Command Strip prototype, stages files under the current user's Addins/2024 folder, and activates the manifest only after the Bootstrap payload is staged.
- Added a Windows CI install smoke test for a clean profile, repeat-install refusal and tampered-seed rejection. This validates file deployment and guardrails only; it does not start Revit or claim live host acceptance.
- Candidate remains 4.7.8 WIP Alpha. Stable and all other products remain unchanged. Live first startup and Revit 2024 model acceptance are still required.


## 4.7.9 WIP — Revit Idling-safe Command Strip lifecycle — 2026-12-08
- User diagnostics from Revit 2024.3.10.22 confirmed the startup error: `UIApplication.add_Idling` threw `InvalidOperationException: Can not subscribe to an event during execution of that event!` in `CommandStripSession.Open`. The Loader was restoring the saved strip from its own Idling callback, and Core attempted to subscribe to that same event before the callback returned. The embedded strip was therefore attached and immediately rolled back; the dialog text was not a Windows command-shell failure.
- Removed the nested Core Idling subscription. The Loader's existing Idling callback is now the single pump for one-time startup services, strip restoration, and live strip checks. `TasksHost.RestoreCommandStrip` forwards to `CommandStripSession.OnIdling`; the session uses an ordinary `Tick` method and never adds/removes an Idling handler.
- The pump restores saved sections once per active-document session, ticks an existing session, resets and disposes it when no document is active, and suppresses repeated automatic restore attempts after a failed open. Manual strip commands remain available. The Loader hook is released only during Revit shutdown.
- Updated the multi-strip static audit to reject nested Idling subscriptions and verify the single-pump lifecycle. Existing persisted state format and user settings are unchanged.
- Candidate version/Loader 4.7.9. Baseline is the successful 4.7.7 CI artifact from run 47873575539 / commit 5eae0aa140d55a7241d4e07a8c3e4f1e83318953. Package smoke sequence: 4.7.9 -> 4.7.10 -> 4.7.11, with changed Loader 4.7.12. This is a WIP candidate on `dev/update-2.3-multiribbon-4.7.0`; Alpha, Stable, main, WFAS_Core, PBCord and Calculations remain unchanged.
- CI and live Revit 2024 startup/reopen acceptance are pending. CI can verify compilation and package contracts but cannot prove the Revit host lifecycle.
