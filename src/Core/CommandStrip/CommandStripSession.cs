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
        // Separate preference from the emergency recovery release; retain old crash markers.
#if REVIT2024
        internal const string AttachedFile="command-strip-attached-v2.txt";
        internal const string ActivatedFile="command-strip-attachment-v2-ack.txt";
#else
        internal const string AttachedFile="command-strip-attached.txt";
#endif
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
        // A per-process marker survives a crash while Revit's internal grid is modified.
        // Another concurrently running Revit instance must never have its marker deleted.
        private static string CurrentAttachmentMarker
        {
            get
            {
                using(var process=Process.GetCurrentProcess())
                    return Path.Combine(Folder,"command-strip-attached-"+process.Id+"-"+process.StartTime.ToUniversalTime().Ticks+".guard");
            }
        }
        internal static bool RecoverInterruptedAttachment()
        {
            bool interrupted=false;
            try
            {
                if(!Directory.Exists(Folder))return false;
                foreach(var path in Directory.EnumerateFiles(Folder,"command-strip-attached-*.guard"))
                {
                    if(string.Equals(path,CurrentAttachmentMarker,StringComparison.OrdinalIgnoreCase))continue;
                    if(!AdaptiveLayoutPolicy.TryParseAttachmentMarker(Path.GetFileName(path),out int pid,out long ticks))continue;
                    bool alive;
                    try{using(var process=Process.GetProcessById(pid))alive=!process.HasExited&&process.StartTime.ToUniversalTime().Ticks==ticks;}
                    catch(ArgumentException){alive=false;}
                    catch{continue;} // Unverifiable process: leave its marker alone.
                    if(alive)continue;
                    interrupted=true;
                    Log("ADAPTIVE previous process ended with an outstanding attachment; attachment disabled until explicitly enabled");
                    // Persist the safe preference before removing recovery evidence.
                    File.WriteAllText(Path.Combine(Folder,AttachedFile),"0");
                    File.Delete(path);
                }
            }
            catch(Exception ex){Log("ADAPTIVE recovery check failed: "+ex.GetType().Name);return true;}
            return interrupted;
        }
        internal static bool BeginAttachment()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                using(var marker=new FileStream(CurrentAttachmentMarker,FileMode.CreateNew,FileAccess.Write,FileShare.Read))
                {
                    marker.WriteByte(1);
                    marker.Flush(true);
                }
                return true;
            }
            catch(Exception ex){Log("ADAPTIVE cannot create recovery marker: "+ex.GetType().Name);return false;}
        }
        internal static bool EndAttachment()
        {
            try{File.Delete(CurrentAttachmentMarker);return true;}
            catch(Exception ex){Log("ADAPTIVE cannot clear recovery marker: "+ex.GetType().Name);return false;}
        }
        private static bool RecoverAttachedPreference()
        {
            if(!RecoverInterruptedAttachment())
            {
#if REVIT2024
                if(Read(AttachedFile)=="0"&&Read("command-strip-recovery-430.txt")!="1")
                {
                    Save("command-strip-recovery-430.txt","1");
                    try
                    {
                        var log=Path.Combine(Folder,"command-strip.log");
                        if(File.Exists(log)&&AdaptiveLayoutPolicy.OldHostQuarantine(File.ReadLines(log)))
                        {
                            Save(AttachedFile,"1");
                            Log("ADAPTIVE restored preference after verified 4.8.29 clean host rollback");
                            return true;
                        }
                    }
                    catch{ /* Leave deliberate or unverified opt-out unchanged. */ }
                }
#endif
                return AdaptiveLayoutPolicy.DefaultAttached(Read(AttachedFile));
            }
            Save(AttachedFile,"0");
            return false;
        }
        internal static bool InitialAttached=>RecoverAttachedPreference();
        internal static HashSet<string> LoadHiddenButtons()
        {
            var hidden=QuickCommandPreferences.HiddenButtons(Read("command-strip-hidden.txt"),Read("command-strip-search-enabled.txt")=="1");
            // Do not change the stored preference: search can be restored in a future version.
            hidden.Add("quick-commands");
            if(Read("command-strip-favorites-enabled.txt")!="1")hidden.Add("quick-favorites");
            hidden.Add("quick-links");return hidden;
        }
        internal static void SaveHiddenButtons(HashSet<string> hidden,bool favoritesEdited=false)
        {
            var stored=new HashSet<string>(hidden,StringComparer.Ordinal);
            // The disabled search control is not a user setting in this version.
            if(!Read("command-strip-hidden.txt").Split('|').Contains("quick-commands"))stored.Remove("quick-commands");
            Save("command-strip-hidden.txt",string.Join("|",stored.OrderBy(x=>x)));
            if(favoritesEdited)Save("command-strip-favorites-enabled.txt",hidden.Contains("quick-favorites")?"0":"1");
        }
        internal static bool LoadHoverMenus()=>AdaptiveLayoutPolicy.HoverEnabled(Read("command-strip-hover-menus.txt"));
        internal static void SaveHoverMenus(bool value)=>Save("command-strip-hover-menus.txt",value?"1":"0");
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
        // Primitive deadline only: Loader retains the single Revit Idling
        // callback. No extra idle handlers, dispatcher loop or background API.
        internal static void RequestAdaptiveIdle()
        {
#if REVIT2024
            AppDomain.CurrentDomain.SetData(CommandStripIdlePolicy.Key,CommandStripIdlePolicy.Deadline(Stopwatch.GetTimestamp(),Stopwatch.Frequency));
#endif
        }
        internal static void StopAdaptiveIdle()
        {
#if REVIT2024
            AppDomain.CurrentDomain.SetData(CommandStripIdlePolicy.Key,null);
#endif
        }
        private static bool restoreAttempted,faultNoted;
        private const string FaultKey="VKiPT.CommandStrip.Faulted";
        private static bool? adaptiveRequested;
        private static bool RequestedPreference
        {
            get{if(!adaptiveRequested.HasValue)adaptiveRequested=StripLocal.InitialAttached;return adaptiveRequested.Value;}
        }
        internal static bool AdaptiveAllowed=>!(AppDomain.CurrentDomain.GetData(FaultKey) is bool faulted&&faulted);
        internal static bool AdaptiveRequested=>AdaptiveAllowed&&RequestedPreference;
        internal static void SetAdaptiveRequested(bool value)
        {
            if(!AdaptiveAllowed)return; // A restart is required after a layout/rollback fault.
            if(!value&&!SuspendAdaptiveForNativeOperation())return;
            adaptiveRequested=value;
            StripLocal.Save(StripLocal.AttachedFile,value?"1":"0");
            ReloadSettings();
        }
        // May be called from a dispatcher exception handler: set a flag only, never touch WPF here.
        internal static void MarkAdaptiveFaulted()=>AppDomain.CurrentDomain.SetData(FaultKey,true);
        internal static bool PauseAdaptiveForContext()
        {
            if(AdaptiveAllowed&&AppDomain.CurrentDomain.GetData(Key) is CommandStripSession session)session.adaptive?.PauseForContext();
            return true;
        }
        internal static bool SuspendAdaptiveForNativeOperation()
        {
            if(!AdaptiveAllowed)return false;
            return !(AppDomain.CurrentDomain.GetData(Key) is CommandStripSession session)||session.adaptive==null||session.adaptive.Suspend("native command");
        }
        internal static bool MainMode
        {
            get
            {
#if REVIT2024
                return !(AppDomain.CurrentDomain.GetData("VKiPT.Ribbon.TestMode") is bool test&&test);
#else
                return true;
#endif
            }
        }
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
            if(!Enabled||!MainMode)return;
            if(!AdaptiveAllowed)
            {
                TaskDialog.Show("ВКиПТ","Мультилента остановлена после ошибки компоновки. Перезапустите Revit.");
                return;
            }
            if(AppDomain.CurrentDomain.GetData(Key) is CommandStripSession existing&&!existing.disposed)
            {existing.ToggleSection(tasksSection,app);return;}
            if(AppDomain.CurrentDomain.GetData(Key) is IDisposable old)old.Dispose();
            if(app==null||app.ActiveUIDocument==null)
            {TaskDialog.Show("ВКиПТ","Откройте модель для командной строки.");return;}
            OpenSession(app,tasksSection,!tasksSection,true);
        }
        internal static void Restore(UIApplication app)
        {
            if(!Enabled||!MainMode||!AdaptiveAllowed||app==null||app.ActiveUIDocument==null)return;
#if REVIT2024
            // Do not automatically reattach a saved recovery-era panel on the first launch.
            if(StripLocal.Read(StripLocal.ActivatedFile)!="1")return;
#endif
            if(AppDomain.CurrentDomain.GetData(Key) is CommandStripSession existing&&!existing.disposed)return;
            var saved=StripLocal.LoadSections();
            if(!saved.Tasks&&!saved.Visibility)return;
            if(AppDomain.CurrentDomain.GetData(Key) is IDisposable old)old.Dispose();
            OpenSession(app,saved.Tasks,saved.Visibility,false);
        }
        // Called by the Loader's existing Idling handler. Never subscribe to Idling from inside Idling.
        internal static void OnIdling(UIApplication app)
        {
            if(app==null)return;
            if(!Enabled||!MainMode)
            {
                if(AppDomain.CurrentDomain.GetData(Key) is CommandStripSession inactive&&!inactive.disposed)
                    inactive.Dispose();
                restoreAttempted=false;
                return;
            }
            if(!AdaptiveAllowed)
            {
                // In particular, do not reopen after closing or changing documents.
                if(AppDomain.CurrentDomain.GetData(Key) is CommandStripSession faulted&&!faulted.disposed)faulted.Dispose();
                if(!faultNoted)
                {
                    faultNoted=true;
                    StripLocal.Save(StripLocal.AttachedFile,"0");
                    StripLocal.Log("ADAPTIVE quarantined; restart required; attached preference disabled");
                }
                restoreAttempted=true;
                return;
            }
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
                if(persist&&!session.disposed)
                {
                    StripLocal.SaveSections(session.showTasks,session.showVisibility);
#if REVIT2024
                    StripLocal.Save(StripLocal.ActivatedFile,"1");
#endif
                }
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
#if REVIT2024
            if((tasksSection?showTasks:showVisibility)&&adaptive!=null&&adaptive.PendingFirstPresentation)
            {
                string block=adaptive.PendingBlockReason;
                if(string.IsNullOrEmpty(block))
                {
                    // The section has never appeared: a repeated request is not
                    // an instruction to close an invisible strip or rebuild it.
                    adaptive.RequestProgress();
                    StripLocal.Log("ADAPTIVE open request still pending");
                    return;
                }
                var dialog=new TaskDialog("ВКиПТ — мультилента")
                {
                    MainInstruction="Мультилента пока не может закрепиться.",
                    MainContent="Можно оставить запрос на открытие или отменить его.\n\nДиагностика: "+block,
                    CommonButtons=TaskDialogCommonButtons.Cancel
                };
                dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1,"Повторить подключение");
                dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink2,"Отменить открытие этой ленты");
                if(dialog.Show()!=TaskDialogResult.CommandLink2){adaptive?.RequestProgress();return;}
            }
#endif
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
        private StripView Create(bool native,bool taskSection,bool visibilitySection,bool atTop,bool adaptiveCompact=false,bool adaptiveCopy=false,IntPtr owner=default(IntPtr))
        {
            var v=new StripView(owner==IntPtr.Zero?ui.MainWindowHandle:owner,dark,native,tasks,visibility,taskSection,visibilitySection,atTop,adaptiveCompact,adaptiveCopy);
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
        private StripView[] CreateAdaptiveContents(IntPtr owner,bool compact,bool embedded)
        {
            bool taskTop=StripLocal.LoadTop(true),visTop=StripLocal.LoadTop(false);
            var result=new List<StripView>();
            try
            {
                if(showTasks&&showVisibility&&taskTop==visTop)result.Add(Create(embedded,true,true,taskTop,compact,true,owner));
                else
                {
                    if(showTasks)result.Add(Create(embedded,true,false,taskTop,compact,true,owner));
                    if(showVisibility)result.Add(Create(embedded,false,true,visTop,compact,true,owner));
                }
                return result.ToArray();
            }
            catch{foreach(var v in result)v.Dispose();throw;}
        }
        private void Open()
        {
            StripLocal.Log("START command strip; attached="+AdaptiveRequested+"; Core="+VersionInfo.Version+"; Loader="+(AppDomain.CurrentDomain.GetData("VKiPT.LoaderVersion")??"unknown")+"; Revit="+ui.Application.VersionNumber+" "+ui.Application.VersionBuild);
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
                if(!AdaptiveAllowed){Dispose();return;}
                dark=FluentTheme.RevitDark();
                if(showTasks)tasks?.RefreshStripTasks();
                if(showVisibility)visibility?.PrepareStrip(app);
                // Attached mode is the normal mode on the exact supported Revit build.
                // Detached document strips are managed by the same adaptive session;
                // no fallback on an unverified native context.
                if(AdaptiveRequested&&AdaptiveLayoutPolicy.Supported(app.Application.VersionNumber,app.Application.VersionBuild))
                {
                    try{adaptive=new AdaptiveStripSession(app,CreateAdaptiveContents);}
                    catch(Exception ex){MarkAdaptiveFaulted();CrashLog.Write(ex,"мультилента: запуск адаптивного режима");Dispose();}
                    dirty=false;
                    return;
                }
                StripLocal.Log("ADAPTIVE not requested or unsupported build; owned-window mode");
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
                    adaptive.Dispose();adaptive=null;
                    placementGate.Reset();
                    // A fault stays fail-closed for this session; no automatic replacement
                    // WPF windows during the same native layout transition.
                    if(!AdaptiveAllowed){Dispose();return;}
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
            catch(Exception ex){MarkAdaptiveFaulted();StripLocal.Log("Check failed: "+ex.GetType().Name);CrashLog.Write(ex,"командная строка: проверка");Dispose();}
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
                {foreach(var w in windows)w.CloseMenus();return;}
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
                        sample=mainRect+"|"+drawingRect+"|"+viewRect+"|"+dpi;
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
            StopAdaptiveIdle();
            try
            {
                CloseHosts();
                visibility?.InvalidateStrip();
            }
            catch(Exception ex){MarkAdaptiveFaulted();CrashLog.Write(ex,"мультилента: завершение сеанса");}
            finally
            {
                if(ReferenceEquals(AppDomain.CurrentDomain.GetData(Key),this))AppDomain.CurrentDomain.SetData(Key,null);
                StripLocal.Log("STOP");
            }
        }
    }
}
