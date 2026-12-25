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
        private long attachedAt;
        private bool failed,disposed,changing,rollbackFailed,attachmentMarked,interrupted,inputHooked;
        private string status="",attachedLayout="",nativeNotice="";
        private long statusSince;
        private int activeIndex=-1;

        internal AdaptiveStripSession(UIApplication app,Func<bool,StripView[]> factory)
        {
            ui=app;this.factory=factory;
            input=InputManager.Current;
            gate.Suspend(clock.ElapsedMilliseconds);
            try
            {
                ui.ViewActivating+=OnViewActivating;
                ui.ViewActivated+=OnViewActivated;
                ui.DialogBoxShowing+=OnDialogShowing;
                ui.Application.DocumentClosing+=OnDocumentClosing;
                ui.Application.DocumentOpening+=OnDocumentOpening;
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
        }

        // A second click on an invisible, blocked section should explain the
        // blockage instead of silently turning off a request the user cannot see.
        internal string PendingBlockReason => !disposed&&!failed&&activeIndex<0&&
            status.StartsWith("suspended:",StringComparison.Ordinal)&&clock.ElapsedMilliseconds-statusSince>=1500
            ?status.Substring("suspended:".Length).Trim():null;

        private void BeforeInput(object sender,PreProcessInputEventArgs e)
        {
            if(disposed||failed||attached.Count==0||!CommandStripSession.AdaptiveAllowed)return;
            var ev=e.StagingItem.Input;
            // Detach BEFORE WPF tab drag, splitter, ribbon/window or keyboard gestures
            // outside the strip. Native-only gestures remain outside this hook.
            if(!(ev is MouseButtonEventArgs mouse&&mouse.ButtonState==MouseButtonState.Pressed)&&
               !(ev is KeyEventArgs key&&key.IsDown))return;
            var source=ev.OriginalSource as DependencyObject;
            if(!(source is System.Windows.Media.Visual))source=(ev is MouseEventArgs?Mouse.DirectlyOver:Keyboard.FocusedElement) as DependencyObject;
            try
            {
                if(attached.Any(h=>h.OwnsInput(source)))return;
                if(changing){interrupted=true;return;}
                Suspend("outside input");
            }
            catch(Exception ex){Fail("input guard",ex);}
        }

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
                else if(hadAttachment)StripLocal.Log("ADAPTIVE detach complete: "+reason);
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
                if(!AdaptiveNativeGuard.Safe(owner,h=>attached.Any(p=>p.OwnsPopup(h)),out string guardReason))
                {Suspend();nativeNotice="";Report("suspended: "+guardReason);return false;}
                if(nativeNotice!=guardReason)
                {
                    nativeNotice=guardReason;
                    if(!string.IsNullOrEmpty(nativeNotice))StripLocal.Log("ADAPTIVE native guard: "+nativeNotice);
                }
                if(BusyInput()&&(!AdaptiveNativeGuard.TryCursor(out int cursorX,out int cursorY)||
                    !attached.Any(h=>h.OwnsPointer(cursorX,cursorY))))
                {Suspend();Report("suspended: pointer gesture");return false;}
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
                    if(clock.ElapsedMilliseconds-attachedAt<750)
                    {
                        // The native host has not yet received its final measure/arrange;
                        // keep every copy disabled until actual screen separation is proved.
                        return true;
                    }
                    if(attachedLayout!=LayoutStamp(owner,attached))
                    {
                        if(activeIndex<0){Fail("outer pane layout changed during attachment");return false;}
                        Suspend();Report("suspended: outer pane resized or moved");return false;
                    }
                    if(!TryMap(app,attached,out int active,out _))
                    {Suspend("active view unavailable");Report("active view unavailable; suspended");return false;}
                    if(attached.Any(h=>!h.GeometrySeparated(owner)))
                    {Fail("native view overlaps strip or geometry changed");return false;}
                    if(activeIndex!=active)
                    {
                        foreach(var h in attached)h.SetActive(false);
                        attached[active].SetActive(true);
                        activeIndex=active;
                    }
                    foreach(var h in attached)h.Pulse();
                    Report("attached and validated: "+attached.Count+" pane(s)");
                    return true;
                }
                if(BusyInput()){gate.Suspend(clock.ElapsedMilliseconds);Report("suspended: pointer gesture");return false;}
                if(panes.Length<1||panes.Length>6){gate.Suspend(clock.ElapsedMilliseconds);Report("suspended: visible document pane count="+panes.Length);return false;}
                var candidates=panes.Select(AdaptivePaneHost.Inspect).ToArray();
                if(candidates.Any(h=>h==null)||!TryMap(app,candidates,out _,out string sample))
                {gate.Suspend(clock.ElapsedMilliseconds);Report("unrecognized or narrow layout; suspended");return false;}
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
                        if(committed){attachedAt=clock.ElapsedMilliseconds;activeIndex=-1;}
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
            try{Unsubscribe();}
            finally{Suspend("dispose");}
        }
    }
}
