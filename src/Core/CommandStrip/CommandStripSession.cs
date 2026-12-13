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
        internal static bool Enabled=>AppDomain.CurrentDomain.GetData("VKiPT.CommandStrip.Enabled") is bool value&&value;
        private readonly UIApplication ui;
        private readonly TkApp tasks;
        private readonly VisApp visibility;
        private EmbeddedStrip embedded;
        private readonly List<StripView> contents=new List<StripView>();
        private bool showTasks,showVisibility;
        private readonly List<StripWindow> windows=new List<StripWindow>();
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
        private StripView Create(bool native,bool taskSection,bool visibilitySection,bool atTop)
        {
            var v=new StripView(ui.MainWindowHandle,dark,native,tasks,visibility,taskSection,visibilitySection,atTop);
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
        private void Open()
        {
            StripLocal.Log("START command strip independent positions; Revit="+ui.Application.VersionNumber+" "+ui.Application.VersionBuild);
            Rebuild(ui);
        }
        private void CloseHosts()
        {
            try{embedded?.Dispose();}catch(Exception ex){CrashLog.Write(ex,"командная строка: отключение");}
            embedded=null;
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
                CreateContents(true);
                try{embedded=EmbeddedStrip.Attach(app,contents.ToArray());}
                catch(Exception ex)
                {
                    StripLocal.Log("Embedded rejected; fallback: "+ex.GetType().Name);
                    CloseHosts();
                    CreateContents(false);
                    foreach(var v in contents)
                    {
                        var w=new StripWindow(app.MainWindowHandle,v,false);
                        new WindowInteropHelper(w).Owner=app.MainWindowHandle;
                        windows.Add(w);
                        w.Closed+=(s,e)=>RequestClose(v.HasTasks,v.HasVisibility);
                    }
                    Place(app);
                }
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
                if(showVisibility)visibility?.PrepareStrip(app);
                if(embedded!=null&&!embedded.Check(app)){Dispose();return;}
                if(dirty||dark!=FluentTheme.RevitDark())
                {
                    if(StripNative.IsIconic(app.MainWindowHandle))return;
                    Rebuild(app);
                    return;
                }
                if(embedded==null&&windows.Count>0)Place(app);
                else if(embedded==null)Dispose();
            }
            catch(Exception ex){StripLocal.Log("Check failed: "+ex.GetType().Name);CrashLog.Write(ex,"командная строка: проверка");Dispose();}
        }
        private void SuspendWindows(){foreach(var w in windows)w.Suspend();}
        private void Place(UIApplication app)
        {
            if(windows.Count==0)return;
            var uidoc=app.ActiveUIDocument;
            if(uidoc==null||StripNative.IsIconic(app.MainWindowHandle)){SuspendWindows();return;}
            var id=uidoc.ActiveGraphicalView?.Id;
            var views=uidoc.GetOpenUIViews();
            try
            {
                var matches=views.Where(v=>v.ViewId==id).ToArray();
                if(matches.Length!=1){SuspendWindows();return;}
                using(var drawing=app.DrawingAreaExtents)
                using(var rect=matches[0].GetWindowRectangle())
                {
                    if(!StripNative.GetWindowRect(app.MainWindowHandle,out var main)){SuspendWindows();return;}
                    int l=Math.Max(main.Left,Math.Max(drawing.Left,rect.Left));
                    int t=Math.Max(main.Top,Math.Max(drawing.Top,rect.Top));
                    int r=Math.Min(main.Right,Math.Min(drawing.Right,rect.Right));
                    int b=Math.Min(main.Bottom,Math.Min(drawing.Bottom,rect.Bottom));
                    uint dpi=StripNative.GetDpiForWindow(app.MainWindowHandle);
                    if(dpi==0)dpi=96;
                    int reserved=contents.Sum(v=>v.StripHeight+24);
                    if(b-t<Math.Max(160,(int)Math.Ceiling((reserved+64)*dpi/96.0))){SuspendWindows();return;}
                    foreach(var w in windows)w.Place(l,t,r,b);
                }
            }
            finally{foreach(var v in views)v.Dispose();}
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
