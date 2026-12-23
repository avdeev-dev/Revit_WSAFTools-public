using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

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
        private bool failed,disposed,changing,rollbackFailed;
        private string status="",attachedLayout="";
        private int activeIndex=-1;

        internal AdaptiveStripSession(UIApplication app,Func<bool,StripView[]> factory)
        {
            ui=app;this.factory=factory;
            input=InputManager.Current;
            gate.Suspend(clock.ElapsedMilliseconds);
            input.PreProcessInput+=BeforeInput;
            try
            {
                ui.ViewActivating+=OnViewActivating;
                ui.ViewActivated+=OnViewActivated;
                ui.DialogBoxShowing+=OnDialogShowing;
            }
            catch
            {
                input.PreProcessInput-=BeforeInput;
                ui.ViewActivating-=OnViewActivating;
                ui.ViewActivated-=OnViewActivated;
                ui.DialogBoxShowing-=OnDialogShowing;
                throw;
            }
        }

        private void Report(string message)
        {
            if(status==message)return;
            status=message;StripLocal.Log("ADAPTIVE "+message);
        }

        private void BeforeInput(object sender,PreProcessInputEventArgs e)
        {
            if(disposed||failed||changing)return;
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
                Suspend();
            }
            catch(Exception ex){Fail("input guard",ex);}
        }

        private void OnViewActivating(object sender,ViewActivatingEventArgs e)=>BeforeNativeChange("view activating");
        private void OnViewActivated(object sender,ViewActivatedEventArgs e)=>BeforeNativeChange("view activated");
        private void OnDialogShowing(object sender,DialogBoxShowingEventArgs e)=>BeforeNativeChange("dialog showing");
        private void BeforeNativeChange(string reason)
        {
            if(disposed||failed||changing)return;
            try{Suspend();}
            catch(Exception ex){Fail(reason,ex);}
        }

        internal bool Suspend()
        {
            gate.Suspend(clock.ElapsedMilliseconds);
            activeIndex=-1;
            attachedLayout="";
            if(changing)return attached.Count==0&&!rollbackFailed;
            changing=true;
            bool ok=true;
            try
            {
                for(int i=attached.Count-1;i>=0;i--)
                {
                    try{if(!attached[i].Detach())ok=false;}
                    catch(Exception ex){ok=false;StripLocal.Log("ADAPTIVE detach "+ex.GetType().Name);}
                }
                attached.Clear();
                if(!ok){rollbackFailed=true;failed=true;CommandStripSession.MarkAdaptiveFaulted();Report("disabled for session: rollback incomplete");}
                return ok&&!rollbackFailed;
            }
            finally{changing=false;}
        }

        private void Fail(string reason,Exception ex=null)
        {
            failed=true;
            CommandStripSession.MarkAdaptiveFaulted();
            Suspend();
            Report("disabled for session: "+reason+(ex==null?"":" ("+ex.GetType().Name+")"));
            if(ex!=null)CrashLog.Write(ex,"мультилента: адаптивный режим");
        }

        private static bool BusyInput()=>AdaptiveNativeGuard.PointerPressed()||Mouse.Captured!=null||Mouse.LeftButton==MouseButtonState.Pressed||
            Mouse.RightButton==MouseButtonState.Pressed||Mouse.MiddleButton==MouseButtonState.Pressed;

        internal bool Tick(UIApplication app)
        {
            if(disposed||failed||changing)return false;
            if(!AdaptiveLayoutPolicy.Supported(app.Application.VersionNumber,app.Application.VersionBuild))
            {Suspend();Report("unsupported Revit build; suspended");return false;}
            try
            {
                var owner=app.MainWindowHandle;
                if(!AdaptiveNativeGuard.Safe(owner,h=>attached.Any(p=>p.OwnsPopup(h))))
                {Suspend();Report("suspended: foreground or secondary native window");return false;}
                if(BusyInput()&&!attached.Any(h=>h.OwnsInput(Mouse.DirectlyOver as DependencyObject)))
                {Suspend();Report("suspended: pointer gesture");return false;}
                var root=HwndSource.FromHwnd(owner)?.RootVisual as FrameworkElement;
                if(root==null||root.GetType().FullName!="UIFramework.MainWindow"||!root.Dispatcher.CheckAccess())
                {Suspend();return false;}
                var panes=AdaptivePaneHost.FindPanes(root);
                if(attached.Count>0)
                {
                    if(panes.Length!=attached.Count||attached.Any(h=>!panes.Contains(h.Pane)||!h.IsIntact()))
                    {Fail("document layout changed unexpectedly");return false;}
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
                    {Suspend();Report("active view unavailable; suspended");return false;}
                    if(attached.Any(h=>!h.GeometrySeparated(owner)))
                    {Fail("native view overlaps strip or geometry changed");return false;}
                    if(activeIndex!=active)
                    {
                        foreach(var h in attached)h.SetActive(false);
                        attached[active].SetActive(true);
                        activeIndex=active;
                    }
                    foreach(var h in attached)h.Pulse();
                    return true;
                }
                if(BusyInput()||panes.Length<1||panes.Length>6){gate.Suspend(clock.ElapsedMilliseconds);return false;}
                var candidates=panes.Select(AdaptivePaneHost.Inspect).ToArray();
                if(candidates.Any(h=>h==null)||!TryMap(app,candidates,out _,out string sample))
                {gate.Suspend(clock.ElapsedMilliseconds);Report("unrecognized or narrow layout; suspended");return false;}
                // Include actual pane identity; do not attach after a same-size replacement.
                if(!gate.Observe(sample,clock.ElapsedMilliseconds))return false;
                attachedLayout=LayoutStamp(owner,candidates);
                changing=true;
                try
                {
                    foreach(var h in candidates)
                    {
                        attached.Add(h);
                        h.Attach(factory(AdaptiveLayoutPolicy.Compact(candidates.Length,h.Width)));
                    }
                    attachedAt=clock.ElapsedMilliseconds;activeIndex=-1;
                }
                finally{changing=false;}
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
                        string.Join("|",panes.Select((p,i)=>System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(p.Pane)+":"+rects[i]))+
                        "|"+LayoutStamp(app.MainWindowHandle,panes);
                    return true;
                }
            }
            finally{foreach(var v in open)v.Dispose();}
        }

        public void Dispose()
        {
            if(disposed)return;
            disposed=true;
            input.PreProcessInput-=BeforeInput;
            try
            {
                ui.ViewActivating-=OnViewActivating;
                ui.ViewActivated-=OnViewActivated;
                ui.DialogBoxShowing-=OnDialogShowing;
            }
            finally{Suspend();}
        }
    }
}
