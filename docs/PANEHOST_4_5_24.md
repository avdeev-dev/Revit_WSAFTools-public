# WFAS Tools 4.5.24 PaneHost candidate

Base: the exact 4.5.23 Alpha local-update artifact from workflow run 47561003126 / commit c1e2c987607d3d02a1be50150a86a49787ba0294. Bootstrap remains byte-identical; Loader and Core are rebuilt as 4.5.24. No release, tag, Alpha pointer, Stable pointer or employee distribution is changed.

## Corrections after the failed 4.5.23 live docking test

- Remove automatic switch to a separate WPF window. A timeout or registration failure now reports a visible error; it never silently opens a window that cannot be docked.
- Match the pyRevit lifecycle pattern: wait for Revit's native pane to exist, call Show once, and let the WPF view initialize after Loaded. Use a bounded 60-second wait; no WPF IsVisible gate before Show completes.
- Keep the registered native FrameworkElement stable for the Revit session. Before reusing cached child content, verify it is still attached to the permanent host; recreate only a detached child and never steal a live visual from another parent.
- When a versioned Core service is re-created during a permitted hot activation, explicitly clear its previous detached view from the stable host before registering the new factory. The host retains its placeholder until the new view is created.
- Restore delayed task-list reload and visibility snapshot refresh on the child view's own Loaded/visible transitions. In-flight task reads are invalidated on Unloaded and restarted after rehosting, preventing the previous generation guard from discarding the only initial load.
- Keep both original pane GUIDs and existing task/visibility storage formats.

## Reference implementation review

pyRevit registers one persistent WPFPanel instance and retains it for the Revit session. Its open path calls DockablePane.Show when PaneExists; if Revit has not created the pane window yet, it waits on Idling for up to 60 seconds and then reports a warning. It does not replace a failed dockable pane with an unrelated modeless window. Its shell sample builds content once after the pane is shown and adds it to a stable Grid.

Nice3point.Revit.Toolkit registers a stable pane ID once and sets FrameworkElement/InitialState; FrameworkElementCreator is optional for service-backed construction. It does not implement a custom reparenting or automatic floating-window fallback.

## Verification boundary

CI checks compilation for Revit 2024–2027, WPF lifetime smoke, the deferred-open state machine, local folder package verification, next-start staging and rollback policy. These checks do not prove native docking inside Revit. Live Revit acceptance remains required for right/left/bottom docking, floating and tab docking, repeated close/open, active-view changes, task persistence, visibility refresh and no delayed non-dockable fallback.
