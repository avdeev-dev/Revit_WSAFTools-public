using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace VKiPT.Utilities
{
    /// <summary>Тёмная / светлая тема окон задач: по теме Revit (или по теме Windows, если тема Revit неизвестна).</summary>
    internal static class TkSkin
    {
        public static bool Dark;
        public static Color Bg, Card, Ctl, Border, Text, Text2, Accent, OnAccent, Sel, Alt, Red, Green;

        static Color C(int rgb) => Color.FromArgb((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);

        public static bool WindowsDark()
        {
            try { return Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1)) == 0; }
            catch { return false; }
        }

        public static void Init(bool? dark)
        {
            Dark = dark ?? WindowsDark();
            var p = FluentTheme.Make(Dark);
            Bg = p.Bg; Card = p.Card; Ctl = p.Ctl; Border = p.CtlBorder; Text = p.Text; Text2 = p.Text2;
            Accent = p.Accent; OnAccent = p.OnAccent; Sel = p.Sel; Alt = p.Alt;
            Red = Dark ? C(0xFF8A80) : C(0xB02420); Green = Dark ? C(0x71D79D) : C(0x167344);
        }

        /// <summary>Применить тему к форме и всем её элементам (можно вызывать повторно).</summary>
        public static void Apply(Control c)
        {
            switch (c)
            {
                case Form f:
                    f.BackColor = Bg; f.ForeColor = Text;
                    TitleBar(f);
                    UiFit.Attach(f);
                    break;
                case Button b:
                    b.FlatStyle = FlatStyle.Flat;
                    b.FlatAppearance.BorderSize = 1;
                    bool primary = (b.Tag as string) == "primary";
                    b.BackColor = primary ? Accent : Ctl;
                    b.ForeColor = primary ? OnAccent : Text;
                    b.FlatAppearance.BorderColor = primary ? Accent : Border;
                    b.FlatAppearance.MouseOverBackColor = primary ? Accent : Sel;
                    b.UseVisualStyleBackColor = false;
                    break;
                case TextBox t:
                    t.BorderStyle = BorderStyle.FixedSingle; t.BackColor = Ctl; t.ForeColor = Text;
                    break;
                case ComboBox cb:
                    cb.FlatStyle = FlatStyle.Flat; cb.BackColor = Ctl; cb.ForeColor = Text;
                    break;
                case ListBox lb:   // в т.ч. CheckedListBox
                    lb.BorderStyle = BorderStyle.FixedSingle; lb.BackColor = Ctl; lb.ForeColor = Text;
                    break;
                case DataGridView g:
                    Grid(g);
                    break;
                case Label l:
                    l.ForeColor = (l.Tag as string) == "dim" ? Text2 : Text;
                    break;
                case CheckBox _:
                case RadioButton _:
                    c.ForeColor = Text;
                    break;
                case Panel _:                // в т.ч. FlowLayoutPanel
                    c.BackColor = Bg; c.ForeColor = Text;
                    break;
            }
            foreach (Control child in c.Controls) Apply(child);
        }

        static void Grid(DataGridView d)
        {
            d.EnableHeadersVisualStyles = false;
            d.BackgroundColor = Card; d.BorderStyle = BorderStyle.None; d.GridColor = Border;
            d.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            d.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            var h = d.ColumnHeadersDefaultCellStyle;
            h.BackColor = Card; h.ForeColor = Text2; h.SelectionBackColor = Card; h.SelectionForeColor = Text2;
            var c = d.DefaultCellStyle;
            c.BackColor = Card; c.ForeColor = Text; c.SelectionBackColor = Sel; c.SelectionForeColor = Text;
            d.AlternatingRowsDefaultCellStyle.BackColor = Alt;
            d.AlternatingRowsDefaultCellStyle.SelectionBackColor = Sel;
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Form, object> CaptionHook = new System.Runtime.CompilerServices.ConditionalWeakTable<Form, object>();

        static void TitleBar(Form f)
        {
            void Set()
            {
                try
                {
                    if (!f.IsHandleCreated || f.IsDisposed) return;
                    int d = Dark ? 1 : 0;
                    DwmSetWindowAttribute(f.Handle, 20, ref d, 4);
                    int caption = ColorTranslator.ToWin32(Card);
                    int text = ColorTranslator.ToWin32(Text);
                    int border = ColorTranslator.ToWin32(Border);
                    DwmSetWindowAttribute(f.Handle, 35, ref caption, 4);
                    DwmSetWindowAttribute(f.Handle, 36, ref text, 4);
                    DwmSetWindowAttribute(f.Handle, 34, ref border, 4);
                }
                catch { } // Older Windows versions may not support caption colors.
            }
            if (!CaptionHook.TryGetValue(f, out _))
            {
                CaptionHook.Add(f, new object());
                f.HandleCreated += (s, e) => Set();
                f.Shown += (s, e) => Set();
                f.Activated += (s, e) => Set();
            }
            if (f.IsHandleCreated) Set();
        }
    }
}
