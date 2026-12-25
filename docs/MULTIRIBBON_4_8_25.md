# WFAS Tools 4.8.25 — Revit 2024 multiribbon recovery

Supersedes the 4.8.24 attached main mode for the active Revit 2024 platform. A live retest reported invisible panels followed by a fatal native docking/graphics hang. The journal confirms external commands, managed exception code 0xe0434352, destroyed hosted window during docking, CanvasBase assertion and repeated main-thread drawing-lock timeouts. It does not contain a managed stack or prove which add-in triggered the failure. Do not treat the absence of a visible strip as proof that the adaptive path was inactive: its old constructor registered input and view/lifecycle handlers before successful attachment.

## Temporary recovery policy

- Exclude the adaptive pane/session hosts, previous embedded experiment and Win32-positioned strip window from the 2024 Core build. Preserve historical source and other platform code. No private document grid edits, native HWND movement, global input hook, or adaptive document/view event handlers in the active strip path.
- Keep both launch buttons in the main ribbon. On explicit click, show one ordinary separately movable WPF window owned by the Revit main window, with both sections when requested. A multi-open-view or unsupported context is refused with a clear message. This counts inactive tabs too. If the document/active view changes or more than one view opens, close the floating window on the existing Idling pump; do not reopen automatically. No persisted section state is read or overwritten in this temporary mode. Existing positions and appearance preferences are preserved; separate top/bottom locations are unavailable. Menus open by click, not hover, and do not animate transparent popups.
- No automatic strip restoration and no eager visibility startup service in this recovery mode. No changes to Loader/Bootstrap or unrelated engineering tools. Existing tag shelf correction and hidden command search are preserved.
- Restart Revit fully after staging the update; the old session and its callbacks must not remain loaded. Test on a saved disposable model before production use.

## Required live acceptance / isolation

1. Start a clean Revit process with this exact candidate. Do not open the strip. Open two views and tile, tab, switch focus, and untile. Repeat.
2. Close all but one open view. Open each panel; verify an ordinary floating owned window, controls and no command-search button. Open a second view: the strip should close on idle; tile again. When two views are open, a panel request must show a clear refusal and create no strip window.
3. If both baseline and recovery still fail, compare the same model/layout with WFAS_Tools and then all non-Autodesk add-ins disabled for a test session (following local IT procedures). Do not change working installation files or remove other products. Collect fresh Revit journal plus command-strip.log and errors.log.
4. Only after a stable baseline consider a different composition mechanism. Restoring the previous unsupported in-process grid attachment is not an accepted fix.

CI validates compilation, static contracts, pure tests and package integrity, not a live Revit GUI or absence of crashes. No official release or deployment.
