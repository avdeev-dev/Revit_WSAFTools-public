using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using AW = Autodesk.Windows;

namespace VKiPT.Utilities.Loader
{
    /// <summary>
    /// «Наследовать отметку»: пока режим включён, плагин следит за лентой Revit и, как только появляется
    /// вкладка размещения трубы с выключенной кнопкой «Наследовать отметку», нажимает её.
    /// Это покрывает команду «Труба», повторный старт после Esc и «Создать аналог».
    /// Живёт в загрузчике (один экземпляр на сеанс) — ядро обновляется без перезапуска, а таймер должен быть один.
    /// </summary>
    public static class InheritElevation
    {
        static DispatcherTimer _timer;
        static DateTime _lastPress = DateTime.MinValue;
        static DateTime _lastAccessCheck = DateTime.MinValue;
        public static PushButton Button;
        public static bool Enabled { get; private set; }

        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "inherit_elevation.ini");

        public static void Init()
        {
            bool on = false;
            try { on = File.Exists(FilePath) && File.ReadAllText(FilePath, Encoding.UTF8).Contains("Enabled\t1"); } catch { }
            Set(on, save: false);
        }

        public static void Toggle() => Set(!Enabled, save: true);

        static void Set(bool on, bool save)
        {
            Enabled = on;
            if (on)
            {
                if (_timer == null)
                {
                    // таймер интерфейсного потока Revit: обращения к ленте — только из него
                    _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(200) };
                    _timer.Tick += (s, e) => Tick();
                }
                _timer.Start();
            }
            else _timer?.Stop();

            if (Button != null)
            {
                Button.LargeImage = App.Icon(on ? "inherit_on32.png" : "inherit_off32.png");
                Button.Image = App.Icon(on ? "inherit_on16.png" : "inherit_off16.png");
                string tip = on
                    ? "Включено: «Наследовать отметку» нажимается автоматически при размещении трубы. Нажмите, чтобы выключить."
                    : "Выключено. Нажмите, чтобы плагин сам включал «Наследовать отметку» при команде «Труба», после Esc и при «Создать аналог».";
                App.RememberTip(Button.Name, tip);
                try { Button.ToolTip = App.TipsEnabled() ? tip : ""; } catch { }
            }
            if (save)
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    File.WriteAllText(FilePath, "Enabled\t" + (on ? 1 : 0), Encoding.UTF8);
                }
                catch { }
        }

        static readonly Regex Spaces = new Regex(@"\s+");

        static string Norm(string s) => Spaces.Replace(s ?? "", " ").Trim();

        static bool IsInheritElevation(AW.RibbonItem it)
        {
            string id = it.Id ?? "";
            if (id.IndexOf("INHERIT", StringComparison.OrdinalIgnoreCase) >= 0 && id.IndexOf("ELEV", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            string text = Norm(it.Text);
            return text.Equals("Наследовать отметку", StringComparison.CurrentCultureIgnoreCase) ||
                   text.Equals("Inherit Elevation", StringComparison.OrdinalIgnoreCase);
        }

        static bool IsPipeTab(AW.RibbonTab tab)
        {
            string t = Norm(tab.Title) + " " + (tab.Id ?? "");
            return t.IndexOf("труб", StringComparison.CurrentCultureIgnoreCase) >= 0 ||
                   t.IndexOf("pipe", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static IEnumerable<AW.RibbonItem> Walk(IEnumerable<AW.RibbonItem> items)
        {
            if (items == null) yield break;
            foreach (var it in items)
            {
                if (it == null) continue;
                yield return it;
                IEnumerable<AW.RibbonItem> children = null;
                if (it is AW.RibbonRowPanel row) children = row.Items;
                else if (it is AW.RibbonListButton list) children = list.Items;
                if (children != null) foreach (var c in Walk(children)) yield return c;
            }
        }

        /// <summary>Тема Revit сменилась — значок переключателя под новую тему.</summary>
        public static void RefreshIcons()
        {
            try
            {
                if (Button == null) return;
                Button.LargeImage = App.Icon(Enabled ? "inherit_on32.png" : "inherit_off32.png");
                Button.Image = App.Icon(Enabled ? "inherit_on16.png" : "inherit_off16.png");
            }
            catch { }
        }

        static void Tick()
        {
            if ((DateTime.UtcNow - _lastAccessCheck).TotalSeconds >= 5)
            {
                _lastAccessCheck = DateTime.UtcNow;
                if (!App.CanUse("InheritElevation")) { Set(false, save: false); return; }
            }
            try
            {
                var ribbon = AW.ComponentManager.Ribbon;
                if (ribbon == null) return;
                if ((DateTime.Now - _lastPress).TotalMilliseconds < 700) return;   // дать Revit обновить состояние кнопки

                foreach (var tab in ribbon.Tabs)
                {
                    if (tab == null || !tab.IsContextualTab || !tab.IsVisible || !IsPipeTab(tab)) continue;
                    foreach (var panel in tab.Panels)
                    {
                        if (panel?.Source == null) continue;
                        foreach (var it in Walk(panel.Source.Items))
                        {
                            if (!(it is AW.RibbonToggleButton tb) || !IsInheritElevation(tb)) continue;
                            if (tb.IsChecked || !tb.IsEnabled || !tb.IsVisible) return;
                            var h = tb.CommandHandler;
                            if (h != null && h.CanExecute(tb)) h.Execute(tb);
                            else tb.IsChecked = true;
                            _lastPress = DateTime.Now;
                            return;
                        }
                    }
                }
            }
            catch { /* лента в переходном состоянии — попробуем на следующем такте */ }
        }
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class InheritElevationCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            if (!App.CanUse("InheritElevation")) return Result.Cancelled;
            InheritElevation.Toggle();
            return Result.Succeeded;
        }
    }
}
