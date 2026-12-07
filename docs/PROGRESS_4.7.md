# WFAS Tools 4.7.1–4.7.3 progress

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
