using System.Drawing;

namespace VKiPT.Utilities
{
    /// <summary>Цвета Fluent (Windows 11) для светлой и тёмной темы.</summary>
#if WFAS_LOADER
    internal sealed class FluentPalette
#else
    public sealed class FluentPalette
#endif
    {
        public bool Dark;
        public Color Bg, Card, Border, Text, Text2, Ctl, CtlHover, CtlPressed, CtlBorder,
                     Accent, AccentHover, AccentPressed, OnAccent, Sel, SelText, Disabled, Alt;
    }

    internal static class FluentPaletteFactory
    {
        static Color Mix(Color a, Color b, double t) => Color.FromArgb(
            (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        static Color Hex(int rgb) => Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);

        /// <summary>
        /// Палитра окон. Тёмная — сине-графитовая (не серо-чёрная), светлая — холодный светлый фон и белые карточки;
        /// акцент — фиксированный синий (не зависит от цвета Windows, который может быть серым). Та же гамма — у окон задач и панелей.
        /// </summary>
        internal static FluentPalette Make(bool dark)
        {
            if (!dark)
            {
                Color acc = Hex(0x0067B8);
                return new FluentPalette
                {
                    Dark = false, Bg = Hex(0xF3F5F7), Card = Hex(0xFFFFFF), Border = Hex(0xE1E5EA),
                    Text = Hex(0x202A38), Text2 = Hex(0x536171), Ctl = Hex(0xFFFFFF), CtlHover = Hex(0xEBF2FA),
                    CtlPressed = Hex(0xDAE7F5), CtlBorder = Hex(0xC8D0DA), Accent = acc,
                    AccentHover = Mix(acc, Color.Black, 0.08), AccentPressed = Mix(acc, Color.Black, 0.14),
                    OnAccent = Color.White, Sel = Mix(acc, Color.White, 0.84), SelText = Hex(0x202A38),
                    Disabled = Hex(0x657180), Alt = Hex(0xF8FAFC)
                };
            }
            Color accD = Hex(0x73B8FF);
            return new FluentPalette
            {
                Dark = true, Bg = Hex(0x202428), Card = Hex(0x292E34), Border = Hex(0x424A53),
                Text = Hex(0xF1F4F8), Text2 = Hex(0xB9C3D0), Ctl = Hex(0x30363D), CtlHover = Hex(0x39434D),
                CtlPressed = Hex(0x252C33), CtlBorder = Hex(0x56616F), Accent = accD,
                AccentHover = Mix(accD, Color.White, 0.14), AccentPressed = Mix(accD, Color.Black, 0.08),
                OnAccent = Hex(0x102235), Sel = Hex(0x304D67), SelText = Color.White,
                Disabled = Hex(0xA0AAB7), Alt = Hex(0x2D333A)
            };
        }

    }
}
