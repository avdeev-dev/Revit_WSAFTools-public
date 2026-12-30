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
        internal static StripPreferenceEdit EditPreferences()=>new StripPreferenceEdit(Folder,AttachedFile);
        internal static bool TrySaveUserPreferences(Dictionary<string,string> changes,StripPreferenceEdit edit=null,System.Windows.Window owner=null)
        {
            try{(edit??EditPreferences()).Save(changes);return true;}
            catch(Exception ex)
            {
                Log("User settings not saved: "+ex.Message);
                string error="Не удалось сохранить выбранные настройки. "+ex.Message;
                try
                {
                    if(owner!=null)System.Windows.MessageBox.Show(owner,error,"Настройки мультиленты",System.Windows.MessageBoxButton.OK,System.Windows.MessageBoxImage.Warning);
                    else System.Windows.MessageBox.Show(error,"Настройки мультиленты",System.Windows.MessageBoxButton.OK,System.Windows.MessageBoxImage.Warning);
                }
                catch(Exception notificationError){Log("Settings notification: "+notificationError.GetType().Name);}
                return false;
            }
        }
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
                if(Read(AttachedFile)=="0"&&Read("command-strip-recovery-436.txt")!="1")
                {
                    Save("command-strip-recovery-436.txt","1");
                    try
                    {
                        var log=Path.Combine(Folder,"command-strip.log");
                        var errors=Path.Combine(Folder,"errors.log");
                        if(File.Exists(log)&&File.Exists(errors)&&
                            AdaptiveLayoutPolicy.OldTraversalQuarantine(File.ReadLines(log),File.ReadAllText(errors)))
                        {
                            Save(AttachedFile,"1");
                            Log("ADAPTIVE restored preference after verified UI traversal limit");
                            return true;
                        }
                    }
                    catch{ /* Deliberate opt-out remains unchanged. */ }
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
            return StripPreferenceEdit.EffectiveHidden(Read("command-strip-hidden.txt"),Read("command-strip-favorites-enabled.txt")=="1");
        }
        internal static void SaveHiddenButtons(HashSet<string> hidden,bool favoritesEdited=false)
        {
            // Compatibility for any older internal caller. Do not write forced
            // unavailable controls into persistent preferences.
            var edit=EditPreferences();
            var visible=edit.Hidden.Union(hidden).Where(k=>k!="quick-favorites"||favoritesEdited)
                .Select(k=>new KeyValuePair<string,bool>(k,!hidden.Contains(k)));
            TrySaveUserPreferences(edit.HiddenChanges(visible),edit);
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
        private static DateTime nextRestoreAttempt;
        private const string FaultKey="VKiPT.CommandStrip.Faulted";
        private const string RollbackIncompleteKey="VKiPT.CommandStrip.RollbackIncomplete";
        private static bool? adaptiveRequested;
        private static bool RequestedPreference
        {
            get{if(!adaptiveRequested.HasValue)adaptiveRequested=StripLocal.InitialAttached;return adaptiveRequested.Value;}
        }
        internal static bool AdaptiveAllowed=>!(AppDomain.CurrentDomain.GetData(FaultKey) is bool faulted&&faulted);
        internal static bool AdaptiveRequested=>AdaptiveAllowed&&RequestedPreference;
        internal static bool AttachedPreference=>RequestedPreference;
        internal static bool PrepareAdaptivePreference(bool? value)
        {
            // Do not touch the native document host if the preference is unchanged.
            // Turning off attachment must first confirm safe native restoration.
            return !value.HasValue||value.Value||!RequestedPreference||SuspendAdaptiveForNativeOperation();
        }
        internal static void ApplySavedAdaptivePreference(bool? value)
        {
            if(value.HasValue)adaptiveRequested=value.Value;
            ReloadSettings();
        }
        internal static void SetAdaptiveRequested(bool value)
        {
            if(!PrepareAdaptivePreference(value))return;
            if(StripLocal.TrySaveUserPreferences(new Dictionary<string,string>{{StripLocal.AttachedFile,StripPreferenceEdit.Flag(value)}}))
                ApplySavedAdaptivePreference(value);
            else if(!value)RequestAdaptiveIdle();
        }
        // May be called from a dispatcher exception handler: set a flag only, never touch WPF here.
        internal static void MarkAdaptiveFaulted()=>AppDomain.CurrentDomain.SetData(FaultKey,true);
        internal static void MarkAdaptiveRollbackIncomplete()
        {
            AppDomain.CurrentDomain.SetData(RollbackIncompleteKey,true);
            MarkAdaptiveFaulted();
        }
        private static bool OwnedFallbackAllowed=>!(AppDomain.CurrentDomain.GetData(RollbackIncompleteKey) is bool incomplete&&incomplete);
        internal static bool PauseAdaptiveForContext()
        {
            if(AdaptiveAllowed&&AppDomain.CurrentDomain.GetData(Key) is CommandStripSession session)session.adaptive?.PauseForContext();
            return true;
        }
        internal static bool SuspendAdaptiveForNativeOperation()
        {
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
        private FloatingStripHost overlay;
        private readonly StripPlacementGate overlayGate=new StripPlacementGate();
        private bool overlayPending;
        private bool overlayEvents;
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
            // Native read-only measurement picking may pump UI messages. Never
            // recreate, detach or replace the strip during that callback.
            if(app==null||VisApp.MeasurementShortcutActive)return;
            if(!Enabled)
            {
                if(AppDomain.CurrentDomain.GetData(Key) is CommandStripSession inactive&&!inactive.disposed)
                    inactive.Dispose();
                restoreAttempted=false;
                return;
            }
            if(!AdaptiveAllowed&&!faultNoted)
            {
                faultNoted=true;
                StripLocal.Log("ADAPTIVE native attachment quarantined; "+(OwnedFallbackAllowed?"owned-window fallback":"fallback blocked: rollback incomplete")+"; preference unchanged");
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
            if(restoreAttempted&&DateTime.UtcNow<nextRestoreAttempt)return;
            restoreAttempted=true;
            nextRestoreAttempt=DateTime.UtcNow.AddSeconds(3);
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
                if(persist)TaskDialog.Show("ВКиПТ","Не удалось открыть командную строку. См. журнал.");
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
            if((tasksSection?showTasks:showVisibility)&&!(overlay?.IsPresented??false)&&adaptive!=null&&adaptive.PendingFirstPresentation)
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
                RequestClose(tasksSection,!tasksSection);return;
            }
#endif
            if((tasksSection?showTasks:showVisibility)&&!(overlay?.IsPresented??false)&&!(adaptive?.AnyPresentation??false)&&
                !windows.Any(w=>!w.IsClosed&&w.IsVisible))
            {
                next=0;RequestAdaptiveIdle();
                return;
            }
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
                var changes=new Dictionary<string,string>();
                if(taskSection)changes[StripPreferenceEdit.TaskPositionFile]=StripPreferenceEdit.Position(position);
                if(visibilitySection)changes[StripPreferenceEdit.VisibilityPositionFile]=StripPreferenceEdit.Position(position);
                var settingsOwner=System.Windows.Window.GetWindow(v);
                if(StripLocal.TrySaveUserPreferences(changes,owner:settingsOwner))dirty=true;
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
#if REVIT2024
            overlayEvents=true;
            ui.ViewActivating+=OnOverlayActivating;
            ui.ViewActivated+=OnOverlayActivated;
            ui.DialogBoxShowing+=OnOverlayDialog;
#endif
        }
#if REVIT2024
        // Keep the fallback visible during context transitions, but never let
        // it issue commands for a view that is being closed or switched.
        private void OnOverlayActivating(object sender,Autodesk.Revit.UI.Events.ViewActivatingEventArgs e)
        {PauseOverlay();RequestAdaptiveIdle();}
        private void OnOverlayActivated(object sender,Autodesk.Revit.UI.Events.ViewActivatedEventArgs e)
        {PauseOverlay();RequestAdaptiveIdle();}
        private void OnOverlayDialog(object sender,Autodesk.Revit.UI.Events.DialogBoxShowingEventArgs e)
        {PauseOverlay();}
        private void PauseOverlay()
        {
            try{overlay?.SetActive(false);}
            catch(Exception ex){CrashLog.Write(ex,"мультилента: резервный контекст");}
        }
        private void UnsubscribeOverlay()
        {
            if(!overlayEvents)return;
            overlayEvents=false;
            ui.ViewActivating-=OnOverlayActivating;
            ui.ViewActivated-=OnOverlayActivated;
            ui.DialogBoxShowing-=OnOverlayDialog;
        }
#endif
        private void CloseHosts()
        {
            if(adaptive!=null)
            {
                try{adaptive.Dispose();}catch(Exception ex){MarkAdaptiveRollbackIncomplete();CrashLog.Write(ex,"мультилента: снятие адаптивной панели");}
                adaptive=null;
            }
            overlay?.Dispose();overlay=null;overlayGate.Reset();overlayPending=false;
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
                // Attached mode is the normal mode on the exact supported Revit build.
                // Detached document strips are managed by the same adaptive session;
                // no fallback on an unverified native context.
                if(AdaptiveRequested&&AdaptiveLayoutPolicy.Supported(app.Application.VersionNumber,app.Application.VersionBuild))
                {
                    try{adaptive=new AdaptiveStripSession(app,CreateAdaptiveContents,FallbackOwner,TryReleaseFallback);}
                    catch(Exception ex){MarkAdaptiveFaulted();CrashLog.Write(ex,"мультилента: запуск адаптивного режима");}
                    dirty=false;
                    return;
                }
                StripLocal.Log("ADAPTIVE not requested or unsupported build; owned-window mode");
#if REVIT2024
                // The fallback owns only its own windows, follows the active
                // view, and is recreated after a native window disappears.
                dirty=false;
                return;
#else
                CreateContents(false);
                foreach(var v in contents)
                {
                    var w=new StripWindow(app.MainWindowHandle,v,false);
                    new WindowInteropHelper(w).Owner=app.MainWindowHandle;
                    windows.Add(w);
                }
                // Place only after two valid, identical Idling layout samples.
                dirty=false;
#endif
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
                    // A native fault must not discard the enabled sections.
                    // Reuse the same services and display the independent fallback.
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
                    if(!AdaptiveAllowed){adaptive.Dispose();adaptive=null;}
                }
#if REVIT2024
                PlaceFallback(app);
#else
                if(adaptive==null&&windows.Count>0)Place(app);
#endif
            }
            catch(Exception ex)
            {
                // A failed sample is not a request to close the tool. A later
                // idle can recreate an unexpectedly closed owned window.
                next=clock.ElapsedMilliseconds+1000;
                StripLocal.Log("Check failed; retry: "+ex.GetType().Name);
                CrashLog.Write(ex,"командная строка: проверка");
            }
        }
        private IntPtr FallbackOwner(IntPtr hwnd)=>
            overlay!=null&&overlay.OwnsWindow(hwnd)?overlay.Owner:IntPtr.Zero;

        // A failed hide must not allow a second strip on the same owner.
        private bool TryReleaseFallback(IntPtr owner)
        {
            if(overlay==null||overlay.Owner!=owner)return true;
            overlay.Suspend();
            if(overlay.HasVisibleWindow)return false;
            overlay.Dispose();overlay=null;overlayGate.Reset();overlayPending=false;
            return true;
        }

#if REVIT2024
        private void PlaceFallback(UIApplication app)
        {
            if(!OwnedFallbackAllowed||(adaptive?.HasValidatedActivePresentation??false))
            {
                if(overlay!=null)TryReleaseFallback(overlay.Owner);
                return;
            }
            var uidoc=app.ActiveUIDocument;
            var main=app.MainWindowHandle;
            if(uidoc==null||!StripNative.IsWindow(main))return;
            var active=uidoc.ActiveGraphicalView;
            if(active==null){overlay?.SetActive(false);return;}
            var views=uidoc.GetOpenUIViews();
            StripScreenRect rect=default(StripScreenRect);
            try
            {
                var matches=views.Where(v=>v.ViewId==active.Id).ToArray();
                if(matches.Length!=1){overlay?.SetActive(false);return;}
                using(var r=matches[0].GetWindowRectangle())rect=new StripScreenRect(r.Left,r.Top,r.Right,r.Bottom);
            }
            finally{foreach(var v in views)v.Dispose();}
            var docs=AdaptiveNativeGuard.FindFloatingDocuments(main,new[]{rect});
            bool Own(IntPtr h)=>FallbackOwner(h)!=IntPtr.Zero;
            bool IsDocument(IntPtr h)=>docs.Any(d=>d.Handle==h);
            // Menus, unrelated foreground windows, and incomplete geometry
            // pause placement, never close the previously visible strip.
            if(!AdaptiveNativeGuard.CanInspectAttached(main,Own,out _,IsDocument))
            {overlay?.SetActive(false);return;}
            if(AdaptiveNativeGuard.PointerPressed())return;
            var fg=StripNative.GetForegroundWindow();
            var detached=docs.FirstOrDefault(d=>d.Handle==fg||d.Handle==FallbackOwner(fg));
            if(detached==null&&docs.Length==1&&AdaptiveLayoutPolicy.SameViewArea(rect,docs[0].Bounds))detached=docs[0];
            var owner=detached?.Handle??main;
            if(!AdaptiveLayoutPolicy.UseFallback(AdaptiveAllowed,adaptive?.Covers(owner)??false))
            {
                if(overlay!=null)TryReleaseFallback(overlay.Owner);
                return;
            }
            AdaptiveNativeGuard.FloatingDocument target=detached;
            if(target==null)
            {
                if(!StripNative.GetWindowRect(main,out var outer))return;
                var window=new StripScreenRect(outer.Left,outer.Top,outer.Right,outer.Bottom);
                var root=HwndSource.FromHwnd(main)?.RootVisual as System.Windows.FrameworkElement;
                if(root==null||!root.IsLoaded)return;
                using(var draw=app.DrawingAreaExtents)
                {
                    var drawing=new StripScreenRect(draw.Left,draw.Top,draw.Right,draw.Bottom);
                    if(!StripPlacementGate.TryFit(window,drawing,rect,StripNative.GetDpiForWindow(main),100,out var bounds))
                    {overlay?.SetActive(false);return;}
                    target=new AdaptiveNativeGuard.FloatingDocument{Handle=main,Root=root,Bounds=bounds};
                }
            }
            // An unchanged owner can move with the view without closing.
            // New/reparented owners require two matching geometry samples.
            if(overlay==null||!overlay.Matches(target))
            {
                if(!overlayGate.Observe(target.Handle+"|"+target.Bounds))
                {
                    if(!overlayPending){overlayPending=true;RequestAdaptiveIdle();}
                    return;
                }
                // Never leave two owned strips active while the owner changes.
                // Keep the new target's already verified two-sample gate.
                if(overlay!=null&&!TryReleaseFallback(overlay.Owner))return;
                var replacement=new FloatingStripHost(target,CreateAdaptiveContents);
                try
                {
                    if(!replacement.Place(target)){replacement.Dispose();return;}
                    replacement.SetActive(true);
                }
                catch{replacement.Dispose();throw;}
                overlay=replacement;overlayPending=false;
                StripLocal.Log("OWNED persistent fallback presented");
            }
            else
            {
                overlay.SetActive(overlay.Place(target));
            }
        }
#endif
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
#if REVIT2024
                UnsubscribeOverlay();
#endif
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
