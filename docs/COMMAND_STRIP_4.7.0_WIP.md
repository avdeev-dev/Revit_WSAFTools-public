# WFAS Tools 4.7.0 — Command Strip placement (work in progress)

Base: 4.6.3, `1fecd6e7b01ff270fd04fc797ca8f091fe36be9d`. This is a source-only development checkpoint, not a new release. Existing package version and channels stay unchanged until the complete 4.7.0 candidate is ready.

## Changes
- Independent top/bottom settings for Tasks and Visibility, with migration from the old common position. Same-side strips remain combined; split strips share a single guarded embedded grid owner. Arrow and settings actions schedule recreation on Revit Idling. Closing one split strip leaves the other open.
- Preserve the exact Revit 2024 build/layout gate and validate every inserted row against native host geometry. Unknown layouts use the existing owned floating-window fallback, not DockablePane. Fallback windows are not true docking.
- Command Strip uses the inspected tab-header/ancestor opaque brush where compatible with the Revit theme; otherwise uses a neutral approximate theme-specific fallback. Button fills are low-contrast. Theme changes schedule recreation. Flyouts keep the existing Fluent palette. Visibility label and settings icon updated; old hidden-button keys retained.
- Existing loader/update contracts unchanged. No promotion or release publication.

## Acceptance still required
- Compile Revit 2024/2025/2026/2027; exercise both strips at all four position combinations, independent close and reopen, persistence, view switch, document close, DPI, theme changes, minimize/restore, layout mismatch, and host rollback. Verify no overlapping native drawing area in embedded mode. Verify fallback behavior separately.
- Verify hot update gate while either strip is live and restart behavior. No Revit runtime test has been performed for this checkpoint.
- Remaining 4.7.0 work: main ribbon Test/WFAS, remove highlighting, temporary view properties, audit and restyle all dialogs and title bars, remove unused DockablePane implementation and registrations after dependency review.
