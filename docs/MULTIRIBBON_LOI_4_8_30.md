# WFAS_Tools 4.8.30 — Revit 2024 candidate

## Multi-ribbon
- Ordinary view activation, document opening and dialogs pause command routing but retain verified rows.
- A tab press is not a drag; retain the rows unless there is actual drag/splitter input, native Tile/Tab command or document closing.
- On a native content replacement within the same intact grid, verify process, thread, presentation source, ownership and screen rectangle before rebinding only the host reference. Never reparent the native host.
- A replaced layout uses the existing rollback and reattachment gate. Bounded retries for missing view geometry are allowed only under the existing native safety gate. Genuine WPF faults and failures to restore a live grid retain the crash marker and quarantine.
- Recover a disabled preference only for the latest 4.8.29 session with a verified successful rollback and the exact diagnosed native-host-identity false quarantine.
- A previously verified detached-document window stays visible while temporarily absent from the active document UIView list, until its own verified window/root lifetime ends.

## Parameter fill
- Modeless owner window; all Revit data access through ExternalEvent. Manual grouped mode and scopes retained; LOI OPR six independent rules, LOI RD placeholder, nested-instance transfer.
- Seven allowed model categories. All automatic destinations are instance parameters; manual explicit type assignments retain their previous semantics.
- Systems: one abbreviation per parent; ambiguous choices requested before writes, applied last, optionally remembered locally by parent unique ID and project unique ID; exact changed source invalidates the remembered selection. Cancellation before transaction changes nothing.
- Floors: normalized names of recognized project levels, representative world Z (insertion point/curve midpoint/bounding-box center); choose highest level at or below position. Below-lowest or conflicting names at the same elevation: leave untouched and report.
- Building/section: loaded KFP link, Mass category and workset 1_Формы АР, both values present, actual solid containment and nearest faces/edges in link coordinates. Overlap priority ПЧ. Unknown geometry or conflicting equal distances: leave values unchanged.
- Diameter / size: pipe nominal diameter in mm; fittings use diameter fields 1/2/3 and maximum, or a size string with delimiters; SMNX_PF_т uses native Size. Empty numeric diameter cleared only when Revit supports clearing; missing size is never overwritten.
- Transfer: selected parent instances, matching typed instance parameters in shared descendants; never change a nested type or linked model. Errors listed after transaction. UI remains responsive for model selection outside a request; no nested dispatcher message pump during transactions.

## Revit acceptance (not covered by unit tests)
1. Open a second view, switch tabs, change active project and open/close other dialogs. Confirm no unnecessary strip recreation and correct active-view commands.
2. Detach an active view to another monitor, click its strip, return the view to the main area. Repeat, including tiled views and mixed DPI; confirm no session quarantine.
3. Choose selected scope after opening modeless window. Test each LOI checkbox separately and together on a small representative selection. Confirm compound floor names, pipes and fitting families, multiple systems and memory invalidation, KFP transformed linked forms and overlap/nearest, and error list.
4. Verify manual grouping, nested copy, dark/light theme, resize, update and rollback. Perform complete Revit restart before testing a new Core to eliminate retained modeless instances.
