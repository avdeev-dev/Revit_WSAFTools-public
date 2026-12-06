using System;
using System.IO;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities.Loader
{
    /// <summary>
    /// Кнопка-переключатель «Автоизоляция» (как «Наследовать отметку»): значок «вкл/выкл» и подсказка. Само включение/выключение
    /// обработчика Revit — в ядре; ядро сообщает состояние через AppDomain («VKiPT.AutoInsButton»).
    /// </summary>
    public static class AutoInsToggle
    {
        public static PushButton Button;
        const string Key = "VKiPT.AutoInsButton";
        static string IniPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "autoinsulation.ini");

        public static void Init()
        {
            bool on = false;
            try { on = File.Exists(IniPath) && File.ReadAllText(IniPath).Trim() == "1"; } catch { }
            Set(on && App.ExperimentalReady);
            AppDomain.CurrentDomain.SetData(Key, (Action<bool>)Set);
        }

        public static void Set(bool on)
        {
            try
            {
                if (Button == null) return;
                Button.LargeImage = App.Icon(on ? "autoins_on32.png" : "autoins_off32.png");
                Button.Image = App.Icon(on ? "autoins_on16.png" : "autoins_off16.png");
                Button.ItemText = on ? "Автоизоляция: вкл" : "Автоизоляция";
                string tip = on
                    ? "Включено: новые трубы (и по настройке фитинги и арматура) получают изоляцию по правилам модели. Нажмите, чтобы выключить."
                    : "Выключено. Нажмите, чтобы включить автоизоляцию по правилам модели (правила — «Изоляция» → «Автоизоляция: правила…»).";
                App.RememberTip(Button.Name, tip);
                try { Button.ToolTip = App.TipsEnabled() ? tip : ""; } catch { }
            }
            catch { }
        }

        public static void RefreshIcons()
        {
            bool on = false;
            try { on = File.Exists(IniPath) && File.ReadAllText(IniPath).Trim() == "1"; } catch { }
            Set(on && App.ExperimentalReady);
        }
    }
}
