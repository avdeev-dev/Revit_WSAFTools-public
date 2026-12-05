using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace VKiPT.Utilities
{
    /// <summary>
    /// Содержимое закрепляемой панели «Задачи ВКиПТ» — список задач внутри интерфейса Revit (пристыковывается к краю области видов
    /// или вкладкой рядом со «Свойствами»). Правила устойчивости (прежний вылет был при перетаскивании панели):
    ///  • только стандартные элементы WPF — без своих шаблонов и XAML;
    ///  • список НЕ перестраивается в обработчиках Loaded/Unloaded (Revit переносит содержимое при стыковке) — только отложенно;
    ///  • файлы читаются в фоновом потоке, в интерфейс возвращается готовый список;
    ///  • каждый обработчик защищён: ошибка пишется в журнал и не выходит наружу.
    /// Создание и правка задачи — в отдельном окне (как раньше).
    /// </summary>
    internal sealed class TkPaneView : Grid
    {
        static readonly string[] Filters = { "Мои открытые", "Сегодня и просроченные", "7 дней", "Просрочено", "Все открытые", "Выполненные" };

        readonly TkApp _app;
        readonly PaneButton _filterHeader;
        readonly StackPanel _filterChoices;
        readonly List<PaneButton> _filterButtons=new List<PaneButton>();
        int _filterIndex;
        readonly PaneButton _srcPersonal, _srcShared;
        readonly PanePalette _pal;
        readonly TextBox _search;
        readonly TextBlock _banner;
        readonly StackPanel _list;          // столбец строк в прокрутке — без ListBox (его контейнеры ломались при стыковке панели)
        Border _selected;
        readonly Brush _bg, _fg, _fg2, _red, _sel;
        List<TaskItem> _tasks = new List<TaskItem>();
        bool _init, _pending, _detached;
        int _gen;
        int _reloadToken;

        TasksSettings S => _app.Settings;
        string CurrentPath => _app.PathFor(S.Shared);

        void Safe(Action a, string where)
        {
            if (_detached) return;
            try { a(); } catch (Exception ex) { CrashLog.Write(ex, "задачи (панель): " + where); }
        }

        public TkPaneView(TkApp app, bool dark)
        {
            _app = app;
            _pal = PanePalette.Make(dark);
            _bg = _pal.Bg; _fg = _pal.Text; _fg2 = _pal.Text2; _red = _pal.Red; _sel = _pal.Sel;
            Background = _bg; ClipToBounds=true; UseLayoutRounding=true;
            for (int i = 0; i < 4; i++) RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // источник и фильтр
            var top = new Grid { Margin = new Thickness(6, 6, 6, 2) };
            // Stable two-row layout: no moving controls on docking/Loaded/SizeChanged.
            top.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            top.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            // «Личные / Общие» — переключатель из двух плоских кнопок
            var src = new WrapPanel();
            _srcPersonal = new PaneButton("Личные", _pal, "Личные задачи");
            _srcShared = new PaneButton("Общие", _pal, "Общие задачи проекта");
            _srcPersonal.Margin = new Thickness(0, 0, 2, 0); _srcShared.Margin = new Thickness(0);
            src.Children.Add(_srcPersonal); src.Children.Add(_srcShared);
            // Inline dropdown: no popup, native theme template or reparenting during docking.
            var filterBox=new StackPanel{Margin=new Thickness(0,5,0,0)};
            _filterHeader=new PaneButton("",_pal,"Какие задачи показывать"){Margin=new Thickness(0,0,0,0),Padding=new Thickness(9,5,9,5),MinHeight=28,Focusable=true};
            _filterHeader.CompactText();
            _filterChoices=new StackPanel{Visibility=Visibility.Collapsed,Margin=new Thickness(0,3,0,0)};
            void ToggleFilter(){_filterChoices.Visibility=_filterChoices.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;UpdateFilter();}
            _filterHeader.Click+=()=>Safe(ToggleFilter,"раскрыть фильтр");
            _filterHeader.KeyDown+=(s,e)=>{if(e.Key==Key.Enter||e.Key==Key.Space){e.Handled=true;Safe(ToggleFilter,"фильтр");}};
            for(int i=0;i<Filters.Length;i++)
            {
                int index=i;
                var b=new PaneButton(Filters[i],_pal){Margin=new Thickness(0,0,0,2),Padding=new Thickness(8,4,8,4),Focusable=true};
                b.CompactText();b.ToolTip=Filters[i];
                void Select(){_filterIndex=index;_filterChoices.Visibility=Visibility.Collapsed;UpdateFilter();if(!_init)return;if(S.Shared)S.FilterShared=index;else S.Filter=index;S.Save();Fill();}
                b.Click+=()=>Safe(Select,"фильтр");
                b.KeyDown+=(s,e)=>{if(e.Key==Key.Enter||e.Key==Key.Space){e.Handled=true;Safe(Select,"фильтр");}};
                _filterButtons.Add(b);_filterChoices.Children.Add(b);
            }
            filterBox.Children.Add(_filterHeader);filterBox.Children.Add(_filterChoices);
            Grid.SetRow(src, 0); Grid.SetRow(filterBox, 1);
            top.Children.Add(src); top.Children.Add(filterBox);
            Grid.SetRow(top, 0); Children.Add(top);

            // поиск
            _search = _pal.SearchBox("Поиск по задачам"); _search.Margin=new Thickness(6,4,6,4);
            Grid.SetRow(_search, 1); Children.Add(_search);

            // кнопки
            var bar = new WrapPanel { Margin = new Thickness(6, 3, 6, 3) };
            void Btn(string text, string tip, Action a)
            {
                var b = new PaneButton(text, _pal, tip){Padding=new Thickness(8,4,8,4),MinHeight=26};
                b.Click += () => Safe(a, text);
                bar.Children.Add(b);
            }
            Btn("＋ Задача", "Новая задача", () => Later(() => _app.NewTask(false, OwnerWindow())));
            Btn("＋ На виде", "Новая задача, привязанная к открытому виду или листу", () => Later(() => _app.NewTask(true, OwnerWindow())));
            Btn("⟳", "Обновить", () => { _app.RefreshContext(); RequestReload(); });
            Btn("⚙", "Настройки: общая папка, проект, напоминания", () => Later(() => _app.OpenSettings(OwnerWindow())));
            Grid.SetRow(bar, 2); Children.Add(bar);

            _banner = new TextBlock { Margin = new Thickness(8, 2, 8, 4), TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.Bold, Foreground = _fg2 };
            Grid.SetRow(_banner, 3); Children.Add(_banner);

            // список: каждая строка — обычные элементы (без шаблонов)
            // Список — обычный столбец строк в прокрутке. ListBox с готовыми элементами строк ронял Revit при пристыковке панели:
            // Revit пересоздаёт контейнеры строк, элемент на миг оказывается у двух родителей — исключение внутри WPF, вне кода плагина.
            _list = new StackPanel();
            var scroll = new ScrollViewer
            {
                Content = _list, Margin = new Thickness(4, 0, 4, 4),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            Grid.SetRow(scroll, 4); Children.Add(scroll);

            _srcPersonal.Active = !S.Shared; _srcShared.Active = S.Shared;
            _filterIndex = Math.Max(0, Math.Min(Filters.Length - 1, S.Shared ? S.FilterShared : S.Filter)); UpdateFilter();
            _srcPersonal.Click += () => Safe(() => SetShared(false), "источник");
            _srcShared.Click += () => Safe(() => SetShared(true), "источник");
            void SetShared(bool shared)
            {
                if (!_init || S.Shared == shared) return;
                _srcPersonal.Active = !shared; _srcShared.Active = shared;
                S.Shared = shared; S.Save();
                _init = false; _filterIndex = Math.Max(0, Math.Min(Filters.Length - 1, S.Shared ? S.FilterShared : S.Filter)); _filterChoices.Visibility=Visibility.Collapsed;UpdateFilter();_init = true;
                RequestReload();
            }
            _search.TextChanged += (s, e) => Safe(Fill, "поиск");
            _init = true;

            // Revit unloads/reloads the child view while docking. Invalidate an in-flight
            // file read, then request a fresh snapshot after WPF has completed rehosting.
            Loaded += (s, e) => ScheduleReload();
            Unloaded += (s, e) => InvalidatePendingReload();
            IsVisibleChanged += (s, e) =>
            {
                if (IsVisible) ScheduleReload();
                else InvalidatePendingReload();
            };
        }

        void UpdateFilter()
        {
            _filterHeader.Text=Filters[_filterIndex]+(_filterChoices.Visibility==Visibility.Visible?"  ▴":"  ▾");
            _filterHeader.ToolTip=Filters[_filterIndex]+" — выбрать фильтр";
            for(int i=0;i<_filterButtons.Count;i++)_filterButtons[i].Active=i==_filterIndex;
        }

        /// <summary>Отключить от службы (служба перезапущена после обновления ядра).</summary>
        public void Detach() { _detached = true; }

        // ------------------------------------------------------------ загрузка — в фоне, применение — отложенно

        void ScheduleReload()
        {
            if (_detached) return;
            try
            {
                Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
                {
                    if (!_detached && IsLoaded && IsVisible) RequestReload();
                }));
            }
            catch { }
        }

        void InvalidatePendingReload()
        {
            ++_gen;
            ++_reloadToken;
            _pending = false;
        }

        public void RequestReload()
        {
            if (_pending || _detached || !IsLoaded || !IsVisible) return;
            _pending = true;
            int token = ++_reloadToken;
            try
            {
                Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
                {
                    if (token != _reloadToken) return;
                    _pending = false;
                    if (!_detached && IsLoaded && IsVisible) Safe(StartLoad, "обновление");
                }));
            }
            catch
            {
                if (token == _reloadToken) _pending = false;
            }
        }

        void StartLoad()
        {
            int gen = ++_gen;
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
                            : "Общие задачи: проект не определён — откройте модель или задайте имя проекта в настройках (⚙).";
                    else tasks = TaskStore.Load(path);
                }
                catch (Exception ex) { CrashLog.Write(ex, "задачи (панель): загрузка"); }
                try
                {
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                    {
                        if (gen == _gen && !_detached && IsLoaded && IsVisible) Safe(() => Apply(tasks, problem), "показ списка");
                    }));
                }
                catch { }
            });
        }

        void Apply(List<TaskItem> tasks, string problem)
        {
            _tasks = tasks;
            _app.KnownUsers = Users().ToList();
            Fill();
            if (problem != null) { _banner.Text = problem; _banner.Foreground = _fg2; return; }
            var mine = _tasks.Where(Mine).ToList();
            int over = mine.Count(t => t.Overdue), today = mine.Count(t => !t.Done && t.DueDate?.Date == DateTime.Today);
            string where = S.Shared ? $"Проект «{_app.ProjectName()}»" : "Личные";
            _banner.Text = $"{where}: просрочено {over}, на сегодня {today}, открыто {mine.Count(t => !t.Done)}" + (S.Shared ? " (мои)." : ".");
            _banner.Foreground = over > 0 ? _red : _fg2;
        }

        IEnumerable<string> Users() => _tasks.SelectMany(x => new[] { x.Assignee, x.Author });

        bool Mine(TaskItem t) =>
            !S.Shared || string.Equals(t.Assignee, _app.User, StringComparison.OrdinalIgnoreCase) ||
            (t.Assignee.Length == 0 && string.Equals(t.Author, _app.User, StringComparison.OrdinalIgnoreCase));

        IEnumerable<TaskItem> Filtered()
        {
            DateTime today = DateTime.Today;
            IEnumerable<TaskItem> q = _tasks;
            switch (_filterIndex)
            {
                case 0: q = q.Where(t => !t.Done && Mine(t)); break;
                case 1: q = q.Where(t => !t.Done && Mine(t) && t.DueDate.HasValue && t.DueDate.Value.Date <= today); break;
                case 2: q = q.Where(t => !t.Done && Mine(t) && t.DueDate.HasValue && t.DueDate.Value.Date <= today.AddDays(7)); break;
                case 3: q = q.Where(t => t.Overdue && Mine(t)); break;
                case 4: q = q.Where(t => !t.Done); break;
                case 5: q = q.Where(t => t.Done); break;
            }
            string s = (_search.Text ?? "").Trim();
            if (s.Length > 0)
                q = q.Where(t => (t.Title + " " + t.Notes + " " + t.Tags + " " + t.Link?.ViewName + " " + t.Assignee).IndexOf(s, StringComparison.CurrentCultureIgnoreCase) >= 0);
            return q.OrderBy(t => t.Done).ThenBy(t => t.DueAt ?? DateTime.MaxValue).ThenByDescending(t => t.Priority)
                    .ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase);
        }

        void Fill()
        {
            _list.Children.Clear();
            _selected = null;
            // One heading per calendar day; no due date comes last. Keep the existing
            // filter and stable time/priority/title ordering within each section.
            var groups=TaskDateGroups.Group(Filtered(),t=>t.DueDate);
            var today=DateTime.Today;
            foreach(var group in groups)
            {
                var heading=new TextBlock
                {
                    Text=TaskDateGroups.Caption(group.Key,today)+"  ·  "+group.Count(),
                    FontWeight=FontWeights.SemiBold, FontSize=11, Foreground=_fg2,
                    TextWrapping=TextWrapping.Wrap,Margin=new Thickness(5,9,5,4)
                };
                _list.Children.Add(heading);
                _list.Children.Add(new Border{Height=1,Background=_pal.Border,Margin=new Thickness(5,0,5,3)});
                foreach(var t in group)_list.Children.Add(Row(t));
            }
            if(groups.Count==0)_list.Children.Add(new TextBlock{Text="Нет задач по выбранному фильтру.",Foreground=_fg2,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(6,10,6,6)});
        }

        /// <summary>Строка списка: щелчок — выделить, двойной щелчок — открыть задачу (галка и «↗» работают сами по себе).</summary>
        UIElement Row(TaskItem t)
        {
            var b = new Border { Child = MakeItem(t), Padding = new Thickness(5, 4, 5, 4), Margin=new Thickness(0,0,0,2), ClipToBounds=true, CornerRadius = new CornerRadius(3), Background = Brushes.Transparent, Tag = t };
            b.MouseLeftButtonDown += (s, e) => Safe(() =>
            {
                if (_selected != null) _selected.Background = Brushes.Transparent;
                _selected = b; b.Background = _sel;
                if (e.ClickCount >= 2) Later(() => _app.OpenEditor(CurrentPath, S.Shared, t, Users(), false, OwnerWindow()));
            }, "строка");
            return b;
        }

        /// <summary>
        /// Окно, поверх которого открывать окна задач и настроек: окно самой панели (если она откреплена — её отдельное окно,
        /// иначе — окно Revit). Иначе открепленная панель после щелчка забирает фокус обратно и закрывает новое окно собой.
        /// </summary>
        System.Windows.Forms.IWin32Window OwnerWindow()
        {
            try
            {
                if (PresentationSource.FromVisual(this) is System.Windows.Interop.HwndSource src && src.Handle != IntPtr.Zero)
                {
                    var root = TkWin.GetAncestor(src.Handle, 2);          // GA_ROOT — окно верхнего уровня
                    if (root != IntPtr.Zero) return new WindowWrapper(root);
                }
            }
            catch { }
            return null;
        }

        /// <summary>Выполнить после завершения щелчка (мышь отпущена, фокус устоялся) — новое окно не уйдёт под панель.</summary>
        void Later(Action a)
        {
            try
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                {
                    if (_detached) return;
                    try { a(); }
                    catch (Exception ex)
                    {
                        // не молча: показать причину (раньше ошибка уходила только в журнал и выглядела как «ничего не происходит»)
                        CrashLog.Write(ex, "задачи (панель): открыть окно");
                        System.Windows.Forms.MessageBox.Show(OwnerWindow(), "Не удалось открыть окно задачи:\n" + ex.Message +
                            "\n\nПодробности — в %AppData%\\VKiPT_Utilities\\errors.log", "Задачи ВКиПТ");
                    }
                }));
            }
            catch { }
        }

        FrameworkElement MakeItem(TaskItem t)
        {
            var g = new Grid { Tag = t, Margin = new Thickness(0, 2, 0, 2) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var cb = new CheckBox { IsChecked = t.Done, Foreground=_fg, Background=_pal.Ctl, BorderBrush=_pal.Border, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 7, 0), ToolTip = "Выполнено" };
            cb.Click += (s, e) => Safe(() => ToggleDone(t, cb.IsChecked == true), "отметка");
            g.Children.Add(cb);

            var sp = new StackPanel();
            string title = (t.Priority == 3 ? "‼ " : t.Priority == 2 ? "! " : "") + t.Title;
            if (t.Subtasks.Count > 0) title += $"   ☑ {t.Subtasks.Count(x => x.Done)}/{t.Subtasks.Count}";
            var tb = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, Foreground = t.Done ? _fg2 : _fg };
            if (t.Done) tb.TextDecorations = TextDecorations.Strikethrough;
            else if (t.Priority >= 2) tb.FontWeight = FontWeights.Bold;
            sp.Children.Add(tb);
            var parts = new List<string>();
            if (t.DueDate.HasValue) parts.Add((t.Overdue ? "⚠ " : "") + t.DueText() + (t.Reminders.Count > 0 && !t.Done ? " ⏰" : ""));
            if (S.Shared && t.Assignee.Length > 0) parts.Add(t.Assignee);
            if (t.Link != null) parts.Add((t.Link.IsSheet ? "📄 " : "🔗 ") + t.Link.ViewName);
            if (parts.Count > 0)
                sp.Children.Add(new TextBlock { Text = string.Join("  ·  ", parts), Margin=new Thickness(0,2,0,0), TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = t.Overdue ? _red : _fg2 });
            Grid.SetColumn(sp, 1);
            g.Children.Add(sp);

            if (t.Link != null)
            {
                var go = new PaneButton("↗", _pal, "Перейти к виду: " + t.Link.ViewName)
                { Padding = new Thickness(6, 0, 6, 1), Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
                go.Click += () => Safe(() => _app.GoTo(t.Link), "перейти к виду");
                Grid.SetColumn(go, 2);
                g.Children.Add(go);
            }
            return g;
        }

        void ToggleDone(TaskItem t, bool done)
        {
            var c = t.Clone();
            c.Done = done; c.DoneAt = done ? TaskItem.Now() : ""; c.Modified = TaskItem.Now();
            TaskStore.Save(CurrentPath, new[] { c });
            _app.TasksChanged();
        }
    }
}
