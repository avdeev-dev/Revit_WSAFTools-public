# WFAS_Tools 4.8.27 — false secondary-window blocker

## Evidence
The owner reproduced invisible strips in 4.8.26, Revit 2024 build 24.3.10.22. The fresh command-strip log records START with attached=True, changes to Tasks/Visibility section state, and repeated suspension for a secondary activatable WindowsForms10.Window.8.app.* window on the same UI thread. No attachment starts. This proves the command and 4.8.26 Core are reached; it does not identify which product owns the WinForms window or prove the rest of the attachment path.

## Change
- Keep the main window foreground/enabled checks, menu/resize/input guards, exact layout and native host identity, stability samples and rollback checks.
- Permit only the observed WinForms top-level class family when it is on the main UI thread, not active/focused/capturing/owning a menu or move/size operation, and its entire bounded native child tree consists of ordinary controls on that same process/thread. Unknown, unreadable, native MDI, WPF docking/host and foreign-thread content remains blocked. Do not ignore arbitrary WinForms windows or use hard-coded application hash suffixes.
- A successful auxiliary exception is logged. A rejected helper logs the active-input flag and the unexpected descendant class where applicable. No window titles or document paths are logged.
- If the user clicks a still-invisible blocked section after the diagnostic has persisted, show a clear reason and allow waiting or canceling the pending request instead of silently toggling it off.
- Pinned Loader 4.7.13 and Bootstrap 3.0.1 remain unchanged. Preserve main-only mode, independent positions and hidden Commands search. No engineering commands modified.

## Tests and acceptance
Pure tests cover the reported class shape, same-thread inactive ordinary controls, and refusal of active/cross-thread/unknown/floating document/modal classes and native MDI descendants. Static checks preserve geometry and rollback. Full Revit 2024 CI and exact package validation are separate from live acceptance.

On the owner machine (same working DPI override), open each strip singly and together. The log should progress from validated inactive WinForms auxiliary windows (if present) to stable layout, attach begin and attached and validated. Then tile views, switch focus, untile, switch Work/Test and close/open the model. If the helper contains unknown descendants or another blocker remains, the diagnostic may still suspend intentionally; do not bypass the guard by force. Send the new command-strip log.
