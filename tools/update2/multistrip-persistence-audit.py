"""Static acceptance checks: attached Revit 2024 layout, mode and recovery contracts."""
from pathlib import Path

root = Path(__file__).resolve().parents[2]

def read(path):
    return (root / path).read_text(encoding="utf-8-sig")

session = read("src/Core/CommandStrip/CommandStripSession.cs")
loader = read("src/Loader/App.cs")
host = read("src/Core/Tasks/TasksHost.cs")
state = read("src/Shared/CommandStripState.cs")
tests = read("tools/network-tests/CommandStripStateTests.cs")
program = read("tools/network-tests/Program.cs")

required = (
    "command-strip-state.txt",
    "LoadSections()",
    "SaveSections(showTasks,showVisibility)",
    "internal static void Restore(UIApplication app)",
    "OpenSession(app,saved.Tasks,saved.Visibility,false)",
)
for item in required:
    if item not in session:
        raise SystemExit("Multi-ribbon persistence contract missing: " + item)
    print("PASS: preserved historical multi-ribbon state contract:", item)

normalized_session = "".join(session.split())
if "internalstaticvoidOnIdling(UIApplicationapp)" not in normalized_session or "current.Tick(app);" not in session:
    raise SystemExit("Core does not expose the shared Idling pump")
if "ui.Idling+=Idle" in normalized_session or "ui.Idling-=Idle" in normalized_session or "IdlingEventArgs" in session:
    raise SystemExit("CommandStripSession must not subscribe to the Idling event it is running inside")
print("PASS: retained legacy source; no nested Idling subscription")

if "public static void RestoreCommandStrip(UIApplication app)" not in host or "CommandStripSession.OnIdling(app)" not in host:
    raise SystemExit("TasksHost does not expose the shared Idling pump")
print("PASS: Core exposes the shared restoration and session-pump bridge")

start = loader.find("static void StartTasksAndCommandStripPump")
end = loader.find("#if !REVIT2024", start)
if start < 0 or end < 0:
    raise SystemExit("Loader command-strip Idling pump not found")
pump = loader[start:end]
if "RestoreCommandStrip" not in pump:
    raise SystemExit("Loader does not invoke the Core pump")
if "app.Idling -= StartTasksAndCommandStripPump;" in pump:
    raise SystemExit("Loader removes the shared Idling pump before Revit shutdown")
if "app.Idling += StartTasksAndCommandStripPump;" not in loader:
    raise SystemExit("Loader does not register the shared Idling pump")
shutdown = loader[loader.find("public Result OnShutdown"):]
if "app.Idling -= StartTasksAndCommandStripPump;" not in shutdown:
    raise SystemExit("Loader does not release the shared Idling pump on shutdown")
print("PASS: Loader retains one Idling hook for strip restoration/ticking and releases it on shutdown")

if "internal static CommandStripState Parse(string value)" not in state or "v1|" not in state:
    raise SystemExit("Versioned command-strip state codec missing")
if "CommandStripStateTests.Run(Check);" not in program or "unknown state version fails closed" not in tests:
    raise SystemExit("Command-strip persistence regression tests are not wired")
print("PASS: versioned state codec and regression tests are wired")


# Shared launch panel, not a second modeless host.
registry=read("src/Shared/ToolsRegistryCatalog.cs")
multi=read("src/Core/MultiBuild/MultiBuild.cs")
diag=read("src/Core/Common/LogSender.cs")
for token in ('bool toolsPanel=p.Name=="Инструменты"', '(toolsPanel||TestPanels.Contains(p.Name)==TestMode)', 'RibbonPanel tk = app.CreateRibbonPanel(TabName, "Инструменты")', 'tk.AddStackedItems(', 'Button("VKiPT_FindSelected","Найти выбранное"'):
    if token not in loader:
        raise SystemExit("Shared ribbon launch regression: "+token)
for token in ('id == "Tasks"', 'id == "VisPane"', 'id == "MultiStripSettings"'):
    if token not in registry:
        raise SystemExit("Shared service entry point missing: "+token)
for token in ('GetModifiedElementIds()', 'Element.GetChangeTypeGeometry()', 'RegisterUpdater(new MultiBuildUpdater(id),doc,true)', 'TryExtension(', 'RestorePreviousIfRolledBack', 'nextMembers.AddRange', 'File.AppendAllLines', 'DEFER missing='):
    if token not in multi:
        raise SystemExit("MultiBuild native continuation/state regression: "+token)
if '"Session Core: " + VersionInfo.Version' not in diag or '"Channel: "' in diag:
    raise SystemExit("Diagnostics must distinguish session core from latest command core")
print("PASS: shared multi-ribbon launch and multibuild continuation/state contracts")

for token in ('if(f.DirectExtend)', 'f.NewPipe=f.Pipe;', 'OnPipeChanged(doc,n,true,false)', 'if(_deferredAmbiguous)'):
    if token not in multi:
        raise SystemExit("MultiBuild merge/recovery regression: "+token)
print("PASS: direct follower extension and constrained deferred replay")


gws=read("src/Core/GwsLength/GwsLengthAnalyzer.cs")
gws_command=read("src/Core/GwsLength/GwsLengthCommand.cs")
gws_renderer=read("src/Core/GwsLength/GwsLengthRenderer.cs")
for token in ("GwsFloorScope(hostDoc,view)", "scope.LevelMatches(source,level)", "room.LevelId.Value", "selectedLots.Contains(room.LotKey)", "NearbyFloor(", "NearbySlab(", "SliceObstacles(", "GwsRoutePlanner.CanMarkTooLong"):
    if token not in gws:
        raise SystemExit("GWS floor/lot/route safety regression: "+token)
if gws.index("var selectedLots=")>gws.index("Чтение приборов текущего этажа"):
    raise SystemExit("GWS shafts must be resolved before fixture collection")
if "UnknownFilter:" not in gws_renderer or ".Run(doc, view, arSources" not in gws_command:
    raise SystemExit("GWS view scope/status rendering not connected")
print("PASS: GWS active-floor and selected-lot contracts; proven length separated from unknown")

assert 'DEFER fitting:' in multi and 'preserveIndividualSlope' in read("src/Core/MultiBuild/MultiBuildGeometry.cs")
assert 'probeZ>=box.MinZ' in gws and 'probeZ<=box.MaxZ' in gws and 'шахта относится к другому уровню' not in gws
print("PASS: multistory shaft geometry and deferred fitting with individual pipe slope")

# 4.8.13: shared shafts and slab search must remain connected to analysis.
for token in ("FindShaftLots(shaftBounds", "GwsRoutePlanner.SlabSearchUpper", "shaftResult.LotShafts", "shaftResult.ConfirmedLots", "selectedLots.Add(room.LotKey)", "maxSlabZ", "shaftResult.IncompleteGeometry"):
    if token not in gws:
        raise SystemExit("GWS shared shaft/slab search regression: "+token)
print("PASS: GWS multi-lot and slab search integration")

# 4.8.14: optional initial down-leg and exclusive shaft-lot assignment.
gws_settings=read("src/Core/GwsLength/GwsLengthSettings.cs")
gws_dialog=read("src/Core/GwsLength/GwsLengthSettingsDialog.cs")
for token in ("TryShaftVerticalLengths", "GwsRoutePlanner.RouteLength(pairInitial", "GwsRoutePlanner.HorizontalBudget(settings.MaxRouteLengthMm,pairInitial", "GwsRoutePlanner.ResolveShaftLot", "Take(1).ToList()"):
    assert token in gws, "GWS initial drop or exclusive lot regression: "+token
assert "UseShaftInitialDrop = false" in gws_settings and "ShaftRiseStartMm = 800" in gws_settings
assert "initialEnabled && riseStartMm > sh" in gws_dialog and "shaftRiseStart.Validate(dialog" in gws_dialog
assert "shaftRiseStart.Box.IsEnabled = enabled" not in gws_dialog
assert "settings.ShaftRiseStartMm" in gws and "GwsRoutePlanner.SlabSearchStart" in gws
assert '"ShaftRiseStartMm\\t"' in gws_settings
assert "route.InitialDropMm" in gws_renderer and "ChooseShaftLot(" in gws_command
print("PASS: GWS optional initial drop and one shaft / one lot integration")

# 4.8.16 surface identity and compliant/diagnostic rendering.
assert "FullVerticalSegments(item,x,y)" in gws and "SurfaceWithinBand(high,toZ,fromZ" in gws
assert "item.Source.Key,sourceKey" in gws and "room.Source.Key" in gws
assert "FindAtXY(point,probe,true)" in gws and "FindAtXY(p,probe,true)" in gws
assert "ShowCompliantRoutes = true" in gws_settings and "settings.ShowCompliantRoutes" in gws_renderer
assert "CompliantColor" in gws_renderer and "LowerBoundOnly" in gws_renderer
assert "DiagnosticRoutes.Add(candidate)" in gws and "DiagnosticSearchLimit" in gws
print("PASS: GWS physical surfaces, actual fixture elevation, diagnostic and compliant outputs")

assert "TryInteriorProbe(hostPoint.Z" in gws and "if(lot.Samples.Count==0)" in gws

# 4.8.17 — riser numbering is independent of active floor.
riser_model=read("src/Core/Risers/RiserModel.cs")
riser_numbering=read("src/Core/Risers/RiserNumbering.cs")
riser_command=read("src/Core/Risers/RiserCommand.cs")
riser_form=read("src/Core/Risers/RiserForm.cs")
assert "LowestAnchor(candidates)" in riser_numbering and "RiserModel.BottomZ(pipe)" in riser_numbering
assert "RiserContinuityPolicy.AssignNumbers" in riser_numbering and "!selected.Contains(u)" in riser_numbering
assert "scope==RiserScope.ActiveView?RiserMode.KeepExisting" in riser_command
assert "_mode.SetOptionEnabled(0,!activeView)" in riser_form
assert "c.IsConnectedTo(r)" in riser_model and "UniqueContinuations(upward)" in riser_model
assert "edge.nb==previous" in riser_model and "gap <= U.Mm(1000)" not in riser_model
assert "if(!p.Set(u.NewValue))" in riser_numbering and "t.Commit()!=TransactionStatus.Committed" in riser_command
print("PASS: riser global continuity, lower anchor, floor-safe numbering and checked writes")

planner=read("src/Shared/GwsRoutePlanner.cs")
assert "SearchDetached(start,end,starts,ends,raw" in gws and "GwsRoutePlanner.FindBestEndpointRoute(start,end,starts,ends" in gws
assert "FindShortestFootprints(pair.a,pair.b" in planner and "GwsRoutePlanner.PreferredShaftLot" in gws
assert "CollectShaftSources(hostDoc)" in gws and "IsShaftObstacle(element)" in gws and "RouteFootprint.FromPoints(shaftPoints)" in gws
assert "clearanceUnverified" not in gws and "GwsRoutePlanner.FindShortest(start,end" not in gws
assert 'viewNaming.AddItem(Button(ViewNamingButton' in loader and '_viewNamingFallback = managementMenu.AddPushButton' in loader and 'if(p.Name==ViewNamingPanel)' in loader and 'button.Visible=true;button.Enabled=true' in loader and 'new PulldownButtonData("VKiPT_SheetsMenu"' not in loader
assert "fixtureSlab.HasValue" in gws and "if(unreliable||result.Count==0)" not in gws
assert "occupiedLabels" in gws_renderer and "НЕ трасса" in gws_renderer and "route.Unverified" in gws_renderer
assert "new RoutePoint(ToMm(route.Shaft.Point.X),ToMm(route.Shaft.Point.Y))" not in gws_renderer
print("PASS: GWS non-orthogonal paths, all linked shafts, local endpoint clearance, no fictitious guides and standalone rename button")

assert 'new PulldownButtonData("VKiPT_MultiStrip"' not in loader and 'CreateRibbonPanel(TabName, "Найти выбранное")' not in loader
assert 'CreateRibbonPanel(TabName, "Мультилента")' not in loader
assert 'VKiPT_MultiStripSettings' in loader and 'RibbonSettingsPolicy.Migrate(hidden,items,true)' in loader and 'items.UnionWith(new[]{"VKiPT_Tasks","VKiPT_VisPane","VKiPT_MultiStripSettings"})' in read('src/Core/Common/RibbonSettingsPolicy.cs')
export=read("src/Core/ViewExport/ViewExportService.cs")
assert 'DwgOutputFiles.PublishFlat(stage,o.Folder)' in export and 'res.Add(Path.Combine(o.Folder,name+".dwg"))' in export
assert 'string runFolder=ExportDirectory(o.Folder,"DWG")' not in export
assert 'DwgOutputFilesTests.Run(Check);' in program
print("PASS: compact shared tools panel and flat DWG bundle publication")

assert "ExpandedSlabSearchUpper" in gws and "BestPerFixture" in gws and "DiagnosticAssignments" in gws
assert "FarthestPerShaft(analysis.Assignments" in gws_renderer and "routes.AddRange(shaft.Reachable)" not in gws_renderer
assert "note.AddLeader(TextNoteLeaderTypes.TNLT_STRAIGHT_L)" in gws_renderer and "leader.End=leaderEnd" in gws_renderer
assert "DrawAllAssignedRoutes" in gws_settings and "UnknownShaftNotes" in gws_renderer
print("PASS: GWS room-height retry, unique fixture assignment, compact leader-backed display")

# 4.8.21 safe default: never edit Revit's internal document pane in the ordinary mode.
window=read("src/Core/CommandStrip/StripWindow.cs")
gate=read("src/Core/CommandStrip/StripPlacementGate.cs")
core_project=read("src/Core/VKiPT.Utilities.Core.csproj")
assert "EmbeddedStrip" not in session and "HwndSource.FromHwnd(main)?.RootVisual" in session and "Grid.SetRow(" not in session and "SetParent(" not in session
assert "CreateContents(false)" in session and "CreateContents(true)" not in session
assert 'Compile Remove="CommandStrip/EmbeddedStrip.cs"' in core_project
assert "new WindowInteropHelper(w).Owner=app.MainWindowHandle" in session
assert "placementGate.Observe(sample)" in session and 'SuspendWindows("waiting for stable view layout",false)' in session
assert "StripPlacementGate.TryFit" in session and "placementGate.Reset()" in session
assert "GetOpenUIViews()" in session and "v.Dispose()" in session
assert "ShowActivated=false" in window and "Topmost=false" in window
assert "h!=new WindowInteropHelper(this).Handle" in window and "windowPid!=ownerPid" in window
assert "String.Equals(previous,sample,StringComparison.Ordinal)" in gate
assert "StripPlacementGateTests.Run(Check);" in program and "StripPlacementGate.cs" in read("tools/network-tests/NetworkTests.csproj")
print("PASS: retained historical owned-window implementation and pure gate tests")

# 4.8.24: build-locked main multiribbon; no test-mode gate.
adaptive=read("src/Core/CommandStrip/AdaptiveStripSession.cs")
pane=read("src/Core/CommandStrip/AdaptivePaneHost.cs")
policy=read("src/Core/CommandStrip/AdaptiveLayoutPolicy.cs")
strip=read("src/Core/CommandStrip/StripView.cs")
settings=read("src/Core/CommandStrip/MultiStripSettingsCommand.cs")
assert 'if(AdaptiveRequested&&AdaptiveLayoutPolicy.Supported(' in session
assert 'private static bool? adaptiveRequested;' in session and 'FaultKey=' in session
assert 'VKiPT.Ribbon.TestMode' in session and 'VKiPT.Ribbon.ExperimentalReady' not in session
assert 'if(!Enabled||!MainMode)return;' in session and 'if(!Enabled||app==null' in session
assert 'if(!Enabled)' in session and 'inactive.Dispose();' in session
assert 'if(TestMode&&MainOnlyMultiribbonControl(id))return false;' in loader
assert 'it.Visible=!items.Contains(it.Name)&&(!TestMode||!MainOnlyMultiribbonControl(it.Name));' in loader
assert 'return id=="VKiPT_Tasks"||id=="VKiPT_VisPane"||id=="VKiPT_MultiStripSettings";' in loader
assert '!CommandStripSession.MainMode' in settings
assert 'CommandStripSession.StopAdaptive();' not in host
assert 'adaptive.IsChecked==true' in settings and 'возможен сбой Revit' in settings and 'ТЕСТ — закрепить' not in settings
assert 'input.PreProcessInput+=BeforeInput;' in adaptive and 'input.PreProcessInput-=BeforeInput;' in adaptive
assert 'ui.ViewActivated+=OnViewActivated;' in adaptive and 'ui.ViewActivated-=OnViewActivated)' in adaptive
assert 'Idling+=' not in adaptive and 'Idling +=' not in adaptive
assert 'if(activeIndex!=active||activeFloating!=floatActive)' in adaptive and 'attached[active].SetActive(true)' in adaptive
assert 'foreach(var h in attached)h.SetActive(false)' in adaptive and 'MarkAdaptiveFaulted()' in adaptive
assert 'TryMap(snapshot,owner,candidates' in adaptive and 'GeometrySeparated(owner)' in adaptive
assert 'SetParent(' not in pane and 'EnableWindow(' not in pane and 'UpdateLayout(' not in pane
assert 'Grid.SetRow(document' in pane and 'grid.RowDefinitions.Remove(topRow)' in pane
assert 'bool enabled=adaptiveActive&&' in strip and '!IsEnabled||!IsVisible' in strip
assert 'AdaptiveLayoutPolicyTests.Run(Check);' in program and 'AdaptiveLayoutPolicy.cs' in read("tools/network-tests/NetworkTests.csproj")
assert 'now-since>=(fast?150:450)' in policy and 'notBefore=now+500' in policy
print("PASS: active adaptive implementation and pure policy tests")

# 4.8.23: suspend before native activation and dialog, no simultaneously live owned HWNDs.
native=read("src/Core/CommandStrip/AdaptiveNativeGuard.cs")
for event,handler in (("ViewActivating","OnViewActivating"),("ViewActivated","OnViewActivated"),("DialogBoxShowing","OnDialogShowing")):
    assert f"ui.{event}+={handler};" in adaptive and f"ui.{event}-={handler})" in adaptive
assert "BeforeNativeChange" in adaptive and "Suspend(reason);" in adaptive
assert "AdaptiveNativeGuard.Safe(owner" in adaptive and "AdaptiveNativeGuard.PointerPressed()" in adaptive
assert "EnumWindows(" in native and "GetAncestor(" in native and "GetAsyncKeyState(" in native
assert "SetWindowPos(" not in native and "SetParent(" not in native and "EnableWindow(" not in native
assert "AdaptiveNativeGuard.RootedIn(host.Handle,owner)" in pane and "OwnsPopup" in strip
assert session.index("adaptive=new AdaptiveStripSession")<session.index("CreateContents(false)") and "adaptive.Tick(app);" in session and "PlaceFallback(app);" in session
assert "if(!AdaptiveAllowed){Dispose();return;}" not in session and "UseFallback(AdaptiveAllowed" in session
print("PASS: active native guard and layout validation")

tags=read("src/Core/TagAlign/TagAlignService.cs")
edge=read("src/Core/TagAlign/TagShelfEdge.cs")
assert tags.count("MeasureShelf(ti,view,u,d,saved[t.Id])")==2
assert "Project(previous.Elbow),Project(previous.End),Project(element)" in tags
assert "shelfLeft = Math.Min(a, b)" in tags and "shelfRight = Math.Max(a, b)" in tags
assert tags.count("TagShelfEdge.Translation(")==2 and "TagShelfEdgeTests.Run(Check);" in program
assert "right-cue.Value<cue.Value-left-tolerance" in edge
print("PASS: tag shelf endpoints, leader-side evidence, alignment and regression test wiring")

# Main attached mode, manual safety opt-out, and next-launch crash recovery.
crash=read("src/Core/Common/CrashLog.cs")
assert "DefaultAttached(Read(" in session and "command-strip-attached.txt" in session
assert "RecoverInterruptedAttachment()" in session and "FileMode.CreateNew" in session
assert "Process.GetProcessById(pid)" in session and "process.StartTime.ToUniversalTime().Ticks==ticks" in session
assert 'File.WriteAllText(Path.Combine(Folder,AttachedFile),"0")' in session
assert "StripLocal.BeginAttachment()" in adaptive and "StripLocal.EndAttachment()" in adaptive and "ok&&!rollbackFailed&&attachmentMarked" in adaptive
assert adaptive.index("h.Prepare(factory")<adaptive.index("StripLocal.BeginAttachment()")<adaptive.index("h.Attach();")
assert "candidates.All(h=>h.CanAttach(owner))" in adaptive and "HasOriginalNativeHost(owner)" in adaptive
assert "ui.Application.DocumentClosing+=OnDocumentClosing;" in adaptive and "ui.Application.DocumentClosing-=OnDocumentClosing)" in adaptive
assert "ui.Application.DocumentOpening+=OnDocumentOpening;" in adaptive and "ui.Application.DocumentOpening-=OnDocumentOpening)" in adaptive
assert "GetGUIThreadInfo(" in native and "GetCapture()" in native and "IsWindowEnabled(owner)" in native
assert "CanInspectAttached(owner" in adaptive and "if(attached.Count==0)" in adaptive
assert "pauseForDialog&&adaptiveCopy&&!CommandStripSession.PauseAdaptiveForContext()" in strip
assert "if (ours && !structural) e.Handled = true;" in crash and "IsStructuralWpfFault(txt)" in crash
assert "if(!AdaptiveAllowed)" in session and "restoreAttempted=true;" in session
preferences=read("src/Core/CommandStrip/StripPreferenceEdit.cs")
assert 'hidden.Add("quick-commands");' in preferences and 'Add("quick-commands",' not in strip and 'StripPreferenceEdit.EffectiveHidden' in session
assert 'choices["quick-commands"]' not in strip and 'new[]{"quick-commands",' not in settings
print("PASS: active attachment and crash markers; native fault logging and hidden search")


# 4.8.26: only main-tab adaptive session is compiled, recovery kept for reference.
import xml.etree.ElementTree as ET
project=ET.fromstring(core_project)
excluded={el.attrib["Remove"] for group in project.findall("ItemGroup")
          if group.attrib.get("Condition")=="'$(RevitVersion)' == '2024'"
          for el in group.findall("Compile") if "Remove" in el.attrib}
assert {"CommandStrip/EmbeddedStrip.cs","CommandStrip/RecoveryCommandStripSession.cs"} <= excluded
assert not excluded.intersection({"CommandStrip/AdaptivePaneHost.cs","CommandStrip/AdaptiveStripSession.cs","CommandStrip/StripWindow.cs"})
assert "#if !REVIT2024\n    // Session-pinned services:" not in session
assert 'command-strip-attached-v2.txt' in session and 'command-strip-attachment-v2-ack.txt' in session
assert 'if(StripLocal.Read(StripLocal.ActivatedFile)!="1")return;' in session
assert 'StripLocal.Save(StripLocal.ActivatedFile,"1");' in session
assert 'if(!CommandStripSession.MainMode){Suspend("test mode");return false;}' not in adaptive
assert adaptive.index('if(!committed){Suspend(')<adaptive.index('HookInput();')
assert 'Remove(UnhookInput);' in adaptive and 'try{UnhookInput();}' in adaptive
assert 'attached.Count==0' in adaptive and 'out string guardReason' in adaptive
assert 'BlockSecondary(cloaked,noActivate' in native and 'DwmGetWindowAttribute(' in native
assert 'taskPosition=Choice' in settings and 'visPosition=Choice' in settings
assert 'bool transparent=!SystemParameters.HighContrast;' in strip
assert '#if !REVIT2024\n            try { if (Permissions.Allowed("VisPane")) VisApp.Ensure(app);' in host
print("PASS: active main-only Revit 2024 attachment, explicit first launch, crash recovery, exact native layout guard and input hook lifecycle")

# 4.8.27: reported false blocker is an inactive WinForms auxiliary window,
# never bypass foreground, GUI thread, or document/native-child safety checks.
assert 'EnumChildWindows(' in native and 'OrdinaryChildTree(hwnd,thread,pid,out detail)' in native
assert 'childThread!=thread||childPid!=pid' in native and 'AdaptiveLayoutPolicy.OrdinaryAuxiliaryChild(name)' in native
assert 'RootedIn(gui.Active,hwnd)' in native and 'RootedIn(gui.Focus,hwnd)' in native and 'RootedIn(gui.Capture,hwnd)' in native
assert 'AdaptiveLayoutPolicy.IgnoreInactiveWinForms(name,sameThread,interacting,ordinary)' in native
assert 'validated inactive WinForms auxiliary windows=' in native
assert 'PendingBlockReason' in adaptive and 'adaptive.PendingBlockReason' in session
assert 'TaskDialogResult.CommandLink2' in session and 'statusSince>=1500' in adaptive
print("PASS: verified-class inactive WinForms exception, bounded child tree, active input rejection and explicit pending feedback")

# 4.8.28: safety targets structural changes, not routine input or hover.
assert 'PostableCommand.TileViews' in adaptive and 'PostableCommand.TabViews' in adaptive
assert 'binding.BeforeExecuted+=OnBeforeLayoutCommand' in adaptive and 'RemoveAddInCommandBinding(binding.RevitCommandId)' in adaptive
assert 'binding.Executed+=' not in adaptive and 'binding.CanExecute+=' not in adaptive
assert 'AdaptiveLayoutPolicy.ShouldProtectSplitter(name,' in adaptive and 'ShouldTrackTabDrag(name,ownedHeader)' in adaptive and 'AdaptiveLayoutPolicy.IsDrag(dragStartX,dragStartY' in adaptive
assert 'Suspend("outside input")' not in adaptive and 'KeyEventArgs key' not in adaptive
assert 'else if(!AdaptiveNativeGuard.CanInspectAttached' in adaptive and 'foreach(var h in attached)h.CloseMenus();' in adaptive
assert 'waiting for resized layout' in adaptive and 'Suspend("suspended: outer pane resized' not in adaptive
assert 'PendingFirstPresentation' in adaptive and 'ADAPTIVE open request still pending' in session
assert 'e.SetRaiseWithoutDelay();' in loader and 'CommandStripIdlePolicy.NeedsIdle(now,due,System.Diagnostics.Stopwatch.Frequency)' in loader
assert 'StopAdaptiveIdle();' in adaptive and 'CommandStripIdlePolicy.Deadline(Stopwatch.GetTimestamp(),Stopwatch.Frequency)' in session and 'deadline-now<=frequency*4' in state
assert 'LoadHoverMenus()=>AdaptiveLayoutPolicy.HoverEnabled' in session and 'changes[StripPreferenceEdit.HoverFile]=StripPreferenceEdit.Flag(hover.IsChecked==true)' in settings
assert 'changes[StripPreferenceEdit.HoverFile]=StripPreferenceEdit.Flag(hoverChoice.IsChecked==true)' in strip and 'if(!hoverMenus||pinned||closed||!IsEnabled)return;' in strip
assert 'CornerRadius=transparent?StripFluentStyle.FlyoutRadius:new CornerRadius(0)' in strip
assert 'if(!adaptiveCopy&&!recoveryWindow&&flyout.AllowsTransparency' in strip
print("PASS: targeted docking protection, bounded idle, idempotent pending opening, configurable hover and transparent rounded popups")

# 4.8.29: independently owned strips for verified detached documents.
floating=read("src/Core/CommandStrip/FloatingStripHost.cs")
assert "FindFloatingDocuments(owner,snapshot.Rects.Values.ToArray())" in adaptive
assert "AdaptivePaneHost.TryFloatingBounds(root,hwnd,views" in native and "other!=pid" in native
assert "SameViewArea(nativeHost,r)" in policy and "(!nativeHost.Valid&&!exactRoot)" in policy
assert "new WindowInteropHelper(w).Owner=owner" in floating and "new StripWindow(owner,v,false)" in floating
assert "SetParent(" not in floating and "Grid.SetRow(" not in floating and "SetWindowPos(" not in floating
assert "OnViewActivating(object sender,ViewActivatingEventArgs e)=>PauseForContext()" in adaptive and "gate.AfterViewActivation" in adaptive
assert "OnDialogShowing(object sender,DialogBoxShowingEventArgs e)" in adaptive and "pair.Value.Count==1" in adaptive
assert "validationDelay=fastAttach?350:750" in adaptive and "layoutOperation" in adaptive
assert "AdaptiveLayoutPolicy.TrySurface" in adaptive and "foreground.ToInt64()" in adaptive
assert "CloseFloating();Suspend(\"dispose\")" in adaptive
print("PASS: verified detached document ownership, no native layout writes outside main, visible-view fast switch")

# 4.8.30: activation is read-only w.r.t. native layout; recover from host replacement.
assert "TryRebindNativeHost(owner)" in adaptive and "retained rows" in adaptive
assert 'WaitForContext("native host transition")' in adaptive and "native document host identity changed" not in adaptive
assert "PresentationSource.FromVisual(current)" in pane and "if(!IsIntact())return false;" in pane
assert "StillOwnsDocument" in floating and "else f.SetActive(false)" in adaptive
assert "OldHostQuarantine(File.ReadLines(log))" in session
assert 'WaitForContext("native host transition")' in adaptive and 'private bool RecoverContext' in adaptive
assert "PauseAdaptiveForContext()" in strip
family=read("src/Core/FamilyParams/FamilyParamForm.cs")
command=read("src/Core/FamilyParams/FamilyParamCommand.cs")
loi=read("src/Core/FamilyParams/LoiFillService.cs")
filler=read("src/Core/FamilyParams/FamilyParamFiller.cs")
assert "_bridge=TasksBridge.Create()" in family and "_bridge.TryRun(app=>" in family
assert "_window.Show();" in family and "f.Show(data.Application.MainWindowHandle)" in command
assert "Dispatcher.Invoke(" not in family and "uidoc.Document" in family
assert "ElementMulticategoryFilter(LoiCategories.ToList())" in filler
assert "t.Commit()!=TransactionStatus.Committed" in loi and "memory.SaveChoices" in loi
assert "LoiDialogs.ChooseSystems" in family and "LoiDialogs.ChooseParameters" in family
print("PASS: view/dialog retention, validated re-dock recovery, modeless LOI external event, category and commit contracts")

# 4.8.32: label density follows verified surface size without removing native rows.
assert "Compact(double width,bool wasCompact)" in policy and "width<(wasCompact?860:740)" in policy
assert "AdaptiveLayoutPolicy.Compact(h.Width,false)" in adaptive
assert "foreach(var h in attached)densityChanged|=h.RefreshDensity()" in adaptive
assert "SetAdaptiveCompact(compact)" in pane and "SetAdaptiveCompact(compact)" in floating
assert "doc.Bounds.Width*96.0/dpi" in floating
assert "density=compact?StripDensity.Minimal:StripLocal.LoadDensity()" in strip
assert "densityButton.Visibility=adaptiveCompact?Visibility.Collapsed:Visibility.Visible" in strip
print("PASS: dynamic per-surface density, restore user preference and preserve existing native row")

assert "SameOpening(sourceFootprint,section,ar)" in gws and "BlockingAt(start,raw,true)" in gws
assert "EndpointOptions(end,endSamples" in gws and "EndpointAllowanceMm" in gws
assert "GwsRoutePlanner.NearestDiagnostics(" in gws and "routes.AddRange(analysis.DiagnosticAssignments)" in gws_renderer
assert "analysis.FixtureDecisions" in gws_command and "analysis.FixtureExclusions" in gws_command
assert "VKiPT.Ribbon.ViewNamingStatus" in loader and '_viewNamingFallback.Visible=!TestMode' in loader
print("PASS: GWS physical opening qualification, all fixture decisions, local alternatives; managed view-naming ribbon and fallback")

# 4.8.36: no global shutdown from incomplete pane inspection or native quarantine.
assert 'TryFindPanes(root,out var panes)' in adaptive and 'waiting for complete pane discovery' in adaptive
assert 'Превышен предел обхода UI.' not in pane and 'AdaptiveLayoutPolicy.TryCollect' in pane
assert 'preference unchanged' in session and 'w.Closed+=(sender,e)=>RequestClose' not in session
assert 'IsPresented' in floating and 'new FloatingStripHost(target,CreateAdaptiveContents)' in session
assert 'button.Visible=true;button.Enabled=true' in loader and 'p.Visible=!TestMode;' in loader
assert '[Владелец]' in read("src/Core/Sheets/ViewNamingRules.cs") and 'InsertToken' in read("src/Core/Sheets/ViewNamingWindow.cs")
print("PASS: incomplete scan, persistent presentation fallback, Russian formula and Work ribbon")

# Bounded recovery after an unvalidated active context and no duplicate strip.
recover=adaptive[adaptive.index("private bool RecoverContext"):adaptive.index("private static string LayoutStamp")]
assert 'message.StartsWith("waiting for active view",StringComparison.Ordinal)' in adaptive
assert "contextRecovery.GraceElapsed(clock.ElapsedMilliseconds)" in recover
assert recover.index("AdaptiveNativeGuard.Safe(")<recover.index("contextRecovery.Recover(safe)")<recover.index('Suspend("context recovery: "')
assert 'case AdaptiveContextAction.Retry' in recover and 'Fail("persistent unvalidated context: "' in recover
assert 'contextRecovery.Reset();' in adaptive and 'contextRecovery.Pause();' in adaptive
assert "owner==mainOwner?attached.Count>0" in adaptive and "validatedDocument!=null&&validatedSurface>=0" in adaptive
assert "retireFallback(owner)" in adaptive and "retireFallback(owner)" in floating
assert 'if(overlay.HasVisibleWindow)return false;' in session and "if(!OwnedFallbackAllowed" in session
assert "MarkAdaptiveRollbackIncomplete()" in adaptive and "RollbackIncompleteKey" in session
assert "IsReady=>active&&placed&&IsPresented" in floating and 'f.SetActive(placed&&d.Handle==active&&validatedDocument!=null&&validatedSurface>=0&&activeFloating==active)' in adaptive
assert 'overlay.SetActive(overlay.Place(target))' in session
assert 'persistent invalid context permits one recovery then session fallback' in read("tools/network-tests/AdaptiveLayoutPolicyTests.cs")
assert "attached[activeIndex].IsReady" in adaptive and "views.All(v=>v.IsDispatchReady)" in pane
assert "IsDispatchReady=>AdaptiveLayoutPolicy.CanDispatch(closed,adaptiveActive,IsEnabled,IsVisible)" in strip
assert "bool Alive()=>loaded&&IsDispatchReady&&CommandStripSession.Enabled" in strip
assert "bool Alive()=>IsDispatchReady && CommandStripSession.Enabled && stack.IsLoaded" in strip
assert "PostQuickCommand(expected,row,()=>Alive()&&ticket==request" in strip
assert "visible inactive strip cannot dispatch; only recovered active visible enabled copy can" in read("tools/network-tests/AdaptiveLayoutPolicyTests.cs")
print("PASS: bounded context recovery, actual presentation readiness, guarded native rollback and exclusive fallback")

# 4.8.51: direct measurement bridge in the existing active-strip service.
vis=read("src/Core/Visibility/VisApp.cs")
shortcut=vis[vis.index("internal string RunMeasurementShortcut("):vis.index("public static VisApp Ensure(")]
assert "CommandStripSession.MainMode,Permissions.Allowed(\"Measurement3D\")" in vis
assert "s.MeasurementView=v is View3D&&!v.IsTemplate&&!doc.IsFamilyDocument;" in vis
assert "SourceViewUid==view.UniqueId" in shortcut and "Equals(expected.SourceDocument,doc)" in shortcut
assert "RunMeasurementAction(stillRequested,app=>MeasurementSession.RunShortcut(app,mode,settings))" in shortcut
assert "RunMeasurementAction(stillRequested,MeasurementSession.ClearShortcut)" in shortcut
assert shortcut.index("Bridge.TryRun(app=>")<shortcut.index("MeasurementShortcutActive=true;")<shortcut.index("action(app);")
assert shortcut.count("SameContext(app)")>=2 and "!stillRequested()" in shortcut and "finally{MeasurementShortcutActive=false;_measurementPending=false;" in shortcut
assert "SuspendAdaptiveForNativeOperation()" not in shortcut and "PauseAdaptiveForContext()" not in shortcut
assert "if(app==null||VisApp.MeasurementShortcutActive)return;" in read("src/Core/CommandStrip/CommandStripSession.cs")
assert "&& !VisApp.MeasurementShortcutActive".replace(" ", "") in strip
cmd=read("src/Core/Measure3D/MeasurementCommand.cs")
quick=cmd[cmd.index("void HandleShortcut("):cmd.index("bool SameView(")]
idle_graphics=cmd[cmd.index("void UpdateGraphics("):cmd.index("void OnIdle(")]
assert quick.count("activate();")==1 and "if(settings){activate();return;}" in quick
assert "if(!settings&&window.IsVisible)window.Hide();" in quick and "bool numeric=Perform(ui,options)" in quick
assert "bridge.TryRun(" not in quick and "window.Show(" not in quick
assert "!cancelled&&!closed&&!disposed&&diagnostic!=null" in quick and "ReportShortcutDiagnostic(mode,diagnostic,diagnosticDetail)" in quick
assert "activate()" not in idle_graphics and "window.Show(" not in idle_graphics
assert "VKiPT.Measure3D.Shortcut.v2" in cmd
assert "MeasurementShortcutPolicy.TwoPoints" in strip and "MeasurementShortcutPolicy.Floor" in strip and "MeasurementShortcutPolicy.TwoPoints" in settings and "MeasurementShortcutPolicy.Floor" in settings
assert "adaptiveCompact?row:visibilityActions" in strip and "StartMeasurement(mode,false)" in strip and "StartMeasurement(mode,true)" in strip
assert "measurementAvailable!=VisApp.MeasurementShortcutsVisible()" in strip
assert "measurement shortcuts persist independent toggle" in read("tools/local-settings-tests/StripPreferencesTests.cs")
# 4.8.54: the compact clear button follows the same active-view lease;
# the actual clear slot changes only temporary result and screen overlay.
assert "MeasurementShortcutPolicy.ShowClear(pointsVisible,floorVisible))AddMeasurementClearButton(measurements)" in strip
clear_ui=strip[strip.index("private void AddMeasurementClearButton("):strip.index("private void UpdateMeasurementButtons(")]
assert all(x in clear_ui for x in ('button.Width=button.Height','button.Click+=','if(!IsDispatchReady','ClearMeasurementShortcut(()=>IsDispatchReady)','AutomationProperties.SetName','ToolTipService.SetShowOnDisabled'))
assert "if(measurementClearButton!=null)" in strip and "measurementClearButton.IsEnabled=enabled;" in strip
clear_api=cmd[cmd.index("internal static void ClearShortcut("):cmd.index("MeasurementSession(UIApplication app")]
assert all(x in clear_api for x in ("AppDomain.CurrentDomain.GetData(ClearSlot)","clear(ui)","Permissions.Allowed","CommandStripSession.MainMode","View3D","view.IsTemplate"))
clear_handler=cmd[cmd.index("clearShortcut=ui=>"):cmd.index("window.Closed+=")]
assert all(x in clear_handler for x in ("!SameView(ui)","if(busy)","if(!panel.HasResult)return;","ClearMeasurement(ui,","mainModeAtOpen!=CommandStripSession.MainMode","Permissions.Allowed"))
assert "HasResult=true" in read("src/Core/Measure3D/MeasurementPanel.cs") and "HasResult=false" in read("src/Core/Measure3D/MeasurementPanel.cs")
clear_impl=cmd[cmd.index("void ClearGraphics("):cmd.index("internal void Measure(")]
assert all(x in clear_impl for x in ("graphics.Clear()","panel.ClearResult()","quickResult=false"))
assert not any(x in clear_api+clear_handler+clear_impl for x in ("StartOrRoute(","window.Show(","activate()","PickObject(","new Transaction(",".Delete(","ClearShortcut(ui)"))
assert "measurement clear appears alongside either or both" in read("tools/local-settings-tests/StripPreferencesTests.cs")
print("PASS: optional persisted Work-only measurement shortcuts, active-view lease, stable layout, direct pick, explicit-only settings, concise errors and bounded ExternalEvent")
