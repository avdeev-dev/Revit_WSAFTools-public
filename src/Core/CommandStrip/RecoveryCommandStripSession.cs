#if REVIT2024
using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities
{
    // Recovery mode: an ordinary owned WPF window, independent of Revit's
    // document host. No private UI inspection, attachment, input or view hooks.
    internal sealed class CommandStripSession : IDisposable
    {
        internal const string Key="VKiPT.CommandStrip.Session";
        private const string FaultKey="VKiPT.CommandStrip.Faulted";
        private const string SingleViewMessage="Временно мультилента доступна только при одном открытом виде (включая вкладки). Закройте лишние виды и нажмите кнопку ещё раз. Закрепление отключено для проверки стабильности.";
        private static bool announced;
        internal static bool Enabled=>AppDomain.CurrentDomain.GetData("VKiPT.CommandStrip.Enabled") is bool value&&value;
        internal static bool AdaptiveAllowed=>!(AppDomain.CurrentDomain.GetData(FaultKey) is bool faulted&&faulted);
        internal static bool AdaptiveRequested=>false;
        internal static void SetAdaptiveRequested(bool value) { }
        internal static void MarkAdaptiveFaulted()=>AppDomain.CurrentDomain.SetData(FaultKey,true);
        // No attachment to roll back. Never interfere with the native command.
        internal static bool SuspendAdaptiveForNativeOperation()=>true;
        internal static bool PauseAdaptiveForContext()=>true;

        private readonly Autodesk.Revit.DB.Document document;
        private readonly Autodesk.Revit.DB.ElementId viewId;
        private readonly TkApp tasks;
        private readonly VisApp visibility;
        private readonly Stopwatch clock=Stopwatch.StartNew();
        private long next;
        private bool showTasks,showVisibility,dirty,dark,disposed,changing;
        private Window window;
        private StripView content;

        private CommandStripSession(UIApplication app,bool tasksSection)
        {
            document=app.ActiveUIDocument.Document;
            viewId=app.ActiveUIDocument.ActiveGraphicalView.Id;
            if(Permissions.Allowed("Tasks"))tasks=TkApp.Ensure(app);
            if(Permissions.Allowed("VisPane"))visibility=VisApp.Ensure(app);
            showTasks=tasksSection&&tasks!=null;
            showVisibility=!tasksSection&&visibility!=null;
        }

        // Count all open UI views, not only the active tab. No native handles, visual tree,
        // canvas extents or screen geometry are read or modified. Called only in API context.
        private static bool SingleView(UIApplication app)
        {
            var uidoc=app?.ActiveUIDocument;
            var active=uidoc?.ActiveGraphicalView;
            if(active==null)return false;
            var views=uidoc.GetOpenUIViews();
            try{return views.Count==1&&views[0].ViewId==active.Id;}
            finally{foreach(var view in views)view.Dispose();}
        }

        internal static void Show(UIApplication app,bool tasksSection)
        {
            if(!Enabled)return;
            if(!AdaptiveAllowed)
            {
                TaskDialog.Show("ВКиПТ","Мультилента остановлена после ошибки интерфейса. Перезапустите Revit.");
                return;
            }
            CommandStripSession session=AppDomain.CurrentDomain.GetData(Key) as CommandStripSession;
            try
            {
                if(!SingleView(app))
                {
                    session?.Dispose();
                    StripLocal.Log("RECOVERY open refused: not exactly one open graphical view");
                    TaskDialog.Show("ВКиПТ — мультилента",SingleViewMessage);
                    return;
                }
                if(session!=null&&!session.disposed&&session.SameView(app))
                {
                    if(tasksSection&&session.tasks!=null)session.showTasks=!session.showTasks;
                    if(!tasksSection&&session.visibility!=null)session.showVisibility=!session.showVisibility;
                    if(!session.showTasks&&!session.showVisibility)session.Dispose();
                    else session.Rebuild(app);
                    return;
                }
                session?.Dispose();
                session=new CommandStripSession(app,tasksSection);
                if(!session.showTasks&&!session.showVisibility){session.Dispose();TaskDialog.Show("ВКиПТ","Нет доступа к выбранной панели.");return;}
                AppDomain.CurrentDomain.SetData(Key,session);
                session.Rebuild(app);
            }
            catch(Exception ex)
            {
                MarkAdaptiveFaulted();
                CrashLog.Write(ex,"мультилента: безопасное открытие");
                if(AdaptiveLayoutPolicy.IsStructuralWpfFault(ex.ToString()))throw;
                try{session?.Dispose();}catch(Exception closeError){CrashLog.Write(closeError,"мультилента: завершение");}
                TaskDialog.Show("ВКиПТ","Не удалось открыть мультиленту. Перезапустите Revit; подробности в command-strip.log и errors.log.");
            }
        }

        private bool SameView(UIApplication app)
        {
            var uidoc=app?.ActiveUIDocument;
            return uidoc!=null&&Equals(uidoc.Document,document)&&uidoc.ActiveGraphicalView?.Id==viewId;
        }

        // Keep the existing Loader entry point; no automatic opening from saved state,
        // no subscription to Idling, ViewActivating or global input.
        internal static void Restore(UIApplication app) { }
        internal static void OnIdling(UIApplication app)
        {
            if(!announced)
            {
                announced=true;
                StripLocal.Log("RECOVERY Core="+VersionInfo.Version+"; attached hosts excluded; explicit single-view window only; auto-restore off");
            }
            if(!(AppDomain.CurrentDomain.GetData(Key) is CommandStripSession current)||current.disposed)return;
            if(!AdaptiveAllowed||!Enabled){current.Dispose();return;}
            current.Tick(app);
        }

        internal static void ReloadSettings()
        {
            if(AppDomain.CurrentDomain.GetData(Key) is CommandStripSession current&&!current.disposed)current.dirty=true;
        }

        private void Rebuild(UIApplication app)
        {
            if(changing||disposed)return;
            changing=true;
            try
            {
                BuildWindow(app);
            }
            finally{changing=false;}
        }

        private void BuildWindow(UIApplication app)
        {
            CloseWindow();
            dark=FluentTheme.RevitDark();
            if(showTasks)tasks?.RefreshStripTasks();
            if(showVisibility)visibility?.PrepareStrip(app);
            // One ordinary window for both sections, with standard title bar for dragging.
            // No SetWindowPos, HwndHost, reparenting or private document-panel visual tree.
            var v=new StripView(app.MainWindowHandle,dark,false,tasks,visibility,showTasks,showVisibility,true,recoveryWindow:true);
            content=v;
            var w=new Window
            {
                Title="ВКиПТ — мультилента (плавающая)",
                WindowStyle=WindowStyle.SingleBorderWindow,
                ResizeMode=ResizeMode.CanResize,
                ShowInTaskbar=false,
                ShowActivated=false,
                Topmost=false,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Width=Math.Min(1000,Math.Max(360,SystemParameters.WorkArea.Width-48)),
                MinWidth=320,
                SizeToContent=SizeToContent.Height,
                Background=v.Background,
                Content=v
            };
            window=w;
            new WindowInteropHelper(w).Owner=app.MainWindowHandle;
            v.CloseRequested+=()=>Dispose();
            w.Closed+=(sender,e)=>{
                if(!ReferenceEquals(window,w))return;
                window=null;
                Dispose();
            };
            w.Show();
            dirty=false;
            StripLocal.Log("RECOVERY window shown; tasks="+showTasks+"; visibility="+showVisibility);
        }

        private void Tick(UIApplication app)
        {
            if(disposed||changing||clock.ElapsedMilliseconds<next)return;
            next=clock.ElapsedMilliseconds+500;
            try
            {
                // In recovery mode do not follow a layout or re-open on another view.
                // Discard the independent strip before the next refresh if scope changed.
                if(!SameView(app)||!SingleView(app))
                {
                    StripLocal.Log("RECOVERY window closed: document/view changed or multiple views");
                    Dispose();
                    return;
                }
                if(dirty||dark!=FluentTheme.RevitDark()){Rebuild(app);return;}
                if(showVisibility)visibility?.PrepareStrip(app);
                content?.Pulse();
            }
            catch(Exception ex)
            {
                MarkAdaptiveFaulted();
                CrashLog.Write(ex,"мультилента: безопасное обновление");
                if(AdaptiveLayoutPolicy.IsStructuralWpfFault(ex.ToString()))throw;
                Dispose();
            }
        }

        private void CloseWindow()
        {
            var w=window;var v=content;
            window=null;content=null; // Closed must not re-enter Dispose on rebuild.
            try{v?.Dispose();}finally{w?.Close();}
        }

        public void Dispose()
        {
            if(disposed)return;
            disposed=true;
            try{CloseWindow();visibility?.InvalidateStrip();}
            catch(Exception ex){MarkAdaptiveFaulted();CrashLog.Write(ex,"мультилента: закрытие плавающего окна");}
            finally
            {
                if(ReferenceEquals(AppDomain.CurrentDomain.GetData(Key),this))AppDomain.CurrentDomain.SetData(Key,null);
                StripLocal.Log("RECOVERY stopped; no automatic reopen");
            }
        }
    }
}
#endif
