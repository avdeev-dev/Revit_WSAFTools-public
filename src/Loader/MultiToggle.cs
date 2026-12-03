using System;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities.Loader
{
    /// <summary>Кнопка-переключатель «Мультипостроение»: значок «вкл/выкл» и подпись; состояние сообщает ядро («VKiPT.MultiBuildButton»).</summary>
    public static class MultiToggle
    {
        public static PushButton Button;
        static bool _on;

        public static void Init()
        {
            Set(false);
            AppDomain.CurrentDomain.SetData("VKiPT.MultiBuildButton", (Action<bool>)Set);
        }

        public static void Set(bool on)
        {
            _on = on;
            try
            {
                if (Button == null) return;
                Button.LargeImage = App.Icon(on ? "multi_on32.png" : "multi_off32.png");
                Button.Image = App.Icon(on ? "multi_on16.png" : "multi_off16.png");
                Button.ItemText = on ? "Мультипостроение: вкл" : "Мультипостроение";
                string tip = on
                    ? "Включено: начертите продолжение любой трубы пучка — остальные построятся параллельно, с прежними расстояниями между осями. Нажмите, чтобы выключить."
                    : "Выключено. Нажмите и выберите пучок параллельных труб — дальше остальные трубы пучка будут строиться вслед за той, которую вы чертите.";
                App.RememberTip(Button.Name, tip);
                try { Button.ToolTip = App.TipsEnabled() ? tip : ""; } catch { }
            }
            catch { }
        }

        public static void RefreshIcons() => Set(_on);
    }
}
