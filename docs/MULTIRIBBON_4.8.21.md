# WFAS Tools 4.8.21 — mitigation of view-layout crashes (Revit 2024)

## Evidence

Owner reported a crash while placing active views next to each other on 18 Dec 2026 in 4.8.19 (Revit 2024.3.1). Revit journal shows floating view returning to the main window at 10:31:26, CLR exception at 10:31:27. Plugin error log shows Win32Exception (invalid window handle) in WPF HwndHost.BuildOrReparentWindow/GetParent, followed by EnableWindow while unwinding. Command-strip log confirms embedded mode with independent top/bottom strips and no detach before the crash. Similar exceptions existed in earlier versions. This identifies the failure mechanism, not the sole cause; no Revit hosting stack explicitly identifies the plugin.

4.8.19 and 4.8.20 have identical CommandStripSession, EmbeddedStrip, StripWindow and StripView blobs. The prior 250 ms Idling validation cannot guarantee detachment before native WPF/AvalonDock rearranges hosts.

## Mitigation

Use the already implemented independent Revit-owned WPF windows exclusively. No edits to Revit's internal document pane, no DockablePane, no reparenting of native hosts or exception suppression added. The embedded experiment remains in source history, excluded from the Revit 2024 Core compilation. Both sections, theme, density, permissions, menus, quick commands and saved top/bottom positions remain. Geometry is clipped against main drawing area and active graphical view. Narrow/missing/outside views, minimization and unstable layout hide the windows, with automatic recovery after two matching Idling samples. SetWindowPos only targets the plugin's own verified window. The independent strip covers a small edge of the active view rather than reserving space in Revit's document pane; this is intentional until host safety is proven.

## Acceptance

- CI: source audit, pure geometry/gate tests and Revit 2024 Core-only package; existing Loader 4.7.12 and Bootstrap 3.0.1 pins unchanged.
- Live: restart Revit after installing LOCAL_UPDATE, use a saved test model (not unsaved production work); verify both strips, arrange two active views tiled, switch repeatedly, float/dock, minimize/restore, theme/DPI/monitor changes, document switch/close/reopen, both strip positions and menus.
- Compare the same workflow with both strips closed if crash persists. Capture Revit journal, errors.log, command-strip.log. Expected owned-window mode logs, no EMBED attach. No claim that all Revit-native window crashes are prevented.
