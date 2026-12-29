using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using ToolTip = System.Windows.Forms.ToolTip;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities
{
    /// <summary>
    /// Подсказки при наведении курсора — включаются и выключаются в «Настройке ленты». Действует на ленту (описание кнопки и блока)
    /// и на подсказки внутри окон плагина. Настройка — %AppData%\WFAS_Tools\ui.ini (её же читает загрузчик при запуске).
    /// </summary>
    public static class UiTips
    {
        const string Tab = "ВКиПТ Утилиты";
        const string TipsKey = "VKiPT.RibbonTips", LongKey = "VKiPT.RibbonLong";
        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WFAS_Tools", "ui.ini");
        static string LegacyFilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "ui.ini");
        internal static SettingsSnapshot Snapshot() => new SettingsSnapshot(FilePath, LegacyFilePath);
        static readonly List<WeakReference> _tips = new List<WeakReference>();
        static bool? _enabled;

        public static bool Enabled
        {
            get
            {
                if (_enabled == null)
                {
                    _enabled = true;
                    try { _enabled = RibbonSettingsPolicy.TipsEnabled(Snapshot().Lines()); }
                    catch { }
                }
                return _enabled.Value;
            }
        }

        /// <summary>Подсказка для окна плагина: показывается, только если подсказки включены.</summary>
        public static ToolTip New()
        {
            var t = new ToolTip { Active = Enabled };
            lock (_tips)
            {
                _tips.RemoveAll(w => !w.IsAlive);
                _tips.Add(new WeakReference(t));
            }
            return t;
        }

        /// <summary>Включить/выключить подсказки: сохранить, применить к открытым окнам и к ленте.</summary>
        public static void Set(bool on, UIApplication app)
        {
            var snapshot=Snapshot();
            LocalSettingsFiles.Save(new[]{new SettingsWrite(snapshot,RibbonSettingsPolicy.UpdateTips(snapshot.Lines(),on))});
            ApplySaved(on,app);
        }

        internal static void ApplySaved(bool on,UIApplication app)
        {
            _enabled = on;
            lock (_tips)
                foreach (var w in _tips)
                    if (w.Target is ToolTip t) try { t.Active = on; } catch { }
            ApplyRibbon(app);
        }

        /// <summary>Подсказки кнопок ленты: исходные тексты запомнены загрузчиком при запуске Revit.</summary>
        public static void ApplyRibbon(UIApplication app)
        {
            var tips = AppDomain.CurrentDomain.GetData(TipsKey) as Dictionary<string, string>;
            var longs = AppDomain.CurrentDomain.GetData(LongKey) as Dictionary<string, string>;
            if (tips == null || app == null) return;
            bool on = Enabled;
            try
            {
                foreach (var p in app.GetRibbonPanels(Tab))
                    foreach (var it in p.GetItems().SelectMany(x => x is PulldownButton pd ? new RibbonItem[] { x }.Concat(pd.GetItems()) : new[] { x }))
                    {
                        if (it.Name.StartsWith("VKiPT_MyTasks") || it.Name.StartsWith("VKiPT_TaskSlot")) continue;   // это данные, не справка
                        if (tips.TryGetValue(it.Name, out var tt)) SetTip(it, on ? tt : "");
                        if (longs != null && longs.TryGetValue(it.Name, out var ld)) try { it.LongDescription = on ? ld : ""; } catch { }
                    }
            }
            catch { }
        }

        static void SetTip(Autodesk.Revit.UI.RibbonItem it, string text)
        {
            try { it.ToolTip = text; }
            catch { try { it.ToolTip = " "; } catch { } }
        }

        /// <summary>Подсказка кнопки, меняемой на ходу (быстрые кнопки фильтров): запомнить текст и вернуть, что показывать сейчас.</summary>
        public static string Ribbon(string itemName, string tip)
        {
            if (AppDomain.CurrentDomain.GetData(TipsKey) is Dictionary<string, string> tips) tips[itemName] = tip;
            return Enabled ? tip : "";
        }
    }
}
