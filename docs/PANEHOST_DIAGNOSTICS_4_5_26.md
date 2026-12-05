# WFAS Tools 4.5.26 — Dockable Pane diagnostics candidate

Status: diagnostic candidate only; not a functional fix and not accepted in Revit.

Base:
- Repository: `avdeev-dev/Revit_WSAFTools-public`
- Branch: `dev/update-2.1-panehost-4.5.25`
- Commit: `8f044f7e503ed3ea6fd7e90c5e773d0547514b12`
- Version: `4.5.25`
- Successful four-year candidate workflow: `47567350985`
- Baseline artifact prefix: `Tools-4.5.25-LOCAL-UPDATE-Revit`
- Diagnostic branch: `dev/update-2.1-panehost-4.5.26-diagnostics`

## What the 4.5.25 log establishes

The exception is WPF's `ChildWindowNotCreated` path from `HwndHost.BuildWindow`. WPF throws this when the HWND returned by `BuildWindowCore` is zero or is no longer a valid window. A separate WPF check reports a different exception when the returned HWND is not a child of the requested parent.

The current pane visual trees contain WPF-only controls. There is no explicit `HwndHost`, `WindowsFormsHost`, `ElementHost`, `WebBrowser` or ActiveX host in the Tasks/Visibility view source. The error stack contains no `VKiPT.Utilities` frame. Therefore the source may be Revit's dock host or another native-window host in the process; the existing broad handler cannot distinguish them.

The old handler deliberately marks any `InvalidOperationException` whose stack contains `HwndHost.BuildWindow` as handled. This protects Revit from termination but does not restore the failed HWND or pane.

## Diagnostics added

- Each pane exposes a read-only diagnostic callback to the Core crash logger.
- The callback reports registration, last observed PaneExists/IsShown/ready/document state, request state and last lifecycle action.
- Each live WPF root stores a post-layout snapshot: type, identity, Loaded/Visible state, dispatcher/thread/apartment, presentation source, HwndSource HWND validity/parent/thread/process, content type and visual-tree native HwndHost inventory.
- SourceChanged records old/new presentation sources and the changed element/old parent.
- The WPF dispatcher handler appends both pane snapshots to the same exception record. It does not call Revit API from the WPF exception callback.
- If the page's visual subtree contains no HwndHost, the log makes that explicit. If one exists, its runtime type, HWND validity and parent are recorded.
- Existing exception suppression behavior is unchanged.

## Important limits

CI can validate compilation, pure WPF snapshot code, package identity and checksums. It cannot reproduce Revit's native docking HWND lifecycle. The next live test should reproduce the same drag operation once and capture the new `errors.log` record. Do not promote this candidate to Alpha/Stable employee distribution.

## API reference

Autodesk documents `FrameworkElementCreator` as a callback for creating the pane element when `FrameworkElement` is unset, with WebBrowser as an example of a control that cannot be cached/reused. pyRevit's current implementation uses one retained `Page` per registered pane and a managed provider. The 4.5.25 creator-based change was therefore not evidence of a fix for this pure-WPF UI; 4.5.26 keeps it unchanged only to isolate the new diagnostics from another lifecycle change.

No other product repository, Stable branch, Alpha branch, tag or release is modified.
