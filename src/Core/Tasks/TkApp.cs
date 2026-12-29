using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Control = System.Windows.Forms.Control;
using Form = System.Windows.Forms.Form;
using Point = System.Drawing.Point;
using Autodesk.Revit.UI;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using Timer = System.Windows.Forms.Timer;

namespace VKiPT.Utilities
{
    /// <summary>
    /// Служба задач внутри Revit: окно списка, окна задач (немодальные окна WinForms — НЕ закрепляемая панель),
    /// напоминания. Один экземпляр на сеанс; при горячей перезагрузке ядра прежний останавливается и закрывает свои окна.
    /// Файловые операции (в т.ч. по сетевой папке) выполняются в фоновом потоке — Revit не зависает, если папка недоступна.
    /// </summary>
    internal sealed class TkApp : IDisposable
    {
        const string InstanceKey = "VKiPT.TasksApp";
        const int MorningHour = 9;

        readonly Control _ui = new Control();
        readonly Timer _remindTimer = new Timer { Interval = 30000 };
        readonly Timer _firstTimer = new Timer { Interval = 6000 };
        readonly List<Form> _forms = new List<Form>();
        readonly List<TkEditorForm> _editors = new List<TkEditorForm>();
        readonly List<TkToast> _toasts = new List<TkToast>();
        // UI-thread only. Pending reminders have not been marked as shown; after
        // shutdown/hot update the existing due log can discover them again.
        readonly List<Pending> _pendingToasts = new List<Pending>();
        bool _restacking;
        TkMainForm _main;
        bool _disposed, _themeFromRevit;
        volatile bool _checking;
        bool _refreshAfterCheck;
        readonly HashSet<string> _stripChangesDuringCheck=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> _stripPending=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        DateTime _ctxAt = DateTime.MinValue;

        public readonly IWin32Window Owner;
        public readonly TasksBridge Bridge;
        public TasksSettings Settings = TasksSettings.Load();
        public TasksContext Ctx;

        /// <summary>Создать службу (или вернуть работающую). Вызывать в контексте Revit API: из команды или события простоя.</summary>
        public static TkApp Ensure(UIApplication app)
        {
            var old = AppDomain.CurrentDomain.GetData(InstanceKey) as IDisposable;
            if (old != null)
            {
                if (old is TkApp same && !same._disposed) return same;
                try { old.Dispose(); } catch { }        // прежняя копия — до горячей перезагрузки ядра
            }
            CrashLog.Install();
            var a = new TkApp(app);
            AppDomain.CurrentDomain.SetData(InstanceKey, a);
            return a;
        }

        TkApp(UIApplication app)
        {
            var handle = _ui.Handle;                      // обработчик сообщений интерфейсного потока — для возврата из фоновых потоков и внешних событий
            Owner = new WindowWrapper(app.MainWindowHandle);
            Bridge = TasksBridge.Create();
            var snap = TkRevit.Snapshot(app);
            Ctx = snap.Ctx;
            TkSkin.Init(snap.Dark);
            _themeFromRevit = true;
            RememberContext();

            _remindTimer.Tick += (s, e) => CrashLog.Safe(CheckReminders, "задачи: напоминания");
            _remindTimer.Start();
            _firstTimer.Tick += (s, e) => { _firstTimer.Stop(); if (!_disposed) CrashLog.Safe(CheckReminders, "задачи: первая проверка"); };
            _firstTimer.Start();
            try{Microsoft.Win32.SystemEvents.DisplaySettingsChanged+=DisplaySettingsChanged;}catch{}

            // кнопка «Задачи» на панели быстрого доступа Revit (её ставит загрузчик): её команды приходят сюда
            AppDomain.CurrentDomain.SetData(QatActionKey, (Action<int>)(code => Post(() => QatAction(code))));
            QatVisible(Settings.StatusBar);
        }

        const string QatActionKey = "VKiPT.QatAction", QatUpdateKey = "VKiPT.QatUpdate", QatVisibleKey = "VKiPT.QatVisible";

        /// <summary>Команда из кнопки на панели быстрого доступа: ≥0 — задача из списка, −1 — все задачи, −2 — новая, −3 — новая на текущем виде.</summary>
        void QatAction(int code)
        {
            if (_disposed) return;
            if (code >= 0) OpenSlot(code);
            else if (code == -1) ShowMain();
            else if (code == -2) NewTask(false);
            else if (code == -3) NewTask(true);
        }

        static void QatVisible(bool on)
        {
            try { (AppDomain.CurrentDomain.GetData(QatVisibleKey) as Action<bool>)?.Invoke(on); } catch { }
        }

        /// <summary>Показывать ли кнопку задач на панели быстрого доступа (настройка сохраняется).</summary>
        public void SetStatusBar(bool on)
        {
            Settings.StatusBar = on;
            Settings.Save();
            QatVisible(on);
        }

        void DisplaySettingsChanged(object sender,EventArgs e)=>Post(Restack);

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try{Microsoft.Win32.SystemEvents.DisplaySettingsChanged-=DisplaySettingsChanged;}catch{}
            _pendingToasts.Clear();
            try { AppDomain.CurrentDomain.SetData(QatActionKey, null); } catch { }
            try { _remindTimer.Stop(); _remindTimer.Dispose(); } catch { }
            try { _firstTimer.Stop(); _firstTimer.Dispose(); } catch { }
            foreach(var editor in _editors.ToList())try{editor.Close();}catch{}
            _editors.Clear();
            try { _main?.Close(); } catch { }
            _main=null;
            foreach(var toast in _toasts.ToList())try{toast.Close();}catch{}
            _toasts.Clear();
            foreach (var f in _forms.ToList()) try { f.Close(); } catch { }
            try { Bridge.Dispose(); } catch (Exception ex) { CrashLog.Write(ex, "задачи: освобождение ExternalEvent"); }
            try { _ui.Dispose(); } catch { }
        }

        // ------------------------------------------------------------ потоки

        /// <summary>Выполнить в интерфейсном потоке (из фонового потока или ответа Revit).</summary>
        public void Post(Action a)
        {
            try { if (!_disposed && _ui.IsHandleCreated && !_ui.IsDisposed) _ui.BeginInvoke(new Action(() => { if (!_disposed) CrashLog.Safe(a, "задачи"); })); } catch { }
        }

        /// <summary>Выполнить в фоновом потоке (чтение файлов по сети и т.п.).</summary>
        public void RunBackground(Action a)
        {
            ThreadPool.QueueUserWorkItem(_ => { try { a(); } catch (Exception ex) { CrashLog.Write(ex, "задачи: фоновая работа"); } });
        }

        // ------------------------------------------------------------ имя пользователя, проект, контекст

        public string User => !string.IsNullOrWhiteSpace(Ctx.User) ? Ctx.User : (!string.IsNullOrWhiteSpace(Settings.User) ? Settings.User : Environment.UserName);

        /// <summary>Проект активной модели: заданный вручную, иначе из модели, иначе последний известный.</summary>
        public string ProjectName()
        {
            if (Ctx.DocTitle != null && Settings.Projects.TryGetValue(Ctx.DocTitle, out var p) && !string.IsNullOrWhiteSpace(p)) return p;
            if (!string.IsNullOrWhiteSpace(Ctx.DefaultProject)) return Ctx.DefaultProject;
            return Settings.LastProject ?? "";
        }

        public string PathFor(bool shared) => shared ? TaskStore.SharedPath(Settings.SharedFolder, ProjectName()) : TaskStore.PersonalPath;

        /// <summary>Общая папка доступна и проект определён. Обращается к диске/сети — вызывать из фонового потока.</summary>
        public bool SharedReady() =>
            !string.IsNullOrWhiteSpace(Settings.SharedFolder) && Directory.Exists(Settings.SharedFolder) && ProjectName().Length > 0;

        void RememberContext()
        {
            if (!string.IsNullOrWhiteSpace(Ctx.User)) Settings.User = Ctx.User;
            string pn = ProjectName();
            if (pn.Length > 0) Settings.LastProject = pn;
            Settings.Save();
        }

        /// <summary>Узнать у Revit активную модель и тему (через внешнее событие; не чаще раза в 3 секунды).</summary>
        public void RefreshContext()
        {
            if (_disposed || (DateTime.Now - _ctxAt).TotalSeconds < 3) return;
            _ctxAt = DateTime.Now;
            TkRevit.Context(Bridge, _ui, snap =>
            {
                if (_disposed) return;
                Ctx = snap.Ctx;
                RememberContext();
                if (!_themeFromRevit || TkSkin.Dark != snap.Dark)
                {
                    _themeFromRevit = true;
                    TkSkin.Init(snap.Dark);
                    foreach (var f in _forms.ToList()) TkSkin.Apply(f);
                    foreach(var toast in _toasts.ToList())toast.ApplyTheme();
                    Restack();
                }
                _main?.OnContextChanged();
            });
        }

        public void CurrentLink(bool withSelection, Action<TkLinkResult> done) => TkRevit.Current(Bridge, _ui, withSelection, done);

        public void GoTo(TaskLink link) =>
            TkRevit.GoTo(Bridge, _ui, link, err =>
            {
                if (err != null) MessageBox.Show(Owner, err, "Задачи ВКиПТ", MessageBoxButtons.OK, MessageBoxIcon.Information);
            });

        // ------------------------------------------------------------ окна

        void Register(Form f)
        {
            _forms.Add(f);
            f.FormClosed += (s, e) => _forms.Remove(f);
        }

        // ------------------------------------------------------------ мультилента и отдельный список задач

        public List<string> KnownUsers = new List<string>();

        /// <summary>Показать карточки задач на мультиленте через внешнее событие Revit.</summary>
        public void ShowMain()
        {
            if (_disposed) return;
            if (!Bridge.TryRun(app => {
                if (_disposed) return;
                try { ShowFromCommand(app); }
                catch (Exception ex) {
                    CrashLog.Write(ex, "задачи: показ панели");
                    Post(() => MessageBox.Show(Owner, "Панель задач недоступна: " + ex.Message, "Задачи ВКиПТ", MessageBoxButtons.OK, MessageBoxIcon.Information));
                }
            }, out var reason)) Post(() => MessageBox.Show(Owner, reason, "Задачи ВКиПТ", MessageBoxButtons.OK, MessageBoxIcon.Information));
        }

        /// <summary>Основной интерфейс задач — Command Strip.</summary>
        public void ShowFromCommand(UIApplication app)
        {
            if (_disposed) return;
            CommandStripSession.Show(app,true);
        }

        /// <summary>Обычное отдельное окно «Все задачи» по явному действию пользователя.</summary>
        public void ShowFloating()
        {
            if (_main == null || _main.IsDisposed)
            {
                var view=new TkMainForm(this);
                _main=view;view.Closed+=()=>{if(ReferenceEquals(_main,view))_main=null;};
                try{view.Show();}catch{_main=null;try{view.Close();}catch{}throw;}
            }
            else _main.Activate();
        }

        /// <summary>Новая задача — сразу окно задачи (без открытия списка).</summary>
        public void NewTask(bool onCurrentView) => NewTask(onCurrentView, null);

        public void NewTask(bool onCurrentView, IWin32Window owner)
        {
            bool shared = Settings.Shared;
            if (shared && (string.IsNullOrWhiteSpace(Settings.SharedFolder) || ProjectName().Length == 0))
            {
                // общие задачи без папки или проекта — сначала настройки (раньше это выглядело как «ничего не происходит»)
                OpenSettings(owner);
                return;
            }
            OpenEditor(PathFor(shared), shared, null, KnownUsers, onCurrentView, owner);
        }

        public void OpenSettings(IWin32Window owner) => TkSettingsDialog.Show(this, owner);

        public void OpenEditor(string path, bool shared, TaskItem task, IEnumerable<string> users, bool linkCurrent = false, IWin32Window owner = null)
        {
            if(_disposed)return;
            var f=new TkEditorForm(this,path,shared,task,users,TasksChanged,(owner??Owner).Handle);
            _editors.Add(f);f.Closed+=()=>_editors.Remove(f);
            try{f.Show();}catch{_editors.Remove(f);try{f.Close();}catch{}throw;}
            if (linkCurrent) f.LinkCurrent(false);
        }

        /// <summary>Задачи изменились: обновить окно и (в фоне) напоминания и список на ленте.</summary>
        public void TasksChanged()
        {
            _main?.ReloadList();
            CheckReminders();
        }

        // ------------------------------------------------------------ напоминания

        /// <summary>Моменты напоминаний задачи: (код, когда). Код −1 — наступление срока.</summary>
        static IEnumerable<KeyValuePair<int, DateTime>> Triggers(TaskItem t)
        {
            if (t.Done || !t.DueAt.HasValue) yield break;
            DateTime due = t.DueAt.Value;
            if (t.Reminders.Contains(0))
            {
                var morning = t.DueDate.Value.Date.AddHours(MorningHour);
                if (morning < due) yield return new KeyValuePair<int, DateTime>(0, morning);
            }
            if (t.DueTimeOfDay.HasValue)
            {
                foreach (int m in t.Reminders.Where(x => x > 0)) yield return new KeyValuePair<int, DateTime>(m, due.AddMinutes(-m));
                yield return new KeyValuePair<int, DateTime>(-1, due);
            }
        }

        sealed class Pending
        {
            public TaskItem Task; public string Path; public bool Shared; public int Code; public string Key;
            public string[] Keys;
            public bool Matches(string path,string id)=>Task.Id==id&&string.Equals(Path,path,StringComparison.OrdinalIgnoreCase);
        }
        internal void RemovePendingTaskReminders(string path,string id)
        {
            _pendingToasts.RemoveAll(p=>p.Matches(path,id));
            // Do not let an in-flight snapshot repopulate a completed/rescheduled task.
            if(_checking)_stripChangesDuringCheck.Add(path+"|"+id);
        }

        /// <summary>Задача пользователя с указанием файла — для напоминаний и списка «Мои задачи» на ленте.</summary>
        internal sealed class MyTask { public TaskItem Task; public string Path; public bool Shared; }

        /// <summary>Что сейчас показано в списке «Мои задачи» на ленте (по порядку пунктов).</summary>
        public List<MyTask> RibbonTasks = new List<MyTask>();
        // UI-thread publication of the full sorted personal/assigned open task list.
        internal List<MyTask> StripTasks { get; private set; }
        internal void RefreshStripTasks() => CheckReminders();
        internal void QuickStripTask(MyTask reference,bool complete)
        {
            if(_disposed||reference?.Task==null||!Permissions.Allowed("Tasks"))return;
            string id=reference.Task.Id,path=reference.Path,modified=reference.Task.Modified,user=User;
            bool shared=reference.Shared;
            var key=path+"|"+id;
            if(_stripPending.Contains(key))return;
            var today=DateTime.Today;
            if(!complete)
            {
                var due=reference.Task.DueDate?.Date??today;
                var next=(due>today?due:today).AddDays(1);
                string question="Перенести срок на "+next.ToString("dd.MM.yyyy")+"? Время срока сохранится."+
                    (shared?" Изменение увидят участники общей задачи.":"");
                if(MessageBox.Show(Owner,question,"Задачи ВКиПТ",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
            }
            _stripPending.Add(key);
            RunBackground(()=>
            {
                TaskItem saved=null;string error=null;
                try{saved=TaskStore.EditExisting(path,id,modified,shared,user,complete,today);}
                catch(Exception ex){CrashLog.Write(ex,"задачи: быстрое действие");error=ex.Message;}
                Post(()=>
                {
                    _stripPending.Remove(key);
                    if(saved!=null)
                    {
                        if(_checking)_stripChangesDuringCheck.Add(key);
                        // Only publish confirmed changes; a full fresh read follows.
                        if(StripTasks!=null)
                        {
                            var updated=StripTasks.Where(m=>!(m.Task.Id==id&&string.Equals(m.Path,path,StringComparison.OrdinalIgnoreCase))).ToList();
                            if(!saved.Done)updated.Add(new MyTask{Task=saved,Path=path,Shared=shared});
                            UpdateRibbon(updated);
                        }
                        RemovePendingTaskReminders(path,id);
                        foreach(var toast in _toasts.Where(w=>w.Matches(path,id)).ToList())toast.Close();
                        TasksChanged();
                    }
                    else
                    {
                        MessageBox.Show(Owner,"Не удалось изменить задачу:\n"+error,"Задачи ВКиПТ",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                        CheckReminders();
                    }
                });
            });
        }
        internal void GoToStripTask(MyTask reference)
        {
            if(_disposed||reference?.Task==null||!Permissions.Allowed("Tasks"))return;
            string id=reference.Task.Id,path=reference.Path;
            bool shared=reference.Shared;
            RunBackground(()=>
            {
                var fresh=TaskStore.Load(path).FirstOrDefault(t=>t.Id==id);
                Post(()=>
                {
                    if(fresh==null||fresh.Link==null||shared&&
                        !string.Equals(fresh.Assignee,User,StringComparison.OrdinalIgnoreCase)&&
                        !(string.IsNullOrEmpty(fresh.Assignee)&&string.Equals(fresh.Author,User,StringComparison.OrdinalIgnoreCase)))
                    {MessageBox.Show(Owner,"Привязка задачи недоступна.","Задачи ВКиПТ");return;}
                    GoTo(fresh.Link);
                });
            });
        }
        internal void OpenStripTask(MyTask reference)
        {
            if (_disposed || reference == null || !Permissions.Allowed("Tasks")) return;
            var id=reference.Task.Id;
            var path=reference.Path;
            bool shared=reference.Shared;
            RunBackground(() =>
            {
                var fresh=TaskStore.Load(path).FirstOrDefault(t=>t.Id==id);
                Post(() =>
                {
                    if(fresh==null)
                    {
                        CheckReminders();
                        MessageBox.Show(Owner,"Задача недоступна или удалена. Обновите список.","Задачи ВКиПТ");
                        return;
                    }
                    // Shared task must still belong to the current user as in LoadMine.
                    if(shared && !string.Equals(fresh.Assignee,User,StringComparison.OrdinalIgnoreCase) &&
                        !(string.IsNullOrEmpty(fresh.Assignee)&&string.Equals(fresh.Author,User,StringComparison.OrdinalIgnoreCase)))
                    {
                        CheckReminders();
                        MessageBox.Show(Owner,"Назначение задачи изменилось. Обновите список.","Задачи ВКиПТ");
                        return;
                    }
                    OpenEditor(path,shared,fresh,null);
                });
            });
        }
        string _ribbonSig;

        /// <summary>Задачи пользователя: все личные + общие, где он исполнитель (или автор без исполнителя), по всем проектам общей папки.</summary>
        List<MyTask> LoadMine()
        {
            var res = new List<MyTask>();
            foreach (var t in TaskStore.Load(TaskStore.PersonalPath)) res.Add(new MyTask { Task = t, Path = TaskStore.PersonalPath, Shared = false });
            string folder = Settings.SharedFolder;
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return res;
            string[] files;
            try { files = Directory.GetFiles(folder, "*.tasks.json"); } catch { return res; }
            string user = User;
            foreach (var f in files)
                foreach (var t in TaskStore.Load(f))
                    if (string.Equals(t.Assignee, user, StringComparison.OrdinalIgnoreCase) ||
                        (t.Assignee.Length == 0 && string.Equals(t.Author, user, StringComparison.OrdinalIgnoreCase)))
                        res.Add(new MyTask { Task = t, Path = f, Shared = true });
            return res;
        }

        /// <summary>Какие напоминания пора показать.</summary>
        static List<Pending> FindDue(List<MyTask> mine)
        {
            var res = new List<Pending>();
            var now = DateTime.Now;
            foreach (var m in mine)
            {
                var t = m.Task;
                var due = Triggers(t).Where(x => now >= x.Value && now <= t.DueAt.Value.AddHours(12)).OrderBy(x => x.Value).ToList();
                if (due.Count == 0) continue;
                var fresh = due.Where(x => ReminderLog.Due(ReminderLog.Key(t, x.Key), now)).ToList();
                if (fresh.Count == 0) continue;
                var last = fresh[fresh.Count - 1];
                // Detection is read-only. Mark coalesced keys only after the actual
                // latest reminder fits, is shown and is positioned on-screen.
                res.Add(new Pending { Task=t,Path=m.Path,Shared=m.Shared,Code=last.Key,
                    Key=ReminderLog.Key(t,last.Key),Keys=fresh.Select(x=>ReminderLog.Key(t,x.Key)).ToArray() });
            }
            return res;
        }

        /// <summary>Фоновый проход (каждые 30 с и после изменений): напоминания и сводка «Мои задачи» на ленте.</summary>
        void CheckReminders()
        {
            if (_disposed) return;
            if (_checking) { _refreshAfterCheck=true; return; }
            _checking = true;
            RunBackground(() =>
            {
                List<MyTask> mine = null;
                List<Pending> due = null;
                try { mine = LoadMine(); due = FindDue(mine); }
                catch (Exception ex) { CrashLog.Write(ex, "задачи: фоновая проверка"); }
                Post(() =>
                {
                    _checking=false;
                    if(mine!=null&&due!=null)QueueDue(mine,due);
                    _stripChangesDuringCheck.Clear();
                    Restack();
                    if(_refreshAfterCheck){_refreshAfterCheck=false;CheckReminders();return;}
                    if(mine!=null)UpdateRibbon(mine);
                });
            });
        }

        /// <summary>Обновить «Мои задачи» на ленте — только если список изменился; сама лента меняется через внешнее событие Revit.</summary>
        void UpdateRibbon(List<MyTask> mine)
        {
            var open = mine.Where(m => !m.Task.Done)
                .OrderByDescending(m => m.Task.Overdue)
                .ThenBy(m => m.Task.DueAt ?? DateTime.MaxValue)
                .ThenByDescending(m => m.Task.Priority)
                .ThenBy(m => m.Task.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            StripTasks = open;
            int over = open.Count(m => m.Task.Overdue), today = open.Count(m => m.Task.DueDate?.Date == DateTime.Today);
            var top = open.Take(10).ToList();

            string Line(MyTask m)
            {
                string due = m.Task.DueDate.HasValue ? m.Task.DueText() + " — " : "";
                string s = (m.Task.Overdue ? "⚠ " : "") + due + m.Task.Title;
                return s.Length > 70 ? s.Substring(0, 67) + "…" : s;
            }
            var slots = top.Select(Line).ToList();
            string header = "Мои задачи\n" + (open.Count == 0 ? "нет" : over > 0 ? $"{open.Count} · ⚠{over}" : open.Count.ToString());
            string tip = open.Count == 0
                ? "Открытых задач нет."
                : $"Открыто {open.Count}, просрочено {over}, на сегодня {today}.\n\n" + string.Join("\n", slots) +
                  (open.Count > top.Count ? $"\n… и ещё {open.Count - top.Count}" : "") + "\n\nЩелчок по задаче в списке — открыть её карточку.";
            string sig = header + "|" + tip;
            string qatText = open.Count == 0 ? "Задачи: нет" : "Задачи: " + open.Count + (over > 0 ? " · ⚠" + over : "");
            try { (AppDomain.CurrentDomain.GetData(QatUpdateKey) as Action<string, string, string[], int, int>)?.Invoke(qatText, tip, slots.ToArray(), open.Count, over); }
            catch (Exception ex) { CrashLog.Write(ex, "задачи: панель быстрого доступа"); }
            if (sig == _ribbonSig) return;
            if (Bridge.TryRun(app => { if (!_disposed) ApplyRibbon(app, header, tip, slots); }, out _))
            {
                _ribbonSig = sig;
                RibbonTasks = top;
            }
        }

        static void ApplyRibbon(UIApplication app, string header, string tip, List<string> slots)
        {
            foreach (var panel in app.GetRibbonPanels("ВКиПТ Утилиты"))
            {
                if (panel.Name != "Задачи") continue;
                foreach (var item in panel.GetItems())
                {
                    if (item.Name != "VKiPT_MyTasks" || !(item is PulldownButton pd)) continue;
                    try { pd.ItemText = header; } catch { }
                    try { pd.ToolTip = tip; } catch { }
                    foreach (var sub in pd.GetItems())
                    {
                        if (!int.TryParse(sub.Name.Replace("VKiPT_TaskSlot", ""), out int n)) continue;
                        bool has = n <= slots.Count;
                        try { sub.ItemText = has ? slots[n - 1] : (n == 1 ? "Открытых задач нет" : "—"); } catch { }
                        try { sub.Enabled = Permissions.ButtonAllowed(sub.Name) && has; } catch { }
                        try { sub.Visible = Permissions.ButtonAllowed(sub.Name) && (has || n == 1); } catch { }
                    }
                }
            }
        }

        /// <summary>Пункт списка на ленте: открыть карточку задачи (свежую версию из файла); если списка нет — окно задач.</summary>
        public void OpenSlot(int index)
        {
            if (index < 0 || index >= RibbonTasks.Count) { ShowMain(); return; }
            var r = RibbonTasks[index];
            TaskItem fresh = null;
            try { fresh = TaskStore.Load(r.Path).FirstOrDefault(x => x.Id == r.Task.Id); } catch { }
            if (fresh == null) { CheckReminders(); ShowMain(); return; }   // задачу удалили или закрыли — обновим список
            OpenEditor(r.Path, r.Shared, fresh, null);
        }

        void QueueDue(List<MyTask> mine,List<Pending> due)
        {
            // A missing/unassigned task or changed deadline invalidates a local
            // snapshot, not its persistent due key. A temporary file outage can
            // rediscover the still-unshown reminder when it is available again.
            string Identity(string path,string id)=>path+"|"+id;
            var currentTasks=mine.ToLookup(m=>Identity(m.Path,m.Task.Id),StringComparer.OrdinalIgnoreCase);
            _pendingToasts.RemoveAll(p=>{
                var current=currentTasks[Identity(p.Path,p.Task.Id)].FirstOrDefault();
                if(current==null||current.Task.Done||p.Key!=ReminderLog.Key(current.Task,p.Code)||
                    !Triggers(current.Task).Any(x=>x.Key==p.Code))return true;
                p.Task=current.Task;p.Shared=current.Shared;return false;
            });
            var indices=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            for(int i=0;i<_pendingToasts.Count;i++)indices[Identity(_pendingToasts[i].Path,_pendingToasts[i].Task.Id)]=i;
            foreach(var p in due)
            {
                var id=Identity(p.Path,p.Task.Id);
                if(_stripChangesDuringCheck.Contains(id))continue;
                if(!indices.TryGetValue(id,out int index))
                {indices[id]=_pendingToasts.Count;_pendingToasts.Add(p);}
                else
                {
                    var old=_pendingToasts[index];
                    if(old.Key==ReminderLog.Key(p.Task,old.Code))p.Keys=p.Keys.Concat(old.Keys).Distinct().ToArray();
                    _pendingToasts[index]=p;
                }
            }
        }

        void Restack()
        {
            if(_disposed||_restacking)return;
            _restacking=true;
            try
            {
                var wa=Screen.FromHandle(Owner.Handle).WorkingArea;
                double scale=TkToast.ScaleFor(Owner.Handle);
                // Reserve maximum possible physical sizes, not optimistic measurements
                // of a toast before its WPF HWND moves to a different DPI monitor.
                var layout=new ToastStackLayout(wa,(int)Math.Ceiling(12*scale),(int)Math.Ceiling(8*scale));
                bool Place(TkToast toast)
                {
                    toast.AdaptToWorkArea(wa);
                    toast.ReservationSize(out int width,out int height);
                    return layout.TryReserve(width,height,out var slot)&&toast.DisplayIn(slot);
                }
                foreach(var toast in _toasts.ToList())
                {
                    // A monitor can shrink or disappear. Already-shown windows that
                    // no longer fit remain hidden, retain their actions, and reappear.
                    try{if(!Place(toast)&&toast.IsVisible)toast.Hide();}
                    catch(Exception ex){if(toast.IsVisible)toast.Hide();CrashLog.Write(ex,"задачи: размещение напоминания");}
                }
                foreach(var p in _pendingToasts.ToList())
                {
                    if(_toasts.Any(w=>w.Matches(p.Path,p.Task.Id)))continue;
                    // Recheck the latest key because a background due scan can race
                    // with an earlier actual display or a snooze on the UI thread.
                    if(!ReminderLog.Due(p.Key,DateTime.Now)){_pendingToasts.Remove(p);continue;}
                    TkToast toast=null;
                    bool placed=false;
                    try{toast=new TkToast(this,p.Task,p.Path,p.Shared,p.Code,p.Key);placed=Place(toast);}
                    catch(Exception ex){CrashLog.Write(ex,"задачи: размещение напоминания");}
                    if(!placed){try{toast?.Close();}catch{}if(toast==null)continue;break;}
                    _toasts.Add(toast);_pendingToasts.Remove(p);
                    toast.Closed+=(s,e)=>{_toasts.Remove(toast);if(!_disposed)Restack();};
                    // Persistence occurs only after successful on-screen placement.
                    ReminderLog.MarkShown(p.Keys.Where(k=>ReminderLog.Due(k,DateTime.Now)).ToArray());
                    try{System.Media.SystemSounds.Asterisk.Play();}catch{}
                }
                int waiting=_pendingToasts.Count+_toasts.Count(w=>!w.IsVisible);
                foreach(var toast in _toasts.Where(w=>w.IsVisible))toast.SetWaitingCount(waiting);
            }
            finally{_restacking=false;}
        }

    }
}
