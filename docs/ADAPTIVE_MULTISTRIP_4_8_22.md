# WFAS Tools 4.8.22 — adaptive multiribbon pilot (Revit 2024)

The existing 4.8.21 owned-window mode is still the default. No Loader/Bootstrap changes. The pilot cannot be enabled outside Test mode or on an unrecognized Revit build. It is not persisted across Revit restarts.

Enable from ВКиПТ Утилиты → Тест → Настройки мультиленты → ТЕСТ — закрепить мультиленту отдельно в каждом окне вида. It is available for build 20241105_1515(x64) / 24.3.10.22 only. Revit has no public API for reserving a separate strip in each document-pane group; this changes verified internal WPF Grid rows and is unsupported. Even with pre-input detach and exact layout checks a native-only or asynchronous layout operation can bypass the guard and crash Revit. Do NOT activate in production/unsaved models.

- One verified pane: configured density, compact when narrow; two to six: one minimal-height strip per visible pane with abbreviated captions and horizontal scroll. Task/visibility top/bottom and button preferences shared across copies. A split group containing multiple tabs receives one strip for the displayed view, not hidden tabs.
- Only the active graphical view's uniquely mapped pane can invoke commands. Click the actual corresponding Revit view first. Inactive copies are disabled; no independent Revit API context exists for them. Existing ExternalEvent context checks retained.
- WPF input outside the strip detaches before layout gestures, cooldown at least 750ms then at least 500ms identical geometry. Native-only events are not guaranteed. The current views are revalidated on the existing Idling pump; no extra Idling callbacks. This conservative policy may briefly hide/reappear strips during ordinary interaction.
- Reject any unrecognized/too narrow group, ambiguous or detached active view, or more than six groups. Visible main window panes only; independent desktop windows are not embedded. An unexpected layout/geometry/rollback fault disables the experiment for the session, logs ADAPTIVE diagnostics to command-strip.log and falls back to owned windows. If rollback is incomplete, restart Revit.
- Old EmbeddedStrip stays excluded. No native SetParent, EnableWindow, HWND subclassing or forced UpdateLayout.

## Pilot acceptance (live Revit, not CI)

Save a disposable local model, start Revit, verify the default and then enable the pilot. Verify a single plan, split 2 and 3 views horizontally/vertically, close and reopen a view, activate each by clicking it, switch tabs, change splitter size, drag a view out and back, minimize/restore, switch theme/DPI, Test → Work, and shut down. Check no invisible/overlapping/residual bars, inactive controls cannot modify other views, top/bottom settings and quick view/command navigation, no crash or residual hooks. If a failure occurs stop testing and send command-strip.log, errors.log, abbreviated journal; use the default mode/restart. CI tests geometry and static wiring only; it cannot establish Revit runtime safety.
