using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace VKiPT.Utilities
{
    /// <summary>Список задач: по умолчанию — назначенные мне. Создание и правка — в отдельном окне.</summary>
    internal sealed class TkMainForm : Form
    {
        static readonly string[] Filters = { "Мои открытые (назначенные мне)", "Сегодня и просроченные", "7 дней", "Просрочено", "Все открытые", "Выполненные" };

        readonly TkApp _app;
        List<TaskItem> _tasks = new List<TaskItem>();
        ComboBox _cmbSource, _cmbFilter;
        TextBox _tbSearch;
        Label _banner;
        DataGridView _grid;
        bool _init;
        Font _fStrike, _fBold;
        readonly ToolTip _tip = UiTips.New();
        readonly System.Windows.Forms.Timer _dockTimer = new System.Windows.Forms.Timer { Interval = 500 };
        readonly TkAppBar _bar = new TkAppBar();
        string _barScreen;
        ContextMenuStrip _dockMenu;
        ToolStripMenuItem[] _dockItems;
        bool _userMoving;
        DateTime _lastActivated = DateTime.MinValue;
        Button _bNew, _bView, _bRefresh, _bDock, _bGear;
        Panel _top;
        Rectangle _floatBounds = Rectangle.Empty;

        TasksSettings S => _app.Settings;
        string CurrentPath => _app.PathFor(S.Shared);

        public TkMainForm(TkApp app)
        {
            _app = app;
            Text = "Задачи ВКиПТ";
            Font = new Font("Segoe UI", 9f);
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(640, 640);
            MinimumSize = new Size(320, 380);

            // порядок добавления важен для Dock: сначала заполняющий элемент, затем нижний и верхний
            _grid = new DataGridView
            {
                Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                RowHeadersVisible = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                ColumnHeadersHeight = 28
            };
            _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "", Width = 30, AutoSizeMode = DataGridViewAutoSizeColumnMode.None, ToolTipText = "Выполнено" });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Задача", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, ReadOnly = true });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Срок", Width = 120, AutoSizeMode = DataGridViewAutoSizeColumnMode.None, ReadOnly = true });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Исполнитель", Width = 110, AutoSizeMode = DataGridViewAutoSizeColumnMode.None, ReadOnly = true });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Вид / лист", Width = 170, AutoSizeMode = DataGridViewAutoSizeColumnMode.None, ReadOnly = true });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "", Width = 30, AutoSizeMode = DataGridViewAutoSizeColumnMode.None, ReadOnly = true, ToolTipText = "Перейти к виду" });
            _grid.Columns[1].DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            _grid.Columns[4].DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            _grid.CellContentClick += OnCellContentClick;
            _grid.CellClick += OnCellClick;
            _grid.CellDoubleClick += (s, e) =>
            {
                if (e.RowIndex >= 0 && e.ColumnIndex != 0 && e.ColumnIndex != 5 && _grid.Rows[e.RowIndex].Tag is TaskItem t) Edit(t);
            };
            Controls.Add(_grid);

            var hint = new Label { Text = "Двойной щелчок — открыть задачу. Напоминания работают, пока открыт Revit, даже если это окно закрыто.",
                                   Dock = DockStyle.Bottom, Height = 22, Tag = "dim", TextAlign = ContentAlignment.MiddleLeft };
            Controls.Add(hint);

            var top = _top = new Panel { Dock = DockStyle.Top, Height = 128, Width = ClientSize.Width };
            _cmbSource = new ComboBox { Left = 8, Top = 8, Width = 480, DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
            _cmbSource.Items.AddRange(new object[] { "Личные задачи", "Общие задачи проекта" });
            _cmbSource.SelectedIndex = S.Shared ? 1 : 0;
            _cmbSource.Width = 440;
            var dock = _bDock = new Button { Text = "📌", Left = 456, Top = 7, Width = 36, Height = 26, Anchor = AnchorStyles.Right | AnchorStyles.Top };
            _tip.SetToolTip(dock, "Положение окна: свободное или панель у края экрана — Revit сужается и панель не перекрывает вид");
            _dockMenu = new ContextMenuStrip();
            _dockItems = new[]
            {
                new ToolStripMenuItem("Свободное окно", null, (s, e) => SetDock(0)),
                new ToolStripMenuItem("Справа — панель на краю экрана (виды Revit сужаются)", null, (s, e) => SetDock(1)),
                new ToolStripMenuItem("Слева — панель на краю экрана (виды Revit сужаются)", null, (s, e) => SetDock(2))
            };
            _dockMenu.Items.AddRange(_dockItems);
            dock.Click += (s, e) =>
            {
                for (int i = 0; i < _dockItems.Length; i++) _dockItems[i].Checked = S.DockSide == i;
                _dockMenu.Show(dock, new Point(0, dock.Height));
            };
            var gear = _bGear = new Button { Text = "⚙", Left = 496, Top = 7, Width = 36, Height = 26, Anchor = AnchorStyles.Right | AnchorStyles.Top };
            _tip.SetToolTip(gear, "Настройки: общая папка бюро, имя проекта, напоминания");
            gear.Click += (s, e) => OpenSettings();
            _cmbFilter = new ComboBox { Left = 8, Top = 38, Width = 220, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbFilter.Items.AddRange(Filters);
            _cmbFilter.SelectedIndex = Math.Max(0, Math.Min(Filters.Length - 1, S.Shared ? S.FilterShared : S.Filter));
            _tbSearch = new TextBox { Left = 236, Top = 39, Width = 296, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
            _tip.SetToolTip(_tbSearch, "Поиск по задачам");
            _bNew = new Button { Text = "＋ Новая задача", Left = 8, Top = 70, Width = 140, Height = 28, Tag = "primary" };
            _bView = new Button { Text = "＋ На текущем виде", Left = 154, Top = 70, Width = 160, Height = 28 };
            _bRefresh = new Button { Text = "⟳", Left = 320, Top = 70, Width = 36, Height = 28 };
            _tip.SetToolTip(_bView, "Новая задача, сразу привязанная к открытому в Revit виду или листу");
            _tip.SetToolTip(_bRefresh, "Обновить (и определить проект по активной модели Revit)");
            _bNew.Click += (s, e) => NewTask(false);
            _bView.Click += (s, e) => NewTask(true);
            _bRefresh.Click += (s, e) => { _app.RefreshContext(); ReloadList(); };
            _banner = new Label { Left = 8, Top = 104, Width = 524, Height = 20, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top, Font = new Font(Font, FontStyle.Bold) };
            top.Controls.AddRange(new Control[] { _cmbSource, dock, gear, _cmbFilter, _tbSearch, _bNew, _bView, _bRefresh, _banner });
            Controls.Add(top);

            _cmbSource.SelectedIndexChanged += (s, e) =>
            {
                if (!_init) return;
                S.Shared = _cmbSource.SelectedIndex == 1; S.Save();
                _init = false; _cmbFilter.SelectedIndex = Math.Max(0, Math.Min(Filters.Length - 1, S.Shared ? S.FilterShared : S.Filter)); _init = true;
                ReloadList();
            };
            _cmbFilter.SelectedIndexChanged += (s, e) =>
            {
                if (!_init) return;
                if (S.Shared) S.FilterShared = _cmbFilter.SelectedIndex; else S.Filter = _cmbFilter.SelectedIndex;
                S.Save(); FillGrid();
            };
            _tbSearch.TextChanged += (s, e) => FillGrid();

            TkSkin.Apply(this);
            LoadBounds();
            // «прилипание»: окно следует за окном Revit и цепляется к краю области видов; пока пользователь сам двигает окно — не мешаем
            ResizeBegin += (s, e) => { _userMoving = true; if (S.DockSide == 0) _floatBounds = Bounds; };
            ResizeEnd += (s, e) => { _userMoving = false; CrashLog.Safe(AfterUserMove, "задачи: окно"); };
            Resize += (s, e) => AdjustColumns();
            Load += (s, e) => AdjustColumns();
            Shown += (s, e) => CrashLog.Safe(SyncDock, "задачи: панель");
            _dockTimer.Tick += (s, e) => CrashLog.Safe(SyncDock, "задачи: панель");
            _dockTimer.Start();
            EventHandler exit = (s, e) => ReleaseBar();
            AppDomain.CurrentDomain.ProcessExit += exit;
            FormClosed += (s, e) =>
            {
                AppDomain.CurrentDomain.ProcessExit -= exit;
                try { _dockTimer.Stop(); _dockTimer.Dispose(); } catch { }
                ReleaseBar();
                _tip.Dispose();
                _dockMenu?.Dispose();
            };
            FormClosing += (s, e) => SaveBounds();
            Activated += (s, e) =>
            {
                if ((DateTime.Now - _lastActivated).TotalSeconds < 5) return;   // активация бывает часто — не чаще раза в 5 с
                _lastActivated = DateTime.Now;
                _app.RefreshContext(); ReloadList();
            };
            _init = true;
            ReloadList();
        }

        // ------------------------------------------------------------ данные

        public void OnContextChanged() { if (!IsDisposed && Visible) ReloadList(); }

        bool Mine(TaskItem t) =>
            !S.Shared || string.Equals(t.Assignee, _app.User, StringComparison.OrdinalIgnoreCase) ||
            (t.Assignee.Length == 0 && string.Equals(t.Author, _app.User, StringComparison.OrdinalIgnoreCase));

        int _loadGen;

        public void ReloadList()
        {
            int gen = ++_loadGen;
            bool shared = S.Shared;
            string path = CurrentPath;
            _app.RunBackground(() =>
            {
                var tasks = new List<TaskItem>();
                string problem = null;
                try
                {
                    if (shared && !_app.SharedReady())
                        problem = string.IsNullOrWhiteSpace(S.SharedFolder) || !Directory.Exists(S.SharedFolder)
                            ? "Общие задачи: укажите общую папку бюро в настройках (⚙)."
                            : "Общие задачи: проект не определён — откройте модель в Revit или задайте имя проекта в настройках (⚙).";
                    else tasks = TaskStore.Load(path);
                }
                catch (Exception ex) { CrashLog.Write(ex, "задачи: загрузка списка"); }
                _app.Post(() => { if (gen == _loadGen && !IsDisposed) ApplyLoaded(tasks, problem); });
            });
        }

        void ApplyLoaded(List<TaskItem> tasks, string problem)
        {
            _tasks = tasks;
            _app.KnownUsers = Users().ToList();
            FillGrid();
            if (problem != null) { _banner.Text = problem; _banner.ForeColor = TkSkin.Accent; return; }
            var mine = _tasks.Where(Mine).ToList();
            int over = mine.Count(t => t.Overdue), today = mine.Count(t => !t.Done && t.DueDate?.Date == DateTime.Today);
            string where = S.Shared ? $"Проект «{_app.ProjectName()}»" : "Личные";
            _banner.Text = $"{where}: просрочено {over}, на сегодня {today}, открыто {mine.Count(t => !t.Done)}" + (S.Shared ? " (мои)." : ".");
            _banner.ForeColor = over > 0 ? TkSkin.Red : TkSkin.Text2;
        }

        IEnumerable<TaskItem> Filtered()
        {
            DateTime today = DateTime.Today;
            IEnumerable<TaskItem> q = _tasks;
            switch (_cmbFilter.SelectedIndex)
            {
                case 0: q = q.Where(t => !t.Done && Mine(t)); break;
                case 1: q = q.Where(t => !t.Done && Mine(t) && t.DueDate.HasValue && t.DueDate.Value.Date <= today); break;
                case 2: q = q.Where(t => !t.Done && Mine(t) && t.DueDate.HasValue && t.DueDate.Value.Date <= today.AddDays(7)); break;
                case 3: q = q.Where(t => t.Overdue && Mine(t)); break;
                case 4: q = q.Where(t => !t.Done); break;
                case 5: q = q.Where(t => t.Done); break;
            }
            string s = _tbSearch.Text.Trim();
            if (s.Length > 0)
                q = q.Where(t => (t.Title + " " + t.Notes + " " + t.Tags + " " + t.Link?.ViewName + " " + t.Assignee).IndexOf(s, StringComparison.CurrentCultureIgnoreCase) >= 0);
            return q.OrderBy(t => t.Done).ThenBy(t => t.DueAt ?? DateTime.MaxValue).ThenByDescending(t => t.Priority)
                    .ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase);
        }

        void FillGrid()
        {
            AdjustColumns();
            _grid.SuspendLayout();
            _grid.Rows.Clear();
            foreach (var t in Filtered())
            {
                string title = (t.Priority == 3 ? "‼ " : t.Priority == 2 ? "! " : "") + t.Title;
                if (t.Subtasks.Count > 0) title += $"   ☑ {t.Subtasks.Count(x => x.Done)}/{t.Subtasks.Count}";
                string due = t.DueDate.HasValue ? (t.Overdue ? "⚠ " : "") + t.DueText() + (t.Reminders.Count > 0 && !t.Done ? " ⏰" : "") : "";
                int i = _grid.Rows.Add(t.Done, title, due, t.Assignee, t.Link == null ? "" : (t.Link.IsSheet ? "📄 " : "🔗 ") + t.Link.ViewName, t.Link == null ? "" : "↗");
                var row = _grid.Rows[i];
                row.Tag = t;
                if (t.Done)
                {
                    row.DefaultCellStyle.ForeColor = TkSkin.Text2;
                    row.DefaultCellStyle.Font = _fStrike ?? (_fStrike = new Font(Font, FontStyle.Strikeout));
                }
                else if (t.Priority >= 2) row.Cells[1].Style.Font = _fBold ?? (_fBold = new Font(Font, FontStyle.Bold));
                if (t.Overdue) row.Cells[2].Style.ForeColor = TkSkin.Red;
            }
            _grid.ClearSelection();
            _grid.ResumeLayout();
        }

        // ------------------------------------------------------------ действия

        void OnCellContentClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 0 || !(_grid.Rows[e.RowIndex].Tag is TaskItem t)) return;
            _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            bool done = _grid[0, e.RowIndex].Value is bool b && b;
            var c = t.Clone();
            c.Done = done; c.DoneAt = done ? TaskItem.Now() : ""; c.Modified = TaskItem.Now();
            try { TaskStore.Save(CurrentPath, new[] { c }); }
            catch (Exception ex) { CrashLog.Write(ex, "задачи"); MessageBox.Show(this, "Не удалось сохранить задачу:\n" + ex.Message, Text); }
            BeginInvoke(new Action(_app.TasksChanged));
        }

        void OnCellClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 5 || !(_grid.Rows[e.RowIndex].Tag is TaskItem t) || t.Link == null) return;
            _app.GoTo(t.Link);
        }

        IEnumerable<string> Users() => _tasks.SelectMany(x => new[] { x.Assignee, x.Author });

        void Edit(TaskItem t) => _app.OpenEditor(CurrentPath, S.Shared, t, Users());

        public void NewTask(bool onCurrentView)
        {
            if (S.Shared && (string.IsNullOrWhiteSpace(S.SharedFolder) || _app.ProjectName().Length == 0)) { OpenSettings(); return; }
            _app.OpenEditor(CurrentPath, S.Shared, null, Users(), onCurrentView);
        }

        // ------------------------------------------------------------ настройки

        void OpenSettings()
        {
            TkSettingsDialog.Show(_app, this);
        }

        // ------------------------------------------------------------ прилипание к окну Revit

        /// <summary>Узкое окно показывает меньше колонок: «Вид / лист» — от 660 px, «Исполнитель» — от 520 px.</summary>
        void AdjustColumns()
        {
            if (_grid == null || _grid.Columns.Count < 6) return;
            int w = ClientSize.Width;
            AdjustTop(w);
            _grid.Columns[3].Visible = S.Shared && w >= 520;
            _grid.Columns[4].Visible = w >= 660;
            _grid.Columns[2].Width = w >= 420 ? 120 : 96;
        }

        /// <summary>В узком окне поиск занимает отдельную строку, кнопки остаются доступны.</summary>
        void AdjustTop(int w)
        {
            if (_top == null || _bDock == null || _bGear == null || _bNew == null || _bView == null || _bRefresh == null || _cmbFilter == null || _tbSearch == null || _banner == null || w <= 0) return;
            int P(int n) => Math.Max(1, (int)Math.Round(n * DeviceDpi / 96.0));
            bool narrow = w < P(460);
            int pad = P(8), gap = P(6), glyph = P(36), avail = Math.Max(1, w - 2 * pad);
            _top.SuspendLayout();
            try
            {
                // Manual responsive layout; avoid fighting WinForms Anchor on the same controls.
                foreach (var c in new Control[] { _cmbSource, _bDock, _bGear, _cmbFilter, _tbSearch, _bNew, _bView, _bRefresh, _banner })
                    c.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                _bGear.SetBounds(Math.Max(pad, w - pad - glyph), P(7), glyph, P(26));
                _bDock.SetBounds(Math.Max(pad, _bGear.Left - gap - glyph), P(7), glyph, P(26));
                _cmbSource.SetBounds(pad, P(8), Math.Max(1, _bDock.Left - pad - gap), _cmbSource.Height);
                int filterWidth = narrow ? avail : Math.Min(P(220), Math.Max(1, avail / 2));
                _cmbFilter.SetBounds(pad, P(38), filterWidth, _cmbFilter.Height);
                _tbSearch.Visible = true;
                _tbSearch.SetBounds(narrow ? pad : _cmbFilter.Right + gap, narrow ? P(68) : P(39),
                    narrow ? avail : Math.Max(1, w - pad - _cmbFilter.Right - gap), _tbSearch.Height);
                int y = narrow ? P(100) : P(70);
                int actionSpace = Math.Max(2, avail - glyph - 2 * gap);
                int first = Math.Min(P(narrow ? 100 : 140), actionSpace / 2);
                int second = Math.Min(P(narrow ? 110 : 160), actionSpace - first);
                _bNew.Text = narrow ? "＋ Задача" : "＋ Новая задача";
                _bView.Text = narrow ? "＋ На виде" : "＋ На текущем виде";
                _bNew.SetBounds(pad, y, Math.Max(1, first), P(28));
                _bView.SetBounds(_bNew.Right + gap, y, Math.Max(1, second), P(28));
                _bRefresh.SetBounds(_bView.Right + gap, y, glyph, P(28));
                _banner.SetBounds(pad, y + P(34), avail, P(36));
                _top.Height = y + P(74);
            }
            finally { _top.ResumeLayout(false); }
        }

        IntPtr RevitHandle => _app.Owner?.Handle ?? IntPtr.Zero;

        Screen RevitScreen()
        {
            try { var h = RevitHandle; return h != IntPtr.Zero ? Screen.FromHandle(h) : Screen.FromControl(this); }
            catch { return Screen.PrimaryScreen; }
        }

        /// <summary>
        /// Привести панель в соответствие с настройкой (таймер, показ окна, изменения). Панель на краю экрана держится, пока окно видно
        /// и Revit не свёрнут; если Revit перенесли на другой монитор — панель переезжает туда же.
        /// </summary>
        void SyncDock()
        {
            if (_userMoving || !IsHandleCreated || IsDisposed) return;
            var rh = RevitHandle;
            bool want = S.DockSide != 0 && Visible && WindowState == FormWindowState.Normal && !(rh != IntPtr.Zero && TkWin.IsIconic(rh));
            if (!want) { ReleaseBar(); return; }
            var scr = RevitScreen();
            if (_bar.Registered && _barScreen != scr.DeviceName) ReleaseBar();
            if (!_bar.Registered)
            {
                if (!_bar.Register(Handle)) return;
                _barScreen = scr.DeviceName;
            }
            ApplyBar(scr);
        }

        /// <summary>Зарезервировать полосу у края монитора и поставить окно в неё.</summary>
        void ApplyBar(Screen scr)
        {
            if (!_bar.Registered) return;
            int w = Math.Max(MinimumSize.Width, Math.Min(S.DockWidth <= 0 ? 400 : S.DockWidth, Math.Min(900, scr.Bounds.Width / 2)));
            var r = _bar.SetPos(Handle, S.DockSide == 1, w, scr.Bounds, scr.WorkingArea);
            if (r.Width > 0 && r.Height > 0 && Bounds != r) Bounds = r;
        }

        void ReleaseBar()
        {
            try { if (_bar.Registered) _bar.Remove(Handle); } catch { }
        }

        /// <summary>Система сообщает об изменении панелей (другая панель, смена разрешения) — встать заново.</summary>
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == TkAppBar.CallbackMessage && m.Msg != 0)
            {
                try { if ((int)m.WParam == TkAppBar.ABN_POSCHANGED && _bar.Registered) BeginInvoke(new Action(() => CrashLog.Safe(() => ApplyBar(RevitScreen()), "задачи: панель"))); }
                catch { }
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            ReleaseBar();
            base.OnHandleDestroyed(e);
        }

        /// <summary>Пользователь закончил двигать/менять окно: у края экрана — становится панелью, в стороне — свободным окном; новая ширина запоминается.</summary>
        void AfterUserMove()
        {
            var scr = RevitScreen();
            int snap = (int)(40 * DeviceDpi / 96f);
            int side = Math.Abs(Bounds.Right - scr.Bounds.Right) <= snap ? 1 : Math.Abs(Bounds.Left - scr.Bounds.Left) <= snap ? 2 : 0;
            if (side != S.DockSide) ReleaseBar();
            S.DockSide = side;
            if (side != 0) S.DockWidth = Width;
            S.Save();
            SyncDock();
        }

        /// <summary>Меню «положение окна»: 0 — свободное, 1 — панель справа, 2 — панель слева.</summary>
        void SetDock(int side)
        {
            bool wasDocked = S.DockSide != 0;
            if (side != S.DockSide) ReleaseBar();
            if (side == 0 && wasDocked && !_floatBounds.IsEmpty) Bounds = _floatBounds;     // вернуть прежнее свободное положение
            else if (side != 0 && !wasDocked) _floatBounds = Bounds;
            S.DockSide = side;
            if (side != 0 && S.DockWidth < MinimumSize.Width) S.DockWidth = 400;
            S.Save();
            SyncDock();
        }

        // ------------------------------------------------------------ положение окна

        static string BoundsFile => Path.Combine(TaskStore.Dir, "tasks_window.ini");

        void LoadBounds()
        {
            try
            {
                if (!File.Exists(BoundsFile)) return;
                var p = File.ReadAllText(BoundsFile, Encoding.UTF8).Split(',');
                if (p.Length < 4) return;
                var r = new Rectangle(int.Parse(p[0], CultureInfo.InvariantCulture), int.Parse(p[1], CultureInfo.InvariantCulture),
                                      int.Parse(p[2], CultureInfo.InvariantCulture), int.Parse(p[3], CultureInfo.InvariantCulture));
                if (Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(r)) && r.Width >= MinimumSize.Width && r.Height >= MinimumSize.Height)
                {
                    StartPosition = FormStartPosition.Manual;
                    Bounds = r;
                    _floatBounds = r;
                }
            }
            catch { }
        }

        void SaveBounds()
        {
            try
            {
                if (WindowState != FormWindowState.Normal) return;
                if (S.DockSide != 0) return;                 // положение прижатого окна определяется окном Revit
                Directory.CreateDirectory(TaskStore.Dir);
                File.WriteAllText(BoundsFile, string.Join(",", Left, Top, Width, Height), Encoding.UTF8);
            }
            catch { }
        }
    }
}
