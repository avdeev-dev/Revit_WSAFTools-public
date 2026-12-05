# WFAS Tools 4.5.25 — Dockable Pane lifecycle candidate

Status: implementation candidate; not practically accepted in Revit.

Base:
- Repository: `avdeev-dev/Revit_WSAFTools-public`
- Branch: `dev/update-2.1-panehost-4.5.24`
- Commit: `526fa050f4a2d6da80f75652750fed5c2165f6ac`
- Version: `4.5.24`
- Successful baseline package workflow: `47564298024`
- New work branch: `dev/update-2.1-panehost-4.5.25`

## Confirmed failure evidence

The previous live diagnostic recorded:

```text
registered=True
exists=False
documentOpen=True
```

The same investigation recorded `HwndHost.BuildWindowCore` failures in 4.5.17, 4.5.18 and 4.5.22, and the Revit API exception:

```text
The requested dockable pane has not been created yet.
```

Third-party add-ins were disabled during the owner's test without changing the behavior. This makes an add-in conflict unlikely, but does not identify the exact internal WPF exception cause.

The distinction matters:
- `PaneIsRegistered` confirms that the stable pane ID has been registered.
- `PaneExists` confirms that Revit currently has a native pane window, whether hidden or shown.
- `UIApplication.GetDockablePane` throws if the pane has not yet been created. Therefore the loader must not call it before `PaneExists` is true.

## Changes in 4.5.25

1. The provider implements Autodesk's `IFrameworkElementCreator`.
2. `SetupDockablePane` leaves `FrameworkElement` null and supplies `FrameworkElementCreator`.
3. Every Revit request for a pane root receives a fresh WPF `Page`. The loader no longer holds one permanent WPF root for the whole Revit session.
4. A registry tracks roots weakly, so it can reset all still-live roots during a permitted Core hot activation without retaining old visual trees.
5. The Core factory still creates fresh `TkPaneView` / `VisPaneView` instances; their data services, settings and stable pane GUIDs remain unchanged.
6. Deferred opening follows the pyRevit lifecycle: wait for `PaneExists`, then call `GetDockablePane().Show()`. The timeout counts active-document Idling time and is capped to one second per Idling callback; no-document and long busy periods do not consume the whole deadline.
7. No fallback to a separate non-dockable window is introduced.

## API and upstream verification

- Autodesk Revit API 2024 documents `DockablePaneProviderData.FrameworkElementCreator` and `IFrameworkElementCreator`; the interface predates Revit 2024.
- `IFrameworkElementCreator.CreateFrameworkElement()` returns a WPF `FrameworkElement`.
- Nice3point's pinned Revit Dockable Pane skill recommends a stable registered pane ID and supports a `FrameworkElementCreator<T>` for DI-created views.
- pyRevit's dockable panel implementation keeps a stable registered ID and delays `GetDockablePane().Show()` until `PaneExists` is true. Its timeout counts Idling time, capped per callback. The 4.5.25 state machine adopts this lifecycle behavior.
- These references justify the implementation strategy, not live Revit acceptance.

## Validation

Automated checks cover:
- Fresh WPF root per creator request.
- No visual shared between roots.
- Reset of every still-live root after Core activation.
- No reparenting of a visual already owned by another WPF parent.
- Deferred show only after `PaneExists`.
- No timeout while no document is open.
- Long Idling gaps cannot immediately expire the wait.
- Revit 2024–2027 build and package verification, including exact 4.5.24 baseline artifact identity.

These checks do not prove native docking. The following still require an actual Revit session:
- Move the pane right/left/bottom and float it.
- Tab-dock beside Project Browser and Properties.
- Close with the pane X and reopen from the WFAS ribbon.
- Repeat close/open and docking cycles.
- Confirm both Tasks and Filters/Visibility retain content.
- Verify hot activation and next-start update behavior.

No Stable/Alpha branch, tag, release, employee distribution or other product repository is changed by this candidate.
