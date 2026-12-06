using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Windows.Interop;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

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
        internal static StripDensity LoadDensity()
        {
            var value=Read("command-strip-density.txt");
            return value=="Standard"?StripDensity.Standard:value=="Minimal"?StripDensity.Minimal:StripDensity.Compact;
        }
        internal static void SaveDensity(StripDensity value)=>Save("command-strip-density.txt",value.ToString());
        internal static bool LoadTop()=>Read("command-strip-position.txt")!="bottom";
        internal static void SaveTop(bool value)=>Save("command-strip-position.txt",value?"top":"bottom");
    }
    // Session-pinned services: no new global handlers, no update while strip is live.
    internal sealed class CommandStripSession : IDisposable
    {
        internal const string Key="VKiPT.CommandStrip.Session";
        internal static bool Enabled=>AppDomain.CurrentDomain.GetData("VKiPT.CommandStrip.Enabled") is bool value&&value;
        private readonly UIApplication ui;
        private readonly TkApp tasks;
        private readonly VisApp visibility;
        private EmbeddedStrip embedded;
        private StripView content;
        private bool showTasks,showVisibility;
        private StripWindow window;
        private readonly Stopwatch clock=Stopwatch.StartNew();
        private long next;
        private bool disposed,subscribed;
        private CommandStripSession(UIApplication app,bool tasksSection)
        {
            ui=app;
            if(Permissions.Allowed("Tasks"))tasks=TkApp.Ensure(app);
            if(Permissions.Allowed("VisPane"))visibility=VisApp.Ensure(app);
            showTasks=tasksSection&&tasks!=null;showVisibility=!tasksSection&&visibility!=null;
        }
        internal static void Show(UIApplication app,bool tasksSection)
        {
            if(!Enabled)return;
            if(AppDomain.CurrentDomain.GetData(Key) is CommandStripSession existing&&!existing.disposed)
            {existing.ToggleSection(tasksSection,app);return;}
            if(AppDomain.CurrentDomain.GetData(Key) is IDisposable old)old.Dispose();
            if(app.ActiveUIDocument==null)
            {TaskDialog.Show("ВКиПТ","Откройте модель для командной строки.");return;}
            CommandStripSession session=null;
            try
            {
                session=new CommandStripSession(app,tasksSection);
                if(!session.showTasks&&!session.showVisibility){session.Dispose();return;}
                AppDomain.CurrentDomain.SetData(Key,session);
                session.Open();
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
                current.content?.ReloadSettings();
        }
        private void ToggleSection(bool tasksSection,UIApplication app)
        {
            if(tasksSection&&tasks!=null)showTasks=!showTasks;
            if(!tasksSection&&visibility!=null)showVisibility=!showVisibility;
            if(!showTasks&&!showVisibility){Dispose();return;}
            if(showTasks)tasks?.RefreshStripTasks();
            if(showVisibility)visibility?.PrepareStrip(app);
            content?.SetSections(showTasks,showVisibility);
            StripLocal.Log("Sections tasks="+showTasks+" visibility="+showVisibility);
        }
        private StripView Create(bool native)=>new StripView(ui.MainWindowHandle,FluentTheme.RevitDark(),native,tasks,visibility,showTasks,showVisibility);
        private void Open()
        {
            StripLocal.Log("START 4.6.3; component 0.4.3; Revit="+ui.Application.VersionNumber+" "+ui.Application.VersionBuild);
            if(showTasks)tasks?.RefreshStripTasks();
            if(showVisibility)visibility?.PrepareStrip(ui);
            content=Create(true);
            try{embedded=EmbeddedStrip.Attach(ui,content);}
            catch(Exception ex)
            {
                content.Dispose();
                StripLocal.Log("Embedded rejected; fallback: "+ex.GetType().Name);
                var fallback=Create(false);content=fallback;
                try
                {
                    window=new StripWindow(ui.MainWindowHandle,fallback);
                    new WindowInteropHelper(window).Owner=ui.MainWindowHandle;
                    window.Closed+=(s,e)=>{window=null;Dispose();};
                    Place(ui);
                }
                catch{fallback.Dispose();throw;}
            }
            ui.Idling+=Idle;
            subscribed=true;
        }
        private void Idle(object sender,IdlingEventArgs e)
        {
            if(disposed||!(sender is UIApplication app)||clock.ElapsedMilliseconds<next)return;
            next=clock.ElapsedMilliseconds+250;
            try
            {
                if(showVisibility)visibility?.PrepareStrip(app);
                if(embedded!=null){if(!embedded.Check(app))Dispose();}
                else if(window!=null)Place(app);
                else Dispose();
            }
            catch(Exception ex){StripLocal.Log("Check failed: "+ex.GetType().Name);CrashLog.Write(ex,"командная строка: проверка");Dispose();}
        }
        private void Place(UIApplication app)
        {
            if(window==null)return;
            var uidoc=app.ActiveUIDocument;
            if(uidoc==null||StripNative.IsIconic(app.MainWindowHandle)){window.Suspend();return;}
            var id=uidoc.ActiveGraphicalView?.Id;
            var views=uidoc.GetOpenUIViews();
            try
            {
                var matches=views.Where(v=>v.ViewId==id).ToArray();
                if(matches.Length!=1){window.Suspend();return;}
                using(var drawing=app.DrawingAreaExtents)
                using(var rect=matches[0].GetWindowRectangle())
                {
                    if(!StripNative.GetWindowRect(app.MainWindowHandle,out var main)){window.Suspend();return;}
                    window.Place(Math.Max(main.Left,Math.Max(drawing.Left,rect.Left)),
                        Math.Max(main.Top,Math.Max(drawing.Top,rect.Top)),
                        Math.Min(main.Right,Math.Min(drawing.Right,rect.Right)),
                        Math.Min(main.Bottom,Math.Min(drawing.Bottom,rect.Bottom)));
                }
            }
            finally{foreach(var v in views)v.Dispose();}
        }
        public void Dispose()
        {
            if(disposed)return;
            disposed=true;
            if(subscribed){try{ui.Idling-=Idle;}catch(Exception ex){StripLocal.Log("Unsubscribe: "+ex.GetType().Name);}subscribed=false;}
            try{embedded?.Dispose();}catch(Exception ex){CrashLog.Write(ex,"командная строка: отключение");}
            embedded=null;
            try{window?.Close();}catch(Exception ex){CrashLog.Write(ex,"командная строка: окно");}
            window=null;content=null;
            visibility?.InvalidateStrip();
            if(ReferenceEquals(AppDomain.CurrentDomain.GetData(Key),this))AppDomain.CurrentDomain.SetData(Key,null);
            StripLocal.Log("STOP");
        }
    }
}
