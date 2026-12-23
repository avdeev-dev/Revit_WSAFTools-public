using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Windows.Interop;
using Autodesk.Revit.UI;
using VKiPT.Utilities.Shared;

namespace VKiPT.Utilities
{
    internal enum StripDensity { Standard, Compact, Minimal }
    internal static class StripLocal
    {
        private static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"VKiPT_Utilities");
        internal static void Log(string message)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var p=Path.Combine(Folder,"command-strip.log");
                if(File.Exists(p)&&new FileInfo(p).Length>1024*1024)File.Delete(p);
                File.AppendAllText(p,DateTime.Now.ToString("O")+" | "+message+Environment.NewLine);
            }
            catch{}
        }
        internal static string Read(string name){try{return File.ReadAllText(Path.Combine(Folder,name)).Trim();}catch{return "";}}
        internal static void Save(string name,string value){try{Directory.CreateDirectory(Folder);File.WriteAllText(Path.Combine(Folder,name),value);}catch(Exception ex){Log("Settings: "+ex.GetType().Name);}}
        internal static HashSet<string> LoadHiddenButtons()
        {
            var hidden=QuickCommandPreferences.HiddenButtons(Read("command-strip-hidden.txt"),Read("command-strip-search-enabled.txt")=="1");
            if(Read("command-strip-favorites-enabled.txt")!="1")hidden.Add("quick-favorites");
            hidden.Add("quick-links");return hidden;
        }
        internal static void SaveHiddenButtons(HashSet<string> hidden,bool searchEdited,bool favoritesEdited=false)
        {
            Save("command-strip-hidden.txt",string.Join("|",hidden.OrderBy(x=>x)));
            if(searchEdited)Save("command-strip-search-enabled.txt",hidden.Contains("quick-commands")?"0":"1");
            if(favoritesEdited)Save("command-strip-favorites-enabled.txt",hidden.Contains("quick-favorites")?"0":"1");
        }
        internal static StripDensity LoadDensity()
        {
            var value=Read("command-strip-density.txt");
            return value=="Standard"?StripDensity.Standard:value=="Minimal"?StripDensity.Minimal:StripDensity.Compact;
        }
        internal static void SaveDensity(StripDensity value)=>Save("command-strip-density.txt",value.ToString());
        internal static bool LoadTop()=>Read("command-strip-position.txt")!="bottom";
        internal static void SaveTop(bool value)=>Save("command-strip-position.txt",value?"top":"bottom");
        private static string PositionFile(bool tasks)=>tasks?"command-strip-tasks-position.txt":"command-strip-visibility-position.txt";
        internal static bool LoadTop(bool tasks)
        {
            var value=Read(PositionFile(tasks));
            return value=="top"?true:value=="bottom"?false:LoadTop();
        }
        internal static void SaveTop(bool tasks,bool value)=>Save(PositionFile(tasks),value?"top":"bottom");
        internal static CommandStripState LoadSections()=>CommandStripState.Parse(Read("command-strip-state.txt"));
        internal static void SaveSections(bool tasks,bool visibility)=>Save("command-strip-state.txt",new CommandStripState(tasks,visibility).ToStorage());
    }
    // Session-pinned services: no new global handlers, no update while strip is live.
    internal sealed class CommandStripSession : IDisposable
    {
        internal const string Key="VKiPT.CommandStrip.Session";
        private static bool restoreAttempted;
        private static bool adaptiveRequested,adaptiveFaulted;
        internal static bool AdaptiveAllowed=>!adaptiveFaulted
            && AppDomain.CurrentDomain.GetData("VKiPT.Ribbon.TestMode") is bool test&&test
            && AppDomain.CurrentDomain.GetData("VKiPT.Ribbon.ExperimentalReady") is bool ready&&ready;
        internal static bool AdaptiveRequested=>adaptiveRequested&&AdaptiveAllowed;
        internal static void SetAdaptiveRequested(bool value)
        {
            adaptiveRequested=value&&AdaptiveAllowed;
            if(!adaptiveRequested)SuspendAdaptiveForNativeOperation();
            ReloadSettings();
        }
        internal static void MarkAdaptiveFaulted(){adaptiveFaulted=true;adaptiveRequested=false;}
        internal static bool SuspendAdaptiveForNativeOperation()
        {
            return !(AppDomain.CurrentDomain.GetData(Key) is CommandStripSession session)||session.adaptive==null||session.adaptive.Suspend();
        }
        internal static void StopAdaptive(){SetAdaptiveRequested(false);}
        internal static bool Enabled=>AppDomain.CurrentDomain.GetData("VKiPT.CommandStrip.Enabled") is bool value&&value;
        private readonly UIApplication ui;
        private readonly TkApp tasks;
        private readonly VisApp visibility;
        private readonly StripPlacementGate placementGate=new StripPlacementGate();
        private string placementStatus="";
        private readonly List<StripView> contents=new List<StripView>();
        private bool showTasks,showVisibility;
        private readonly List<StripWindow> windows=new List<StripWindow>();
        private AdaptiveStripSession adaptive;
        private bool dirty, rebuilding, dark;
        private readonly Stopwatch clock=Stopwatch.StartNew();
        private long next;
        private bool disposed;
        private CommandStripSession(UIApplication app,bool tasksSection,bool visibilitySection)
        {
            ui=app;
            if(Permissions.Allowed("Tasks"))tasks=TkApp.Ensure(app);
            if(Permissions.Allowed("VisPane"))visibility=VisApp.Ensure(app);
            showTasks=tasksSection&&tasks!=null;showVisibility=visibilitySection&&visibility!=null;
        }
        internal static void Show(UIApplication app,bool tasksSection)
        {
            if(!Enabled)return;
            if(AppDomain.CurrentDomain.GetData(Key) is CommandStripSession existing&&!existing.disposed)
            {existing.ToggleSection(tasksSection,app);return;}
            if(AppDomain.CurrentDomain.GetData(Key) is IDisposable old)old.Dispose();
            if(app==null||app.ActiveUIDocument==null)
            {TaskDialog.Show("ВКиПТ","Откройте модель для командной строки.");return;}
            OpenSession(app,tasksSection,!tasksSection,true);
        }
        internal static void Restore(UIApplication app)
        {
            if(!Enabled||app==null||app.ActiveUIDocument==null)return;
            if(AppDomain.CurrentDomain.GetData(Key) is CommandStripSession existing&&!existing.disposed)return;
            var saved=StripLocal.LoadSections();
            if(!saved.Tasks&&!saved.Visibility)return;
            if(AppDomain.CurrentDomain.GetData(Key) is IDisposable old)old.Dispose();
            OpenSession(app,saved.Tasks,saved.Visibility,false);
        }
        // Called by the Loader's existing Idling handler. Never subscribe to Idling from inside Idling.
        internal static void OnIdling(UIApplication app)
        {
            if(!Enabled||app==null)return;
            if(app.ActiveUIDocument==null)
            {
                restoreAttempted=false;
                if(AppDomain.CurrentDomain.GetData(Key) is CommandStripSession open&&!open.disposed)
                    open.Dispose();
                return;
            }
            if(AppDomain.CurrentDomain.GetData(Key) is CommandStripSession current&&!current.disposed)
            {
                restoreAttempted=true;
                current.Tick(app);
                return;
            }
            if(restoreAttempted)return;
            restoreAttempted=true;
            Restore(app);
        }
        private static void OpenSession(UIApplication app,bool tasksSection,bool visibilitySection,bool persist)
        {
            restoreAttempted=true;
            CommandStripSession session=null;
            try
            {
                session=new CommandStripSession(app,tasksSection,visibilitySection);
                if(!session.showTasks&&!session.showVisibility){session.Dispose();return;}
                AppDomain.CurrentDomain.SetData(Key,session);
                session.Open();
                if(persist)StripLocal.SaveSections(session.showTasks,session.showVisibility);
            }
            catch(Exception ex)
            {
                session?.Dispose();
                CrashLog.Write(ex,"командная строка: открытие");
                TaskDialog.Show("ВКиПТ","Не удалось открыть командную строку. См. журнал.");
            }
        }
        internal static void ReloadSettings()
        {
            if(AppDomain.CurrentDomain.GetData(Key) is CommandStripSession current&&!current.disposed)
                current.dirty=true;
        }
        private void ToggleSection(bool tasksSection,UIApplication app)
        {
            if(tasksSection&&tasks!=null)showTasks=!showTasks;
            if(!tasksSection&&visibility!=null)showVisibility=!showVisibility;
            dirty=true;
            StripLocal.SaveSections(showTasks,showVisibility);
            StripLocal.Log("Sections tasks="+showTasks+" visibility="+showVisibility);
        }
        private void RequestClose(bool taskSection,bool visibilitySection)
        {
            if(disposed||rebuilding)return;
            if(taskSection)showTasks=false;
            if(visibilitySection)showVisibility=false;
            dirty=true;
            StripLocal.SaveSections(showTasks,showVisibility);
        }
        private StripView Create(bool native,bool taskSection,bool visibilitySection,bool atTop,bool adaptiveCompact=false,bool adaptiveCopy=false)
        {
            var v=new StripView(ui.MainWindowHandle,dark,native,tasks,visibility,taskSection,visibilitySection,atTop,adaptiveCompact,adaptiveCopy);
            v.CloseRequested+=()=>RequestClose(taskSection,visibilitySection);
            v.MoveRequested+=position=>{
                if(taskSection)StripLocal.SaveTop(true,position);
                if(visibilitySection)StripLocal.SaveTop(false,position);
                dirty=true;
            };
            return v;
        }
        private void CreateContents(bool native)
        {
            bool taskTop=StripLocal.LoadTop(true),visTop=StripLocal.LoadTop(false);
            if(showTasks&&showVisibility&&taskTop==visTop)contents.Add(Create(native,true,true,taskTop));
            else
            {
                if(showTasks)contents.Add(Create(native,true,false,taskTop));
                if(showVisibility)contents.Add(Create(native,false,true,visTop));
            }
        }
        private StripView[] CreateAdaptiveContents(bool compact)
        {
            bool taskTop=StripLocal.LoadTop(true),visTop=StripLocal.LoadTop(false);
            var result=new List<StripView>();
            try
            {
                if(showTasks&&showVisibility&&taskTop==visTop)result.Add(Create(true,true,true,taskTop,compact,true));
                else
                {
                    if(showTasks)result.Add(Create(true,true,false,taskTop,compact,true));
                    if(showVisibility)result.Add(Create(true,false,true,visTop,compact,true));
                }
                return result.ToArray();
            }
            catch{foreach(var v in result)v.Dispose();throw;}
        }
        private void Open()
        {
            StripLocal.Log("START command strip owned-window mode (no Revit visual-tree changes); Revit="+ui.Application.VersionNumber+" "+ui.Application.VersionBuild);
            Rebuild(ui);
        }
        private void CloseHosts()
        {
            if(adaptive!=null)
            {
                try{adaptive.Dispose();}catch(Exception ex){MarkAdaptiveFaulted();CrashLog.Write(ex,"мультилента: снятие адаптивной панели");}
                adaptive=null;
            }
            placementGate.Reset();
            placementStatus="";
            foreach(var w in windows.ToArray())
                try{w.Close();}catch(Exception ex){CrashLog.Write(ex,"командная строка: окно");}
            windows.Clear();
            foreach(var v in contents.ToArray())
                try{v.Dispose();}catch(Exception ex){CrashLog.Write(ex,"командная строка: содержимое");}
            contents.Clear();
        }
        private void Rebuild(UIApplication app)
        {
            rebuilding=true;
            try
            {
                CloseHosts();
                dark=FluentTheme.RevitDark();
                if(showTasks)tasks?.RefreshStripTasks();
                if(showVisibility)visibility?.PrepareStrip(app);
                // Never keep separate strip HWNDs alive while experimenting with Revit's
                // document layout. If attachment is temporarily unsafe, show nothing.
                if(AdaptiveRequested&&AdaptiveLayoutPolicy.Supported(app.Application.VersionNumber,app.Application.VersionBuild))
                {
                    try{adaptive=new AdaptiveStripSession(app,CreateAdaptiveContents);}
                    catch(Exception ex){MarkAdaptiveFaulted();CrashLog.Write(ex,"мультилента: запуск адаптивного режима");Dispose();}
                    dirty=false;
                    return;
                }
                CreateContents(false);
                foreach(var v in contents)
                {
                    var w=new StripWindow(app.MainWindowHandle,v,false);
                    new WindowInteropHelper(w).Owner=app.MainWindowHandle;
                    windows.Add(w);
                    w.Closed+=(sender,e)=>RequestClose(v.HasTasks,v.HasVisibility);
                }
                // Place only after two valid, identical Idling layout samples.
                dirty=false;
            }
            finally{rebuilding=false;}
        }
        private void Tick(UIApplication app)
        {
            if(disposed||app==null||clock.ElapsedMilliseconds<next)return;
            next=clock.ElapsedMilliseconds+250;
            try
            {
                if(app.ActiveUIDocument==null){restoreAttempted=false;Dispose();return;}
                if(!showTasks&&!showVisibility){Dispose();return;}
                if(adaptive!=null&&!AdaptiveRequested)
                {
                    adaptiveRequested=false;
                    adaptive.Dispose();adaptive=null;
                    placementGate.Reset();
                    // A fault stays fail-closed for this session; no automatic replacement
                    // WPF windows during the same native layout transition.
                    if(adaptiveFaulted){Dispose();return;}
                    dirty=true;
                }
                if(showVisibility)visibility?.PrepareStrip(app);
                if(dirty||dark!=FluentTheme.RevitDark())
                {
                    if(StripNative.IsIconic(app.MainWindowHandle))return;
                    Rebuild(app);
                    return;
                }
                if(adaptive!=null)
                {
                    adaptive.Tick(app);
                    return;
                }
                if(windows.Count>0)Place(app);
                else Dispose();
            }
            catch(Exception ex){StripLocal.Log("Check failed: "+ex.GetType().Name);CrashLog.Write(ex,"командная строка: проверка");Dispose();}
        }
        private void ReportPlacement(string status)
        {
            if(placementStatus==status)return;
            placementStatus=status;
            StripLocal.Log("OWNED layout "+status);
        }
        private void SuspendWindows(string reason,bool reset=true)
        {
            if(reset)placementGate.Reset();
            ReportPlacement(reason);
            foreach(var w in windows)
                try{w.Suspend();}catch(Exception ex){CrashLog.Write(ex,"командная строка: скрытие окна");}
        }
        private void Place(UIApplication app)
        {
            if(windows.Count==0)return;
            try
            {
                var uidoc=app.ActiveUIDocument;
                var owner=app.MainWindowHandle;
                if(uidoc==null||!StripNative.IsWindow(owner)||StripNative.IsIconic(owner))
                {SuspendWindows("suspended: no active document or main window");return;}
                if(!AdaptiveNativeGuard.Safe(owner,h=>windows.Any(w=>w.OwnsWindow(h))))
                {SuspendWindows("suspended: foreground or secondary native window");return;}
                var active=uidoc.ActiveGraphicalView;
                var id=active?.Id;
                if(id==null){SuspendWindows("suspended: no graphical view");return;}
                var views=uidoc.GetOpenUIViews();
                StripScreenRect bounds;
                string sample;
                uint dpi=StripNative.GetDpiForWindow(owner);
                if(dpi==0)dpi=96;
                try
                {
                    var matches=views.Where(v=>v.ViewId==id).ToArray();
                    if(matches.Length!=1){SuspendWindows("suspended: ambiguous view window");return;}
                    using(var drawing=app.DrawingAreaExtents)
                    using(var rect=matches[0].GetWindowRectangle())
                    {
                        if(!StripNative.GetWindowRect(owner,out var main))
                        {SuspendWindows("suspended: main window geometry unavailable");return;}
                        var mainRect=new StripScreenRect(main.Left,main.Top,main.Right,main.Bottom);
                        var drawingRect=new StripScreenRect(drawing.Left,drawing.Top,drawing.Right,drawing.Bottom);
                        var viewRect=new StripScreenRect(rect.Left,rect.Top,rect.Right,rect.Bottom);
                        int reserved=contents.Sum(v=>v.StripHeight+24);
                        if(!StripPlacementGate.TryFit(mainRect,drawingRect,viewRect,dpi,reserved,out bounds))
                        {SuspendWindows("suspended: view outside main drawing area or too small");return;}
                        // No document names/paths or native Revit child handles in diagnostics.
                        sample=active.UniqueId+"|"+views.Count+"|"+mainRect+"|"+drawingRect+"|"+viewRect+"|"+dpi;
                    }
                }
                finally
                {
                    foreach(var v in views)
                        try{v.Dispose();}catch(Exception ex){CrashLog.Write(ex,"командная строка: освобождение UIView");}
                }
                if(!placementGate.Observe(sample))
                {SuspendWindows("waiting for stable view layout",false);return;}
                foreach(var w in windows)w.Place(bounds.Left,bounds.Top,bounds.Right,bounds.Bottom,dpi);
                ReportPlacement("stable");
            }
            catch(Exception ex)
            {
                // A transient layout/API or window failure must hide the strips, not
                // permanently close the session or attempt to repair Revit's HWNDs.
                string reason="suspended: placement failed ("+ex.GetType().Name+")";
                if(placementStatus!=reason)CrashLog.Write(ex,"командная строка: размещение");
                SuspendWindows(reason);
            }
        }
        public void Dispose()
        {
            if(disposed)return;
            disposed=true;
            CloseHosts();
            visibility?.InvalidateStrip();
            if(ReferenceEquals(AppDomain.CurrentDomain.GetData(Key),this))AppDomain.CurrentDomain.SetData(Key,null);
            StripLocal.Log("STOP");
        }
    }
}
