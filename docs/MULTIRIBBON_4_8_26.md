# WFAS_Tools 4.8.26 — main-only attached multi-ribbon (Revit 2024)

## Context
The owner reported that Windows DPI compatibility override stopped native Revit crashes while tiling views. Previous journals also reproduced the crash without WFAS loaded. This is a practical observation, not proof that modifying Revit's internal view host is risk-free.

## Implementation
- Restore the existing adaptive WPF view-grid host, with a separate compact strip per visible tiled view (up to six); only the active view's copy is interactive. Reserve real grid space rather than drawing over the view.
- Main mode only: the three strip controls are hidden in Test by Loader 4.7.13, while Find Selected and independent task service remain unchanged. Core's existing Idling bridge disposes the session when switching to Test, preserving saved sections for Work mode.
- Restore independent top/bottom positions and density settings. Keep Commands search hidden; do not modify tag alignment or other engineering commands.
- On the first launch after upgrading, explicitly open a strip from Work mode. Later starts restore saved sections. A separate attachment preference avoids carrying the emergency opt-out forward, but previous interrupted-attachment markers are still honored: if detected, explicitly enable attachment in settings. Unknown builds or explicit opt-out use the owned-window fallback.
- Retain the exact 2024 build allowlist, native host identity and geometry checks, two stable idle samples, suspension before native changes, per-process marker and rollback. Ignore cloaked and explicitly non-activating secondary windows; substantial activatable secondary windows remain blockers. Log the actual reason, rather than a combined foreground/native-window message. Register the WPF input hook only while a host is attached and remove it before detaching.
- Bootstrap 3.0.1 and AddInId unchanged. Loader changes are needed only to make the three main-only buttons disappear reliably in Test mode. Restart Revit to load both components.

## Practical acceptance (not covered by compile/static tests)
1. Start Revit with the user's working DPI override, open a disposable project, enable Tasks and Visibility in Work mode. Verify the strip reserves drawing space and both panels respond.
2. Tile two and then three views, switch focus, zoom and pan; verify separate compact copies and only active-view actions. Switch to tabbed mode. Resize/maximize. Test different DPI if relevant.
3. Switch to Test with strips open: all three ribbon controls vanish; no strip remains after the next Idling callback. Return to Work; the previous sections restore. Find Selected and independent task/QAT commands still work.
4. Open settings/dialogs, move tabs, close and reopen documents; verify no overlapped graphics, lingering grids or disabled inputs. Check the log for matching attach/detach and no rollback failure.
5. Check native geometry with the actual compatibility override. If guard suspends attachment, send command-strip.log; do not bypass the guard by force. Revit host internals are not supported public API, and a native crash cannot be ruled out.
