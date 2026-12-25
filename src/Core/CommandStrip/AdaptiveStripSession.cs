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
        private readonly Func<bool,StripView[]> factory;
        private readonly InputManager input;
        private readonly Stopwatch clock=Stopwatch.StartNew();
        private readonly AdaptiveAttachGate gate=new AdaptiveAttachGate();
        private readonly List<AdaptivePaneHost> attached=new List<AdaptivePaneHost>();
        private long attachedAt,layoutChangedAt;
        private bool presented,inspectionPaused;
        private readonly List<AddInCommandBinding> layoutBindings=new List<AddInCommandBinding>();
        private bool failed,disposed,changing,rollbackFailed,attachmentMarked,interrupted,inputHooked;
        private string status="",attachedLayout="",nativeNotice="";
        private long statusSince;
        private int activeIndex=-1;

        internal AdaptiveStripSession(UIApplication app,Func<bool,StripView[]> factory)
        {
            ui=app;this.factory=factory;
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
                message=="waiting for resized layout")CommandStripSession.RequestAdaptiveIdle();
            else CommandStripSession.StopAdaptiveIdle();
        }

        // A second click on an invisible, blocked section should explain the
        // blockage instead of silently turning off a request the user cannot see.
        internal bool PendingFirstPresentation=>!presented&&!disposed&&!failed;
        internal void RequestProgress()=>CommandStripSession.RequestAdaptiveIdle();
        internal string PendingBlockReason => !disposed&&!failed&&activeIndex<0&&
            status.StartsWith("suspended:",StringComparison.Ordinal)&&clock.ElapsedMilliseconds-statusSince>=1500
            ?status.Substring("suspended:".Length).Trim():null;

        private void BeforeInput(object sender,PreProcessInputEventArgs e)
        {
            if(disposed||failed||attached.Count==0||!CommandStripSession.AdaptiveAllowed)return;
            // Do not tear down the strip on model selection, normal keyboard
            // input, hover, flyout interaction, or unrelated toolbar clicks.
            // Only a positively identified docking header/splitter can detach here.
            if(!(e.StagingItem.Input is MouseButtonEventArgs mouse)||mouse.ButtonState!=MouseButtonState.Pressed)return;
            var source=mouse.OriginalSource as DependencyObject;
            if(!(source is System.Windows.Media.Visual))source=Mouse.DirectlyOver as DependencyObject;
            try
            {
                if(attached.Any(h=>h.OwnsInput(source)))return;
                bool docking=attached.Any(h=>h.OwnsHeaderInput(source));
                for(var node=source;!docking&&node is System.Windows.Media.Visual;node=System.Windows.Media.VisualTreeHelper.GetParent(node))
                    docking=AdaptiveLayoutPolicy.IsDockingControl(node.GetType().FullName);
                if(!docking)return;
                if(changing){interrupted=true;return;}
                Suspend("document tab or splitter input");
            }
            catch(Exception ex){Fail("docking input guard",ex);}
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

        private void OnViewActivating(object sender,ViewActivatingEventArgs e)=>BeforeNativeChange("view activating");
        private void OnViewActivated(object sender,ViewActivatedEventArgs e)=>BeforeNativeChange("view activated");
        private void OnDialogShowing(object sender,DialogBoxShowingEventArgs e)=>BeforeNativeChange("dialog showing");
        private void OnDocumentClosing(object sender,DocumentClosingEventArgs e)=>BeforeNativeChange("document closing");
        private void OnDocumentOpening(object sender,DocumentOpeningEventArgs e)=>BeforeNativeChange("document opening");
        private void BeforeNativeChange(string reason)
        {
            if(disposed||failed||!CommandStripSession.AdaptiveAllowed)return;
            if(!input.Dispatcher.CheckAccess()){CommandStripSession.MarkAdaptiveFaulted();return;}
            if(changing){interrupted=true;return;}
            try{Suspend(reason);}
            catch(Exception ex){Fail(reason,ex);}
        }

        internal bool Suspend(string reason="guard")
        {
            gate.Suspend(clock.ElapsedMilliseconds);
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
                    rollbackFailed=true;failed=true;CommandStripSession.MarkAdaptiveFaulted();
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
            CommandStripSession.MarkAdaptiveFaulted();
            Suspend(reason);
            Report("disabled for session: "+reason+(ex==null?"":" ("+ex.GetType().Name+")"));
            if(ex!=null)CrashLog.Write(ex,"мультилента: адаптивный режим");
        }

        private static bool BusyInput()=>AdaptiveNativeGuard.PointerPressed()||Mouse.Captured!=null||Mouse.LeftButton==MouseButtonState.Pressed||
            Mouse.RightButton==MouseButtonState.Pressed||Mouse.MiddleButton==MouseButtonState.Pressed;

        internal bool Tick(UIApplication app)
        {
            if(disposed||failed||changing||!CommandStripSession.AdaptiveAllowed)return false;
            if(!CommandStripSession.MainMode){Suspend("test mode");return false;}
            if(!AdaptiveLayoutPolicy.Supported(app.Application.VersionNumber,app.Application.VersionBuild))
            {Suspend();Report("unsupported Revit build; suspended");return false;}
            try
            {
                var owner=app.MainWindowHandle;
                if(attached.Count==0)
                {
                    // Preflight only. Ordinary pointer/focus/menu changes must not
                    // detach an already attached and validated document grid.
                    if(!AdaptiveNativeGuard.Safe(owner,_=>false,out string guardReason))
                    {Suspend();nativeNotice="";Report("suspended: "+guardReason);return false;}
                    if(nativeNotice!=guardReason)
                    {
                        nativeNotice=guardReason;
                        if(!string.IsNullOrEmpty(nativeNotice))StripLocal.Log("ADAPTIVE native guard: "+nativeNotice);
                    }
                    if(BusyInput()){gate.Suspend(clock.ElapsedMilliseconds);Report("suspended: pointer gesture");return false;}
                }
                else if(!AdaptiveNativeGuard.CanInspectAttached(owner,h=>attached.Any(p=>p.OwnsPopup(h)),out bool otherForeground))
                {
                    // No WPF layout edits while minimized, in a dialog, menu or
                    // another foreground window. Inspect again in a normal idle.
                    if(otherForeground)foreach(var h in attached)h.CloseMenus();
                    inspectionPaused=true;
                    CommandStripSession.StopAdaptiveIdle();
                    return true;
                }
                if(inspectionPaused){inspectionPaused=false;if(activeIndex<0)CommandStripSession.RequestAdaptiveIdle();}
                var root=HwndSource.FromHwnd(owner)?.RootVisual as FrameworkElement;
                if(root==null||root.GetType().FullName!="UIFramework.MainWindow"||!root.Dispatcher.CheckAccess())
                {Suspend();Report("suspended: main WPF root unavailable");return false;}
                var panes=AdaptivePaneHost.FindPanes(root);
                if(attached.Count>0)
                {
                    if(panes.Length!=attached.Count||attached.Any(h=>!panes.Contains(h.Pane)||!h.IsIntact()))
                    {Fail("document layout changed unexpectedly");return false;}
                    if(attached.Any(h=>!h.HasOriginalNativeHost(owner)))
                    {Fail("native document host identity changed");return false;}
                    string stamp=LayoutStamp(owner,attached);
                    if(attachedLayout!=stamp)
                    {
                        // Resize/move with the same structural/native identity
                        // does not require removing and reinserting grid rows.
                        attachedLayout=stamp;layoutChangedAt=clock.ElapsedMilliseconds;
                        foreach(var h in attached)h.SetActive(false);
                        activeIndex=-1;
                        Report("waiting for resized layout");
                        return true;
                    }
                    if(clock.ElapsedMilliseconds-attachedAt<750||clock.ElapsedMilliseconds-layoutChangedAt<450)
                        return true; // Keep copies disabled until measured and separated.
                    if(!TryMap(app,attached,out int active,out _))
                    {Suspend("active view unavailable");Report("suspended: active view unavailable");return false;}
                    if(attached.Any(h=>!h.GeometrySeparated(owner)))
                    {Fail("native view overlaps strip or geometry changed");return false;}
                    if(activeIndex!=active)
                    {
                        foreach(var h in attached)h.SetActive(false);
                        attached[active].SetActive(true);
                        activeIndex=active;
                        presented=true;
                    }
                    foreach(var h in attached)h.Pulse();
                    Report("attached and validated: "+attached.Count+" pane(s)");
                    CommandStripSession.StopAdaptiveIdle();
                    return true;
                }
                if(BusyInput()){gate.Suspend(clock.ElapsedMilliseconds);Report("suspended: pointer gesture");return false;}
                if(panes.Length<1||panes.Length>6){gate.Suspend(clock.ElapsedMilliseconds);Report("suspended: visible document pane count="+panes.Length);return false;}
                var candidates=panes.Select(AdaptivePaneHost.Inspect).ToArray();
                if(candidates.Any(h=>h==null)||!TryMap(app,candidates,out _,out string sample))
                {gate.Suspend(clock.ElapsedMilliseconds);Report("suspended: unrecognized or narrow layout");return false;}
                // Include actual pane identity; do not attach after a same-size replacement.
                if(!gate.Observe(sample,clock.ElapsedMilliseconds)){Report("waiting for stable layout");return false;}
                // Prepare all WPF content before mutating any of Revit's grids.
                attachedLayout=LayoutStamp(owner,candidates);
                interrupted=false;
                changing=true;
                bool committed=false;
                try
                {
                    foreach(var h in candidates)
                    {
                        attached.Add(h);
                        h.Prepare(factory(AdaptiveLayoutPolicy.Compact(candidates.Length,h.Width)));
                        if(interrupted)break;
                    }
                    if(!interrupted&&CommandStripSession.AdaptiveAllowed&&attached.Count==candidates.Length&&
                        AdaptiveNativeGuard.Safe(owner,_=>false)&&!BusyInput()&&
                        attachedLayout==LayoutStamp(owner,candidates)&&candidates.All(h=>h.CanAttach(owner)))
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
                        if(committed){attachedAt=clock.ElapsedMilliseconds;layoutChangedAt=attachedAt;activeIndex=-1;}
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

        private static string LayoutStamp(IntPtr owner,IEnumerable<AdaptivePaneHost> panes)=>
            StripNative.GetDpiForWindow(owner)+"|"+string.Join("|",panes.Select(p=>p.OuterLayoutStamp()));

        private static bool TryMap(UIApplication app,IReadOnlyList<AdaptivePaneHost> panes,out int index,out string sample)
        {
            index=-1;sample=null;
            var uidoc=app.ActiveUIDocument;
            var view=uidoc?.ActiveGraphicalView;
            if(view==null)return false;
            var rects=new List<StripScreenRect>();
            foreach(var p in panes)
            {
                if(!p.TryRectangle(app.MainWindowHandle,out var r))return false;
                rects.Add(r);
            }
            var open=uidoc.GetOpenUIViews();
            try
            {
                var matches=open.Where(v=>v.ViewId==view.Id).ToArray();
                if(matches.Length!=1)return false;
                using(var r=matches[0].GetWindowRectangle())
                {
                    var active=new StripScreenRect(r.Left,r.Top,r.Right,r.Bottom);
                    if(!AdaptiveLayoutPolicy.TryActive(active,rects,out index))return false;
                    sample=view.UniqueId+"|"+active+"|"+open.Count+"|"+
                        string.Join("|",panes.Select((p,i)=>System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(p.Pane)+":"+p.HostStamp+":"+rects[i]))+
                        "|"+LayoutStamp(app.MainWindowHandle,panes);
                    return true;
                }
            }
            finally{foreach(var v in open)v.Dispose();}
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
            finally{Suspend("dispose");}
        }
    }
}
