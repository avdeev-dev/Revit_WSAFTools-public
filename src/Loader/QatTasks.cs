using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AW = Autodesk.Windows;

namespace VKiPT.Utilities.Loader
{
    /// <summary>
    /// Кнопка «Задачи» на панели быстрого доступа Revit — родной элемент панели (через библиотеку ленты AdWindows), а не окно поверх
    /// интерфейса: стоит в ряду значков, ничего не перекрывает. Текст и бейдж — число открытых/просроченных задач; список — ближайшие задачи.
    /// Живёт в загрузчике (один экземпляр на сеанс); данные и действия — из ядра через AppDomain. Убирается при закрытии Revit,
    /// чтобы не попасть в сохраняемые настройки панели. Все обращения защищены: если панель недоступна — кнопки просто нет.
    /// </summary>
    public static class QatTasks
    {
        const string UpdateKey = "VKiPT.QatUpdate", ActionKey = "VKiPT.QatAction", VisibleKey = "VKiPT.QatVisible";
        static AW.RibbonSplitButton _btn;
        static object _qat;

        sealed class Cmd : ICommand
        {
            readonly Action _a;
            public Cmd(Action a) { _a = a; }
            public event EventHandler CanExecuteChanged { add { } remove { } }
            public bool CanExecute(object parameter) => true;
            public void Execute(object parameter) { try { _a(); } catch { } }
        }

        public static void Init()
        {
            try
            {
                if (_btn != null) return;
                _qat = typeof(AW.ComponentManager).GetProperty("QuickAccessToolBar", BindingFlags.Public | BindingFlags.Static)?.GetValue(null, null);
                if (_qat == null) return;
                _btn = new AW.RibbonSplitButton
                {
                    Id = "VKiPT_QatTasks", Text = "Задачи", ShowText = true, ShowImage = true, Size = AW.RibbonItemSize.Standard,
                    ToolTip = "Задачи ВКиПТ — загрузка списка…"
                };
                TrySet(_btn, "IsSplit", false);                         // вся кнопка открывает список
                TrySet(_btn, "IsSynchronizedWithCurrentItem", false);   // подпись не заменяется выбранным пунктом
                _btn.Image = Badge(0, false);
                Fill(new string[0]);
                if (!Call(_qat, "AddStandardItem", _btn))
                    (_qat.GetType().GetProperty("Items")?.GetValue(_qat, null) as IList)?.Add(_btn);
                _btn.IsVisible = ReadVisible();
                AppDomain.CurrentDomain.SetData(UpdateKey, (Action<string, string, string[], int, int>)Update);
                AppDomain.CurrentDomain.SetData(VisibleKey, (Action<bool>)(on => { try { if (_btn != null) _btn.IsVisible = on; } catch { } }));
            }
            catch { _btn = null; }
        }

        public static void Shutdown()
        {
            try
            {
                if (_btn == null || _qat == null) return;
                if (!Call(_qat, "RemoveStandardItem", _btn))
                    (_qat.GetType().GetProperty("Items")?.GetValue(_qat, null) as IList)?.Remove(_btn);
                _btn = null;
            }
            catch { }
        }

        /// <summary>Новые данные от ядра (в интерфейсном потоке): подпись, сводка, пункты списка, число открытых и просроченных.</summary>
        static void Update(string text, string tip, string[] lines, int open, int over)
        {
            try
            {
                if (_btn == null) return;
                _btn.Text = text;
                _btn.ToolTip = tip;
                _btn.Image = Badge(open, over > 0);
                Fill(lines ?? new string[0]);
            }
            catch { }
        }

        static void Fill(string[] lines)
        {
            _btn.Items.Clear();
            for (int i = 0; i < lines.Length; i++)
            {
                int idx = i;
                _btn.Items.Add(Item(lines[i], () => Invoke(idx)));
            }
            if (lines.Length == 0) _btn.Items.Add(Item("Открытых задач нет", () => Invoke(-1)));
            _btn.Items.Add(Item("── Все задачи…", () => Invoke(-1)));
            _btn.Items.Add(Item("── Новая задача", () => Invoke(-2)));
            _btn.Items.Add(Item("── Новая задача на текущем виде", () => Invoke(-3)));
        }

        static AW.RibbonButton Item(string text, Action a) =>
            new AW.RibbonButton { Text = text, ShowText = true, ShowImage = false, Size = AW.RibbonItemSize.Standard, CommandHandler = new Cmd(a) };

        static void Invoke(int code)
        {
            if (!App.CanUse("Tasks")) return;
            if (AppDomain.CurrentDomain.GetData(ActionKey) is Action<int> a) a(code);
            else MessageBox.Show("Служба задач ещё не запущена — нажмите «Задачи» на вкладке «ВКиПТ Утилиты».", "Задачи ВКиПТ");
        }

        /// <summary>Значок задач с бейджем: число открытых (красный — есть просроченные).</summary>
        static ImageSource Badge(int count, bool overdue)
        {
            try
            {
                var baseIcon = App.Icon("tasks16.png");
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen())
                {
                    if (baseIcon != null) dc.DrawImage(baseIcon, new Rect(0, 0, 16, 16));
                    if (count > 0)
                    {
                        var brush = overdue ? new SolidColorBrush(Color.FromRgb(220, 40, 40)) : new SolidColorBrush(Color.FromRgb(0, 103, 192));
                        dc.DrawEllipse(brush, new Pen(Brushes.White, 1), new Point(11, 11), 5, 5);
                        var ft = new FormattedText(count > 9 ? "9+" : count.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
                            FlowDirection.LeftToRight, new Typeface("Segoe UI"), count > 9 ? 6 : 7.5, Brushes.White, 1.0);
                        dc.DrawText(ft, new Point(11 - ft.Width / 2, 11 - ft.Height / 2));
                    }
                }
                var bmp = new RenderTargetBitmap(16, 16, 96, 96, PixelFormats.Pbgra32);
                bmp.Render(dv);
                bmp.Freeze();
                return bmp;
            }
            catch { return App.Icon("tasks16.png"); }
        }

        /// <summary>Видимость по настройке задач (tasks.ini, «StatusBar»; по умолчанию — показывать).</summary>
        static bool ReadVisible()
        {
            try
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "tasks.ini");
                if (File.Exists(path))
                    foreach (var l in File.ReadAllLines(path, Encoding.UTF8))
                        if (l.StartsWith("StatusBar\t")) return !l.EndsWith("0");
            }
            catch { }
            return true;
        }

        static bool Call(object target, string method, object arg)
        {
            try
            {
                var m = target.GetType().GetMethod(method, new[] { typeof(AW.RibbonItem) });
                if (m == null) return false;
                m.Invoke(target, new[] { arg });
                return true;
            }
            catch { return false; }
        }

        static void TrySet(object target, string prop, object value)
        {
            try { target.GetType().GetProperty(prop)?.SetValue(target, value, null); } catch { }
        }
    }
}
