using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using Autodesk.Revit.DB.Events;

namespace VKiPT.Utilities
{
    // No additional Idling callback. No Revit API calls from the WPF input hook.
    internal sealed class AdaptiveStripSession : IDisposable
    {
        private readonly UIApplication ui;
        private readonly IntPtr mainOwner;
        private readonly Func<IntPtr,bool,bool,StripView[]> factory;
        private readonly InputManager input;
        private readonly Func<IntPtr,IntPtr> fallbackOwner;
        private readonly Func<IntPtr,bool> retireFallback;
        private readonly AdaptiveContextRecovery contextRecovery=new AdaptiveContextRecovery();
        private readonly Stopwatch clock=Stopwatch.StartNew();
        private readonly AdaptiveAttachGate gate=new AdaptiveAttachGate();
        private readonly List<AdaptivePaneHost> attached=new List<AdaptivePaneHost>();
        private long attachedAt,layoutChangedAt;
        private readonly List<FloatingStripHost> floating=new List<FloatingStripHost>();
        private readonly Dictionary<IntPtr,string> floatSamples=new Dictionary<IntPtr,string>();
        private readonly Dictionary<long,int> visibleViews=new Dictionary<long,int>();
        private Autodesk.Revit.DB.Document validatedDocument;
        private long validatedActiveId;
        private int validatedSurface=-1;
        private bool fastAttach,layoutOperation,possibleTabDrag;
        private int dragStartX,dragStartY,recoveryAttempts;
        private long geometryBadSince=-1;
        private long validationDelay=750;
        private IntPtr activeFloating;
        private bool presented,inspectionPaused;
        private readonly List<AddInCommandBinding> layoutBindings=new List<AddInCommandBinding>();
        private bool failed,disposed,changing,rollbackFailed,attachmentMarked,interrupted,inputHooked;
        private string status="",attachedLayout="",nativeNotice="";
        private long statusSince;
        private int activeIndex=-1;

        internal AdaptiveStripSession(UIApplication app,Func<IntPtr,bool,bool,StripView[]> factory,Func<IntPtr,IntPtr> fallbackOwner=null,Func<IntPtr,bool> retireFallback=null)
        {
            ui=app;mainOwner=app.MainWindowHandle;this.factory=factory;this.fallbackOwner=fallbackOwner;this.retireFallback=retireFallback;
            input=InputManager.Current;
            try
            {
                ui.ViewActivating+=OnViewActivating;
                ui.ViewActivated+=OnViewActivated;
                ui.DialogBoxShowing+=OnDialogShowing;
                ui.Application.DocumentClosing+=OnDocumentClosing;
                ui.Application.DocumentOpening+=OnDocumentOpening;
#if REVIT2024
                BindLayoutCommand(PostableCommand.TileViews);
                BindLayoutCommand(PostableCommand.TabViews);
#endif
                CommandStripSession.RequestAdaptiveIdle();
            }
            catch
            {
                disposed=true;
                Unsubscribe();
                throw;
            }
        }

        private void Report(string message)
        {
            if(status==message)return;
            status=message;statusSince=clock.ElapsedMilliseconds;StripLocal.Log("ADAPTIVE "+message);
            if(message=="waiting for stable layout"||message.EndsWith("waiting for geometry validation",StringComparison.Ordinal)||
                message=="waiting for resized layout"||message.StartsWith("waiting for active view",StringComparison.Ordinal)||message=="waiting for detached document layout"||
                message=="waiting for complete pane discovery"||message=="waiting for main WPF root"||message=="waiting for resized strip density")CommandStripSession.RequestAdaptiveIdle();
            else CommandStripSession.StopAdaptiveIdle();
        }

        // Coverage reserves space; readiness permits commands. An unvalidated
        // native row still occupies its grid, so an overlay must not cover it.
        internal bool Covers(IntPtr owner)=>!disposed&&!failed&&
            (owner==mainOwner?attached.Count>0:floating.Any(f=>f.Owner==owner&&f.HasVisibleWindow));
        internal bool HasValidatedActivePresentation=>!disposed&&!failed&&validatedDocument!=null&&validatedSurface>=0&&
            ((activeIndex>=0&&activeIndex<attached.Count&&attached[activeIndex].IsReady)||
             (activeFloating!=IntPtr.Zero&&floating.Any(f=>f.Owner==activeFloating&&f.IsReady)));
        internal bool AnyPresentation=>!disposed&&!failed&&(attached.Any(h=>h.IsPresented)||floating.Any(f=>f.IsPresented));
        internal bool PendingFirstPresentation=>!presented&&!disposed&&!failed;
        internal void RequestProgress()=>CommandStripSession.RequestAdaptiveIdle();
        internal string PendingBlockReason => !disposed&&!failed&&activeIndex<0&&
            status.StartsWith("suspended:",StringComparison.Ordinal)&&clock.ElapsedMilliseconds-statusSince>=1500
            ?status.Substring("suspended:".Length).Trim():null;

        private void BeforeInput(object sender,PreProcessInputEventArgs e)
        {
            if(disposed||failed||attached.Count==0||!CommandStripSession.AdaptiveAllowed)return;
            try
            {
                var mouse=e.StagingItem.Input as MouseEventArgs;
                if(mouse==null)return;
                if(mouse is MouseButtonEventArgs button)
                {
                    if(button.ChangedButton!=MouseButton.Left)return;
                    if(button.ButtonState!=MouseButtonState.Pressed){possibleTabDrag=false;return;}
                    possibleTabDrag=false;
                    var source=mouse.OriginalSource as DependencyObject;
                    if(!(source is System.Windows.Media.Visual))source=Mouse.DirectlyOver as DependencyObject;
                    if(attached.Any(h=>h.OwnsInput(source)))return;
                    bool ownedHeader=attached.Any(h=>h.OwnsHeaderInput(source)),header=false,splitter=false;
                    for(var node=source;node is System.Windows.Media.Visual;node=System.Windows.Media.VisualTreeHelper.GetParent(node))
                    {
                        string name=node.GetType().FullName;
                        header|=AdaptiveLayoutPolicy.ShouldTrackTabDrag(name,ownedHeader);
                        if(AdaptiveLayoutPolicy.IsSplitter(name))
                            for(var parent=System.Windows.Media.VisualTreeHelper.GetParent(node);
                                parent is System.Windows.Media.Visual ancestor;parent=System.Windows.Media.VisualTreeHelper.GetParent(parent))
                                if(AdaptiveLayoutPolicy.ShouldProtectSplitter(name,parent.GetType().FullName,
                                    attached.Any(h=>ancestor.IsAncestorOf(h.Pane)))){splitter=true;break;}
                    }
                    if(splitter){BeforeNativeChange("document splitter input");return;}
                    if(header&&AdaptiveNativeGuard.TryCursor(out dragStartX,out dragStartY))possibleTabDrag=true;
                    return; // Normal tab clicks do not remove a row.
                }
                if(possibleTabDrag&&mouse.LeftButton==MouseButtonState.Pressed&&AdaptiveNativeGuard.TryCursor(out int x,out int y)&&
                   AdaptiveLayoutPolicy.IsDrag(dragStartX,dragStartY,x,y,Math.Max(4,(int)Math.Ceiling(4*StripNative.GetDpiForWindow(mainOwner)/96.0))))
                {
                    possibleTabDrag=false;BeforeNativeChange("document tab drag");
                }
            }
            catch(Exception ex){StripLocal.Log("ADAPTIVE input observation skipped: "+ex.GetType().Name);}
        }

#if REVIT2024
        // Observe the two actual native layout commands, including custom
        // keyboard shortcuts. Do not subscribe to Executed/CanExecute or
        // replace Revit's command implementation. Respect existing bindings.
        private void BindLayoutCommand(PostableCommand command)
        {
            try
            {
                var id=RevitCommandId.LookupPostableCommandId(command);
                if(id==null)return;
                var binding=ui.CreateAddInCommandBinding(id);
                layoutBindings.Add(binding);
                binding.BeforeExecuted+=OnBeforeLayoutCommand;
                StripLocal.Log("ADAPTIVE layout observer: "+command);
            }
            catch(Exception ex){StripLocal.Log("ADAPTIVE layout observer unavailable: "+command+" ("+ex.GetType().Name+")");}
        }
        private void OnBeforeLayoutCommand(object sender,BeforeExecutedEventArgs e)=>BeforeNativeChange("native tile/tab command");
#endif

        private void ClearVisible()
        {
            visibleViews.Clear();validatedDocument=null;validatedSurface=-1;validatedActiveId=0;
        }
        private void DisableCopies()
        {
            foreach(var h in attached)h.SetActive(false);
            foreach(var h in floating)h.SetActive(false);
            activeIndex=-1;activeFloating=IntPtr.Zero;
        }
        // Activation changes what is displayed, not necessarily the pane.
        // Leave the rows and all windows visible; commands are disabled until
        // the active view and any new native host are positively validated.
        internal void PauseForContext()
        {
            if(disposed||failed||!CommandStripSession.AdaptiveAllowed)return;
            if(!input.Dispatcher.CheckAccess()){CommandStripSession.MarkAdaptiveFaulted();return;}
            if(changing){interrupted=true;return;}
            try
            {
                // Do not rebuild or delay a stable row for ordinary events.
                CloseMenus();
                DisableCopies();ClearVisible();
                inspectionPaused=true;
                fastAttach=true;contextRecovery.Pause();
                status="";
                CommandStripSession.RequestAdaptiveIdle();
            }
            catch(Exception ex){Fail("view context transition",ex);}
        }
        private void OnViewActivating(object sender,ViewActivatingEventArgs e)=>PauseForContext();
        private void OnViewActivated(object sender,ViewActivatedEventArgs e)
        {
            if(disposed||failed||!CommandStripSession.AdaptiveAllowed)return;
            if(changing){interrupted=true;return;}
            PauseForContext();
            if(attached.Count==0&&!layoutOperation)gate.AfterViewActivation(clock.ElapsedMilliseconds);
        }
        private void CloseMenus()
        {
            foreach(var h in attached)h.CloseMenus();
            foreach(var f in floating)f.CloseMenus();
        }
        private void OnDialogShowing(object sender,DialogBoxShowingEventArgs e)
        {
            // Modal input is blocked by Revit itself. Keep existing rows intact.
            if(!disposed&&!failed&&!changing&&input.Dispatcher.CheckAccess())CloseMenus();
        }
        private void OnDocumentClosing(object sender,DocumentClosingEventArgs e)=>BeforeNativeChange("document closing");
        private void OnDocumentOpening(object sender,DocumentOpeningEventArgs e)=>PauseForContext();
        private void BeforeNativeChange(string reason)
        {
            if(disposed||failed||!CommandStripSession.AdaptiveAllowed)return;
            if(!input.Dispatcher.CheckAccess()){CommandStripSession.MarkAdaptiveFaulted();return;}
            if(changing){interrupted=true;return;}
            try
            {
                layoutOperation=true;ClearVisible();CloseFloating();
                Suspend(reason);
            }
            catch(Exception ex){Fail(reason,ex);}
        }

        internal bool Suspend(string reason="guard")
        {
            if(reason=="native command"||reason=="test mode"){layoutOperation=true;CloseFloating();}
            gate.Suspend(clock.ElapsedMilliseconds);
            possibleTabDrag=false;geometryBadSince=-1;contextRecovery.Pause();fastAttach=false;
            ClearVisible();
            CommandStripSession.StopAdaptiveIdle();
            if(changing){interrupted=true;return attached.Count==0&&!rollbackFailed;}
            activeIndex=-1;
            attachedLayout="";
            changing=true;
            bool ok=true;
            bool hadAttachment=attached.Count>0;
            if(hadAttachment)StripLocal.Log("ADAPTIVE detach begin: "+reason+"; panes="+attached.Count);
            try
            {
                try{UnhookInput();}catch(Exception ex){ok=false;StripLocal.Log("ADAPTIVE input unhook "+ex.GetType().Name);}
                for(int i=attached.Count-1;i>=0;i--)
                {
                    try{if(!attached[i].Detach())ok=false;}
                    catch(Exception ex){ok=false;StripLocal.Log("ADAPTIVE detach "+ex.GetType().Name);}
                }
                attached.Clear();
                if(ok&&!rollbackFailed&&attachmentMarked)
                {
                    ok=StripLocal.EndAttachment();
                    if(ok)attachmentMarked=false;
                }
                if(!ok)
                {
                    rollbackFailed=true;failed=true;CommandStripSession.MarkAdaptiveRollbackIncomplete();
                    Report("disabled for session: rollback incomplete");
                }
                else if(hadAttachment)
                {
                    StripLocal.Log("ADAPTIVE detach complete: "+reason);
                    if(!disposed&&!failed){status="";CommandStripSession.RequestAdaptiveIdle();}
                }
                return ok&&!rollbackFailed;
            }
            finally{changing=false;}
        }

        private void Fail(string reason,Exception ex=null)
        {
            failed=true;
            CloseFloating();
            CommandStripSession.MarkAdaptiveFaulted();
            Suspend(reason);
            Report((rollbackFailed?"native rollback incomplete; owned-window fallback blocked: ":"native attachment disabled; owned-window fallback: ")+reason+
                (ex==null?"":" ("+ex.GetType().Name+")"));
            if(ex!=null)CrashLog.Write(ex,"мультилента: адаптивный режим");
        }

        private static bool BusyInput()=>AdaptiveNativeGuard.PointerPressed()||Mouse.Captured!=null||Mouse.LeftButton==MouseButtonState.Pressed||
            Mouse.RightButton==MouseButtonState.Pressed||Mouse.MiddleButton==MouseButtonState.Pressed;

        // A single snapshot in the existing Revit Idling context. No UIView
        // or Revit View is retained in the floating window instances.
        private sealed class ViewSnapshot
        {
            internal Autodesk.Revit.DB.Document Document;
            internal long ActiveId;
            internal StripScreenRect Active;
            internal readonly Dictionary<long,StripScreenRect> Rects=new Dictionary<long,StripScreenRect>();
        }
        private static ViewSnapshot ReadViews(UIApplication app)
        {
            var uidoc=app.ActiveUIDocument;
            var view=uidoc?.ActiveGraphicalView;
            if(view==null)return null;
            var snap=new ViewSnapshot{Document=uidoc.Document,ActiveId=view.Id.Value};
            var open=uidoc.GetOpenUIViews();
            try
            {
                foreach(var v in open)
                {
                    try
                    {
                        using(var r=v.GetWindowRectangle())
                        {
                            var bounds=new StripScreenRect(r.Left,r.Top,r.Right,r.Bottom);
                            if(bounds.Valid&&!snap.Rects.ContainsKey(v.ViewId.Value))snap.Rects.Add(v.ViewId.Value,bounds);
                        }
                    }
                    catch(Autodesk.Revit.Exceptions.InvalidOperationException){/* A hidden or closing UIView may not have geometry. */}
                    catch(System.InvalidOperationException){/* A view may disappear during activation. */}
                }
                return snap.Rects.TryGetValue(snap.ActiveId,out snap.Active)?snap:null;
            }
            finally{foreach(var v in open)v.Dispose();}
        }

        private bool OwnsPopup(IntPtr hwnd)=>
            attached.Any(p=>p.OwnsPopup(hwnd))||floating.Any(p=>p.OwnsWindow(hwnd))||(fallbackOwner?.Invoke(hwnd)??IntPtr.Zero)!=IntPtr.Zero;
        private IntPtr ForegroundOwner(IntPtr owner,AdaptiveNativeGuard.FloatingDocument[] docs)
        {
            var fg=StripNative.GetForegroundWindow();
            var fallback=fallbackOwner?.Invoke(fg)??IntPtr.Zero;
            if(fallback!=IntPtr.Zero)return fallback;
            if(fg==owner||attached.Any(h=>h.OwnsPopup(fg)))return owner;
            var f=floating.FirstOrDefault(h=>h.OwnsWindow(fg));
            if(f!=null)return f.Owner;
            return docs.Any(d=>d.Handle==fg)?fg:IntPtr.Zero;
        }
        private void CloseFloating()
        {
            foreach(var f in floating.ToArray())f.Dispose();
            floating.Clear();floatSamples.Clear();activeFloating=IntPtr.Zero;
        }
        private void SyncFloating(AdaptiveNativeGuard.FloatingDocument[] docs,IntPtr active)
        {
            foreach(var f in floating.ToArray())
                if(!docs.Any(f.Matches))
                {
                    if(!f.StillOwnsDocument){f.Dispose();floating.Remove(f);}
                    else f.SetActive(false); // inactive document: keep only our already-proven owned window
                }
            foreach(var key in floatSamples.Keys.ToArray())
                if(!docs.Any(d=>d.Handle==key))floatSamples.Remove(key);
            foreach(var d in docs)
            {
                var f=floating.FirstOrDefault(h=>h.Matches(d));
                if(f==null)
                {
                    if(BusyInput())continue;
                    var sample=System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(d.Root)+"|"+d.Bounds;
                    if(!floatSamples.TryGetValue(d.Handle,out string previous)||previous!=sample)
                    {floatSamples[d.Handle]=sample;CommandStripSession.RequestAdaptiveIdle();continue;}
                    try
                    {
                        f=new FloatingStripHost(d,factory);floating.Add(f);
                        StripLocal.Log("ADAPTIVE detached document strip created; dpi="+StripNative.GetDpiForWindow(d.Handle));
                    }
                    catch(Exception ex)
                    {CrashLog.Write(ex,"мультилента: вынесенный вид");continue;}
                }
                try
                {
                    if(BusyInput())
                    {
                        if(d.Handle!=active)f.SetActive(false);
                        continue;
                    }
                    // Hide the previous owned fallback before showing an
                    // adaptive copy on the same document window.
                    bool placed=f.Place(d,retireFallback);
                    f.SetActive(placed&&d.Handle==active&&validatedDocument!=null&&validatedSurface>=0&&activeFloating==active);
                    if(placed)presented=true;
                }
                catch(Exception ex)
                {
                    CrashLog.Write(ex,"мультилента: размещение в вынесенном виде");
                    f.Dispose();floating.Remove(f);floatSamples.Remove(d.Handle);
                }
            }
        }

        internal bool Tick(UIApplication app)
        {
            if(disposed||failed||changing||!CommandStripSession.AdaptiveAllowed)return false;
            if(!AdaptiveLayoutPolicy.Supported(app.Application.VersionNumber,app.Application.VersionBuild))
            {Suspend();Report("unsupported Revit build; suspended");return false;}
            try
            {
                var owner=app.MainWindowHandle;
                ViewSnapshot snapshot;
                try{snapshot=ReadViews(app);}
                catch(Autodesk.Revit.Exceptions.InvalidOperationException){snapshot=null;}
                catch(System.InvalidOperationException){snapshot=null;}
                if(snapshot==null)
                {
                    CloseMenus();DisableCopies();ClearVisible();
                    if(attached.Count>0)return RecoverContext("active view unavailable",owner,null);
                    Report("waiting for active view");return floating.Count>0;
                }
                var docs=AdaptiveNativeGuard.FindFloatingDocuments(owner,snapshot.Rects.Values.ToArray());
                bool IsDocument(IntPtr hwnd)=>docs.Any(d=>d.Handle==hwnd&&StripNative.IsWindow(hwnd)&&
                    ReferenceEquals(HwndSource.FromHwnd(hwnd)?.RootVisual,d.Root)&&d.Root.IsLoaded&&d.Root.IsVisible);
                // No changes during native move, modal UI or foreign foreground.
                // Proven detached documents count as Revit document windows.
                if(attached.Count==0)
                {
                    if(!AdaptiveNativeGuard.Safe(owner,OwnsPopup,out string guardReason,IsDocument))
                    {
                        foreach(var f in floating)f.CloseMenus();
                        // A dialog or other app does not destroy any real document surface.
                        // Preserve proven windows; defer all layout work until safe.
                        gate.Suspend(clock.ElapsedMilliseconds);
                        nativeNotice="";Report("suspended: "+guardReason);return false;
                    }
                    if(nativeNotice!=guardReason)
                    {
                        nativeNotice=guardReason;
                        if(!string.IsNullOrEmpty(nativeNotice))StripLocal.Log("ADAPTIVE native guard: "+nativeNotice);
                    }
                    if(BusyInput()){gate.Suspend(clock.ElapsedMilliseconds);Report("suspended: pointer gesture");return false;}
                }
                else if(!AdaptiveNativeGuard.CanInspectAttached(owner,OwnsPopup,out bool otherForeground,IsDocument))
                {
                    foreach(var h in attached)h.CloseMenus();
                    foreach(var f in floating)f.CloseMenus();
                    inspectionPaused=true;
                    contextRecovery.Pause();
                    CommandStripSession.StopAdaptiveIdle();
                    return true;
                }
                if(inspectionPaused)
                {
                    inspectionPaused=false;
                    if(activeIndex<0){status="";CommandStripSession.RequestAdaptiveIdle();}
                }
                var root=HwndSource.FromHwnd(owner)?.RootVisual as FrameworkElement;
                if(root==null||root.GetType().FullName!="UIFramework.MainWindow"||!root.Dispatcher.CheckAccess())
                {
                    DisableCopies();ClearVisible();
                    if(attached.Count>0)return RecoverContext("main WPF root unavailable",owner,IsDocument);
                    Report("waiting for main WPF root");return floating.Count>0;
                }
                if(!AdaptivePaneHost.TryFindPanes(root,out var panes))
                {
                    // Incomplete discovery is not evidence that a pane closed.
                    // Keep the last proven attachment; retry on a subsequent idle.
                    Report("waiting for complete pane discovery");
                    if(attached.Count==0)return floating.Count>0;
                    panes=attached.Select(h=>h.Pane).ToArray();
                }
                bool WaitForContext(string reason)=>RecoverContext(reason,owner,IsDocument);
                var foreground=ForegroundOwner(owner,docs);
                foreach(var f in floating.ToArray())
                    if(!docs.Any(f.Matches))
                {
                    if(!f.StillOwnsDocument){f.Dispose();floating.Remove(f);}
                    else f.SetActive(false); // inactive document: keep only our already-proven owned window
                }
                if(attached.Count>0)
                {
                    if(attached.Any(h=>!panes.Contains(h.Pane)||!h.IsIntact()))
                    {
                        // A replaced pane is not itself a crash. Roll back only
                        // our own rows. Suspend quarantines only failed rollback.
                        if(Suspend("document layout changed"))Report("waiting for stable layout");
                        return false;
                    }
                    if(panes.Length!=attached.Count)
                    {Suspend("additional document panes detected");Report("waiting for stable layout");return false;}
                    if(attached.Any(h=>!h.HasOriginalNativeHost(owner)))
                    {
                        DisableCopies();ClearVisible();
                        if(attached.All(h=>h.HasOriginalNativeHost(owner)||h.TryRebindNativeHost(owner)))
                        {
                            attachedAt=layoutChangedAt=clock.ElapsedMilliseconds;
                            validationDelay=150;fastAttach=true;geometryBadSince=-1;
                            StripLocal.Log("ADAPTIVE replaced native view host, retained rows");
                            Report("waiting for resized layout");
                            return true;
                        }
                        // Re-docking sometimes briefly has no visible native host.
                        // Keep intact rows and retry until the new content is available.
                        if(WaitForContext("native host transition"))return true;
                        return false;
                    }
                    string stamp=LayoutStamp(owner,attached);
                    if(attachedLayout!=stamp)
                    {
                        attachedLayout=stamp;layoutChangedAt=clock.ElapsedMilliseconds;
                        DisableCopies();ClearVisible();
                        Report("waiting for resized layout");
                        return true;
                    }
                    if(clock.ElapsedMilliseconds-attachedAt<validationDelay||clock.ElapsedMilliseconds-layoutChangedAt<(fastAttach?150:450))
                        return true;
                    if(!TryMap(snapshot,owner,attached,docs,foreground,out int active,out _,out IntPtr floatActive,true))
                    {
                        // Transient view activation/geometry: retain intact rows,
                        // disable commands until the next validated active view.
                        DisableCopies();ClearVisible();
                        if(WaitForContext("view geometry transition"))return true;
                        return false;
                    }
                    if(attached.Any(h=>!h.GeometrySeparated(owner)))
                    {
                        DisableCopies();ClearVisible();
                        if(geometryBadSince<0)geometryBadSince=clock.ElapsedMilliseconds;
                        if(clock.ElapsedMilliseconds-geometryBadSince<1200){Report("waiting for resized layout");return true;}
                        if(BusyInput()||!AdaptiveNativeGuard.Safe(owner,OwnsPopup,out _,IsDocument))
                        {geometryBadSince=-1;Report("waiting for resized layout");return true;}
                        if(++recoveryAttempts>3){Fail("persistent native view overlaps strip");return false;}
                        if(Suspend("transient geometry recovery"))Report("waiting for stable layout");
                        return false;
                    }
                    geometryBadSince=-1;recoveryAttempts=0;contextRecovery.Reset();
                    // The native row is already verified. Changing our own
                    // controls' height is sufficient; do not detach/recreate it.
                    if(!BusyInput())
                    {
                        bool densityChanged=false;
                        foreach(var h in attached)densityChanged|=h.RefreshDensity();
                        if(densityChanged)
                        {
                            attachedAt=layoutChangedAt=clock.ElapsedMilliseconds;
                            validationDelay=150;fastAttach=true;
                            ClearVisible();DisableCopies();
                            CommandStripSession.RequestAdaptiveIdle();
                            Report("waiting for resized strip density");
                            return true;
                        }
                    }
                    if(activeIndex!=active||activeFloating!=floatActive)
                    {
                        foreach(var h in attached)h.SetActive(false);
                        if(active>=0)attached[active].SetActive(true);
                        activeIndex=active;activeFloating=floatActive;presented=true;
                    }
                    foreach(var h in attached)h.Pulse();
                    SyncFloating(docs,floatActive);
                    layoutOperation=false;
                    if(docs.All(d=>floating.Any(f=>f.Matches(d))))
                    {Report("attached and validated: "+attached.Count+" pane(s); detached="+floating.Count);CommandStripSession.StopAdaptiveIdle();}
                    else Report("waiting for detached document layout");
                    return true;
                }
                // Independent strips on detached documents do not require a
                // valid main grid or an active view inside the main drawing.
                if(TryMap(snapshot,owner,Array.Empty<AdaptivePaneHost>(),docs,foreground,out _,out _,out IntPtr onlyFloat,true))
                {
                    activeFloating=onlyFloat;
                    SyncFloating(docs,onlyFloat);
                }
                else
                {
                    ClearVisible();activeFloating=IntPtr.Zero;
                    SyncFloating(docs,IntPtr.Zero);
                }
                if(BusyInput()){gate.Suspend(clock.ElapsedMilliseconds);Report("suspended: pointer gesture");return false;}
                if(panes.Length==0&&docs.Length>0)
                {
                    TryMap(snapshot,owner,Array.Empty<AdaptivePaneHost>(),docs,foreground,out _,out _,out _,true);
                    layoutOperation=false;
                    if(docs.All(d=>floating.Any(f=>f.Matches(d)))){Report("detached document windows: "+floating.Count);CommandStripSession.StopAdaptiveIdle();}
                    else Report("waiting for detached document layout");
                    return floating.Count>0;
                }
                if(panes.Length<1||panes.Length>6){gate.Suspend(clock.ElapsedMilliseconds);Report("suspended: visible document pane count="+panes.Length);return false;}
                var candidates=panes.Select(AdaptivePaneHost.Inspect).ToArray();
                if(candidates.Any(h=>h==null)||!TryMap(snapshot,owner,candidates,docs,foreground,out _,out string sample,out _,false))
                {gate.Suspend(clock.ElapsedMilliseconds);Report("suspended: unrecognized or narrow layout");return false;}
                // The sample identifies real hosts, not the currently selected
                // view. Focus switching does not reset a stable layout.
                if(!gate.Observe(sample,clock.ElapsedMilliseconds)){Report("waiting for stable layout");return false;}
                attachedLayout=LayoutStamp(owner,candidates);
                interrupted=false;
                changing=true;
                bool committed=false;
                try
                {
                    foreach(var h in candidates)
                    {
                        attached.Add(h);
                        h.Prepare(factory(owner,AdaptiveLayoutPolicy.Compact(h.Width,false)||h.Pane.ActualHeight<240,true));
                        if(interrupted)break;
                    }
                    if(!interrupted&&CommandStripSession.AdaptiveAllowed&&attached.Count==candidates.Length&&
                        AdaptiveNativeGuard.Safe(owner,OwnsPopup,out _,IsDocument)&&!BusyInput()&&
                        attachedLayout==LayoutStamp(owner,candidates)&&candidates.All(h=>h.CanAttach(owner))&&
                        (retireFallback==null||retireFallback(owner))&&
                        AdaptiveNativeGuard.Safe(owner,OwnsPopup,out _,IsDocument)&&!BusyInput())
                    {
                        if(!StripLocal.BeginAttachment())throw new InvalidOperationException("Cannot create layout recovery marker.");
                        attachmentMarked=true;
                        StripLocal.Log("ADAPTIVE attach begin; panes="+candidates.Length);
                        foreach(var h in candidates)
                        {
                            if(interrupted||!CommandStripSession.AdaptiveAllowed){interrupted=true;break;}
                            h.Attach();
                        }
                        committed=!interrupted;
                        if(committed){attachedAt=clock.ElapsedMilliseconds;layoutChangedAt=attachedAt;activeIndex=-1;validationDelay=fastAttach?350:750;}
                    }
                }
                finally{changing=false;}
                if(!committed){Suspend("attachment preflight changed");Report("suspended: attachment preflight changed");return false;}
                HookInput();
                Report("attached "+attached.Count+" pane(s); waiting for geometry validation");
                return true;
            }
            catch(Exception ex){Fail("inspection/attachment",ex);return false;}
        }

        // A transient failure leaves the row visible but commands disabled.
        // After a bounded grace period, a safe idle may restore our grid and
        // try attachment once more. Persistent failure selects the owned
        // fallback for this session; the requested preference is unchanged.
        private bool RecoverContext(string reason,IntPtr owner,Func<IntPtr,bool> isDocument)
        {
            if(BusyInput())
            {
                contextRecovery.Pause();inspectionPaused=true;CommandStripSession.StopAdaptiveIdle();
                return true;
            }
            if(inspectionPaused){inspectionPaused=false;status="";}
            Report("waiting for active view: "+reason);
            if(!contextRecovery.GraceElapsed(clock.ElapsedMilliseconds))return true;
            bool safe=AdaptiveNativeGuard.Safe(owner,OwnsPopup,out _,isDocument)&&!BusyInput();
            switch(contextRecovery.Recover(safe))
            {
                case AdaptiveContextAction.Wait:
                    inspectionPaused=true;CommandStripSession.StopAdaptiveIdle();
                    return true;
                case AdaptiveContextAction.Retry:
                    StripLocal.Log("ADAPTIVE context recovery: "+reason+"; retry after clean rollback");
                    CloseFloating();
                    if(Suspend("context recovery: "+reason))Report("waiting for stable layout");
                    return false;
                default:
                    Fail("persistent unvalidated context: "+reason);
                    return false;
            }
        }

        private static string LayoutStamp(IntPtr owner,IEnumerable<AdaptivePaneHost> panes)=>
            StripNative.GetDpiForWindow(owner)+"|"+string.Join("|",panes.Select(p=>p.OuterLayoutStamp()));

        private bool TryMap(ViewSnapshot snapshot,IntPtr owner,IReadOnlyList<AdaptivePaneHost> panes,
            AdaptiveNativeGuard.FloatingDocument[] docs,IntPtr foreground,out int index,out string sample,
            out IntPtr floatingActive,bool remember)
        {
            index=-1;sample=null;floatingActive=IntPtr.Zero;
            var rects=new List<StripScreenRect>();
            var owners=new List<long>();
            foreach(var p in panes)
            {
                if(!p.TryRectangle(owner,out var r))return false;
                rects.Add(r);owners.Add(owner.ToInt64());
            }
            if(panes.Count>0&&!AdaptiveLayoutPolicy.ValidLayout(rects))return false;
            foreach(var d in docs){rects.Add(d.Bounds);owners.Add(d.Handle.ToInt64());}
            if(!AdaptiveLayoutPolicy.TrySurface(snapshot.Active,rects,owners,foreground.ToInt64(),out int active))return false;
            // Do not infer hidden tabs as visible when several different view
            // IDs report the same rectangle. The active view is known exactly.
            if(remember)
            {
                ClearVisible();validatedDocument=snapshot.Document;validatedActiveId=snapshot.ActiveId;validatedSurface=active;
                var matches=new Dictionary<int,List<long>>();
                foreach(var pair in snapshot.Rects)
                    if(AdaptiveLayoutPolicy.TrySurface(pair.Value,rects,owners,0,out int surface))
                    {
                        if(!matches.TryGetValue(surface,out var ids))matches[surface]=ids=new List<long>();
                        ids.Add(pair.Key);
                    }
                foreach(var pair in matches)
                    if(pair.Value.Count==1&&pair.Key!=active)visibleViews[pair.Value[0]]=pair.Key;
                visibleViews[snapshot.ActiveId]=active;
            }
            if(active<panes.Count)index=active;
            else floatingActive=docs[active-panes.Count].Handle;
            sample=string.Join("|",panes.Select((p,i)=>System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(p.Pane)+":"+p.HostStamp+":"+rects[i]))+
                "|"+LayoutStamp(owner,panes)+"|"+string.Join("|",docs.Select(d=>d.Handle+":"+d.Bounds));
            return true;
        }

        private void HookInput()
        {
            if(inputHooked)return;
            input.PreProcessInput+=BeforeInput;
            inputHooked=true;
        }
        private void UnhookInput()
        {
            if(!inputHooked)return;
            input.PreProcessInput-=BeforeInput;
            inputHooked=false;
        }

        private void Unsubscribe()
        {
            // Each registration is cleaned independently, even after a partial constructor failure.
            void Remove(Action action)
            {
                try{action();}catch(Exception ex){CommandStripSession.MarkAdaptiveFaulted();CrashLog.Write(ex,"мультилента: снятие обработчика");}
            }
            Remove(UnhookInput);
#if REVIT2024
            foreach(var binding in layoutBindings)
            {
                Remove(()=>binding.BeforeExecuted-=OnBeforeLayoutCommand);
                Remove(()=>ui.RemoveAddInCommandBinding(binding.RevitCommandId));
            }
            layoutBindings.Clear();
#endif
            Remove(()=>ui.ViewActivating-=OnViewActivating);
            Remove(()=>ui.ViewActivated-=OnViewActivated);
            Remove(()=>ui.DialogBoxShowing-=OnDialogShowing);
            Remove(()=>ui.Application.DocumentClosing-=OnDocumentClosing);
            Remove(()=>ui.Application.DocumentOpening-=OnDocumentOpening);
        }

        public void Dispose()
        {
            if(disposed)return;
            disposed=true;
            CommandStripSession.StopAdaptiveIdle();
            try{Unsubscribe();}
            finally{CloseFloating();Suspend("dispose");}
        }
    }
}
