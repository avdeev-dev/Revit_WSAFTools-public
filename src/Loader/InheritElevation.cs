using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using VKiPT.Utilities.Shared;
using AW = Autodesk.Windows;

namespace VKiPT.Utilities.Loader
{
    /// <summary>
    /// «Наследовать отметку»: пока режим включён, плагин следит за контекстной вкладкой размещения трубы
    /// и активирует встроенный переключатель Revit при каждом новом появлении этой вкладки.
    /// Программный ICommand.Execute сам по себе не обязан переключать IsChecked как физический клик,
    /// поэтому состояние фиксируется отдельно и команда не нажимается повторно на каждом такте таймера.
    /// </summary>
    public static class InheritElevation
    {
        static DispatcherTimer _timer;
        static DateTime _lastAttempt = DateTime.MinValue;
        static DateTime _lastAccessCheck = DateTime.MinValue;
        static readonly InheritElevationActivationGate Activation = new InheritElevationActivationGate();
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
            Activation.Reset();
            _lastAttempt = DateTime.MinValue;

            if (on)
            {
                if (_timer == null)
                {
                    // Таймер работает в UI-потоке Revit; AdWindows не трогаем из фонового потока.
                    _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(200) };
                    _timer.Tick += (s, e) => Tick();
                }
                _timer.Start();
            }
            else _timer?.Stop();

            if (Button != null)
            {
                RefreshIcons();
                string tip = on
                    ? "Включено: плагин автоматически активирует встроенное «Наследовать отметку» при размещении трубы, после Esc и при «Создать аналог». Нажмите, чтобы выключить."
                    : "Выключено. Нажмите, чтобы автоматически включать встроенное «Наследовать отметку» при команде «Труба», после Esc и при «Создать аналог».";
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

        static string ContextKey(AW.RibbonTab tab, AW.RibbonToggleButton button)
        {
            string tabId = string.IsNullOrWhiteSpace(tab.Id) ? Norm(tab.Title) : tab.Id;
            string buttonId = string.IsNullOrWhiteSpace(button.Id) ? Norm(button.Text) : button.Id;
            return tabId + "|" + buttonId;
        }

        /// <summary>Тема Revit сменилась — значок и подпись переключателя под новую тему и состояние.</summary>
        public static void RefreshIcons()
        {
            try
            {
                if (Button == null) return;
                Button.LargeImage = App.Icon(Enabled ? "inherit_on32.png" : "inherit_off32.png");
                Button.Image = App.Icon(Enabled ? "inherit_on16.png" : "inherit_off16.png");
                Button.ItemText = Enabled ? "Наследовать отметку: вкл" : "Наследовать отметку";
            }
            catch { }
        }

        static void Tick()
        {
            if (!Enabled) return;

            DateTime now = DateTime.UtcNow;
            if ((now - _lastAccessCheck).TotalSeconds >= 5)
            {
                _lastAccessCheck = now;
                if (!App.CanUse("InheritElevation")) { Set(false, save: false); return; }
            }

            try
            {
                var ribbon = AW.ComponentManager.Ribbon;
                if (ribbon == null) { Activation.Reset(); return; }

                AW.RibbonToggleButton target = null;
                string context = null;

                foreach (var tab in ribbon.Tabs)
                {
                    if (tab == null || !tab.IsContextualTab || !tab.IsVisible || !IsPipeTab(tab)) continue;
                    foreach (var panel in tab.Panels)
                    {
                        if (panel?.Source == null) continue;
                        foreach (var item in Walk(panel.Source.Items))
                        {
                            if (!(item is AW.RibbonToggleButton button) || !IsInheritElevation(button)) continue;
                            target = button;
                            context = ContextKey(tab, button);
                            break;
                        }
                        if (target != null) break;
                    }
                    if (target != null) break;
                }

                if (target == null || !target.IsEnabled || !target.IsVisible)
                {
                    Activation.Reset();
                    return;
                }

                if (Activation.ShouldInvoke(context, target.IsChecked, target.IsEnabled, target.IsVisible))
                {
                    if ((now - _lastAttempt).TotalMilliseconds < 700) return;
                    _lastAttempt = now;

                    var handler = target.CommandHandler;
                    if (handler != null && !handler.CanExecute(target)) return;

                    bool wasChecked = target.IsChecked;
                    try
                    {
                        // Повторяем порядок обычного ToggleButton: сначала меняется IsChecked, затем вызывается команда.
                        target.IsChecked = true;
                        if (handler != null) handler.Execute(target);
                        if (!target.IsChecked) target.IsChecked = true;
                        Activation.MarkInvoked(context);
                    }
                    catch
                    {
                        try { target.IsChecked = wasChecked; } catch { }
                        throw;
                    }
                    return;
                }

                // После первого вызова не переключаем команду повторно, даже если AdWindows
                // не отразил IsChecked. Восстанавливаем только визуальное состояние.
                if (!target.IsChecked) target.IsChecked = true;
            }
            catch (Exception ex)
            {
                Trace.WriteLine("VKiPT inherit elevation ribbon state: " + ex);
            }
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
