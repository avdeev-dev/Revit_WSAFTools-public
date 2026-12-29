using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace VKiPT.Utilities
{
    /// <summary>Цвета закрепляемых панелей под тему Revit.</summary>
    internal sealed class PanePalette
    {
        public Brush Bg, Ctl, CtlHover, Border, Text, Text2, Accent, AccentText, Red;

        public Brush Sel, SelText, Card;

        internal static SolidColorBrush BrushOf(System.Drawing.Color color)
        {
            var b = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
            b.Freeze();
            return b;
        }

        internal TextBox SearchBox(string tip)
        {
            var box=new TextBox{ToolTip=tip,MinHeight=27,
                VerticalContentAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Stretch};
            StripFluentStyle.StyleSearch(box,Ctl,Text,Border,Accent);
            box.Padding=new Thickness(7,3,7,3);box.SelectionBrush=Sel;box.SelectionTextBrush=SelText;
            return box;
        }

        public static PanePalette Make(bool dark)
        {
            var p = FluentTheme.Make(dark);
            return new PanePalette { Bg = BrushOf(p.Bg), Card = BrushOf(p.Card), Ctl = BrushOf(p.Ctl),
                CtlHover = BrushOf(p.CtlHover), Border = BrushOf(p.CtlBorder), Text = BrushOf(p.Text),
                Text2 = BrushOf(p.Text2), Accent = BrushOf(p.Accent), AccentText = BrushOf(p.OnAccent),
                Sel = BrushOf(p.Sel), SelText = BrushOf(p.SelText), Red = BrushOf(dark ? System.Drawing.Color.FromArgb(255, 138, 128) : System.Drawing.Color.FromArgb(176, 36, 32)) };
        }
    }

    /// <summary>
    /// Плоская кнопка панели: рамка с текстом, подсветка при наведении, «активное» состояние для вкладок и переключателей.
    /// Без шаблонов и стилей WPF — те же правила устойчивости, что у всего содержимого закрепляемых панелей.
    /// </summary>
    internal sealed class PaneButton : Border
    {
        readonly PanePalette _p;
        readonly TextBlock _t;
        bool _active, _hover;
        public event Action Click;

        public PaneButton(string text, PanePalette p, string tip = null)
        {
            _p = p;
            _t = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            Child = _t;
            CornerRadius = new CornerRadius(6);
            BorderThickness = new Thickness(1);
            Padding = new Thickness(10, 3, 10, 3);
            Margin = new Thickness(0, 0, 4, 4);
            Cursor = Cursors.Hand;
            if (tip != null) ToolTip = tip;
            MouseEnter += (s, e) => { _hover = true; Paint(); };
            MouseLeave += (s, e) => { _hover = false; Paint(); };
            // Срабатывание — по НАЖАТИЮ мыши: в откреплённой панели Revit перехватывает отпускание кнопки (следит за перетаскиванием
            // окна), и щелчок по «отпусканию» терялся. Событие помечается обработанным — дальше (к Revit) оно не уходит.
            PreviewMouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                try { Click?.Invoke(); } catch (Exception ex) { CrashLog.Write(ex, "панель: кнопка «" + _t.Text + "»"); }
            };
            Paint();
        }

        internal void CompactText(){_t.TextTrimming=TextTrimming.CharacterEllipsis;_t.TextWrapping=TextWrapping.NoWrap;}

        public bool Active
        {
            get => _active;
            set { _active = value; Paint(); }
        }

        public string Text
        {
            get => _t.Text;
            set => _t.Text = value;
        }

        void Paint()
        {
            Background = _active ? _p.Accent : _hover ? _p.CtlHover : _p.Ctl;
            BorderBrush = _active ? _p.Accent : _p.Border;
            _t.Foreground = _active ? _p.AccentText : _p.Text;
            _t.FontWeight = _active ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }
}
