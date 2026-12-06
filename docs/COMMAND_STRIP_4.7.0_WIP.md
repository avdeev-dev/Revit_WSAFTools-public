# WFAS Tools 4.7.0 — Command Strip placement (work in progress)

Base: 4.6.3, `1fecd6e7b01ff270fd04fc797ca8f091fe36be9d`. This is a source-only development checkpoint, not a new release. Existing package version and channels stay unchanged until the complete 4.7.0 candidate is ready.

## Changes
- Independent top/bottom settings for Tasks and Visibility, with migration from the old common position. Same-side strips remain combined; split strips share a single guarded embedded grid owner. Arrow and settings actions schedule recreation on Revit Idling. Closing one split strip leaves the other open.
- Preserve the exact Revit 2024 build/layout gate and validate every inserted row against native host geometry. Unknown layouts use the existing owned floating-window fallback, not DockablePane. Fallback windows are not true docking.
- Command Strip uses the inspected tab-header/ancestor opaque brush where compatible with the Revit theme; otherwise uses a neutral approximate theme-specific fallback. Button fills are low-contrast. Theme changes schedule recreation. Flyouts keep the existing Fluent palette. Visibility label and settings icon updated; old hidden-button keys retained.
- Added a native Temporary View Properties toggle. It uses the existing ExternalEvent bridge, captures view identity and current state, checks read-only/availability, and uses the active view ID to enable or InvalidElementId to disable. No template assignment or view duplication. Button state follows the current view; errors appear in its tooltip.
- Existing loader/update contracts unchanged. No promotion or release publication.

## Acceptance still required
- Compile Revit 2024/2025/2026/2027; exercise both strips at all four position combinations, independent close and reopen, persistence, view switch, document close, DPI, theme changes, minimize/restore, layout mismatch, and host rollback. Verify no overlapping native drawing area in embedded mode. Verify fallback behavior separately.
- Verify temporary properties on a view with assigned template, native control synchronization, view switching, repeated clicks, unavailable/read-only views and restoration of original settings.
- Verify hot update gate while either strip is live and restart behavior. No Revit runtime test has been performed for this checkpoint.
- Remaining 4.7.0 work: main ribbon Test/WFAS, remove highlighting, audit and restyle all dialogs and title bars, remove unused DockablePane implementation and registrations after dependency review.

## Multiribbon and pane retirement checkpoint

- Native ComboBox in first management panel; separate test panels, stable command IDs, shared hidden-item settings and mode-filtered quick-access controls. Working mode is default per session. Experimental commands are guarded at the loader; auto-insulation and multi-build updater callbacks are disabled in working mode, with teardown scheduled in Idling on leaving Test. Existing release channels remain untouched.
- Native DockablePane registration and task/visibility factory paths are removed for every target year; existing update gate remains pinned to the live Command Strip session. Unknown embedded layouts continue to use owned floating strips.
- Removed Highlight feature from ribbon, catalog and proxy; no changes to user-created filters or overrides.
- Common WinForms styles and caption refresh improved. This is not a completed WPF migration or visual acceptance. Legacy title-bar coloring depends on Windows DWM support.

## Window refresh and source cleanup

- Visibility and Command Strip settings migrated to owned WPF dialogs with shared Fluent title bars, controls, responsive scrolling, and original persisted keys. Linked-file settings now use a full-surface themed tab control. Other WinForms dialogs use the improved shared theme; Windows 10 native caption color remains OS-limited. No live visual acceptance yet.
- Removed Highlight core and dedicated assets, obsolete task pane view and loader pane host. Old standalone regression helpers are excluded from the production loader compilation. User-created model filters/overrides and old local history files are not changed.
- Experimental callbacks remain blocked even during rapid mode re-entry until the prior session teardown completes.

- CI exposed shared filtering DTO and rule dependencies in the remaining view-filter/legacy height forms. Extracted these into Common/FilterGraphicsService and FilterGraphicsModel, removed standalone highlight apply and history. No change to existing model overrides.

## 4.7.0 local integration candidate

Version markers advanced to 4.7.0. Packaging is pinned to the successful 4.6.3 Alpha artifact, with identical Bootstrap and manifest; changed Loader/Core require NextStart. No GitHub Release, channel promotion, or production publication. Actual Fluent dialog source and palette are now included in standalone WPF smoke tests. Live host/dark-light/DPI acceptance remains mandatory; remaining legacy WinForms and Bootstrap update window are not claimed migrated.
