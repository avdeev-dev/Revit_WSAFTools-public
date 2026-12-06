using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VKiPT.Utilities
{
    /// <summary>Цвета Fluent (Windows 11) для светлой и тёмной темы.</summary>
    public sealed class FluentPalette
    {
        public bool Dark;
        public Color Bg, Card, Border, Text, Text2, Ctl, CtlHover, CtlPressed, CtlBorder,
                     Accent, AccentHover, AccentPressed, OnAccent, Sel, SelText, Disabled, Alt;
    }

    /// <summary>
    /// Оформление окон в стиле Fluent Design поверх WinForms — без сторонних библиотек
    /// (нет конфликтов DLL с другими плагинами, работает горячая перезагрузка ядра).
    /// Тема берётся из Revit, акцент общий для всех интерфейсов VKiPT.
    /// Вызов: FluentTheme.Apply(form) в конце конструктора окна.
    /// </summary>
    public static class FluentTheme
    {
        public static FluentPalette Current { get; private set; } = Make(false);

        class BtnState { public bool Hover, Down; public int Role; public FluentPalette Palette; }   // 0 — обычная, 1 — главная, 2 — образец цвета
        static readonly ConditionalWeakTable<Button, BtnState> Btn = new ConditionalWeakTable<Button, BtnState>();
        static readonly ConditionalWeakTable<Form, FluentPalette> Forms = new ConditionalWeakTable<Form, FluentPalette>();
        static readonly ConditionalWeakTable<GroupBox, FluentPalette> Groups = new ConditionalWeakTable<GroupBox, FluentPalette>();
        static readonly Font Semibold = new Font("Segoe UI Semibold", 9f);
        static readonly string[] PrimaryTexts = { "Применить", "Проверить", "Пронумеровать", "Заполнить", "Выполнить", "ОК" };

        // ------------------------------------------------------------ палитра

        public static bool RevitDark()
        {
            try { return Autodesk.Revit.UI.UIThemeManager.CurrentTheme == Autodesk.Revit.UI.UITheme.Dark; }
            catch { return false; }
        }

        static Color Mix(Color a, Color b, double t) => Color.FromArgb(
            (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        static Color Hex(int rgb) => Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);

        /// <summary>
        /// Палитра окон. Тёмная — сине-графитовая (не серо-чёрная), светлая — холодный светлый фон и белые карточки;
        /// акцент — фиксированный синий (не зависит от цвета Windows, который может быть серым). Та же гамма — у окон задач и панелей.
        /// </summary>
        public static FluentPalette Make(bool dark)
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

        // ------------------------------------------------------------ применение

        public static void Apply(Form f) => Apply(f, true);

        internal static void Apply(Form f, bool adaptLayout)
        {
            if (f == null || f.IsDisposed || Forms.TryGetValue(f, out _)) return;
            var p = Make(RevitDark());
            Forms.Add(f, p);
            Current = p;
            f.BackColor = p.Bg;
            f.ForeColor = p.Text;
            Walk(f, f, p);
            f.HandleCreated += (s, e) => Window(f, p);
            f.Shown += (s,e) => Window(f,p);
            f.Activated += (s,e) => Window(f,p);
            if (f.IsHandleCreated) Window(f, p);
            if (adaptLayout) WindowLayout.Attach(f);   // растягиваемое окно по центру окна Revit
            UiFit.Attach(f);          // страховка вёрстки: не перекрывать соседей, длинный текст — с многоточием и подсказкой
        }

        // Each open window keeps its own palette, including when another window is opened.
        internal static FluentPalette For(Form f) => f != null && Forms.TryGetValue(f, out var p) ? p : Current;

        static int Pixels(Control c, int value) => Math.Max(1, (int)Math.Round(value * c.DeviceDpi / 96.0));

        static void Walk(Control parent, Form f, FluentPalette p)
        {
            foreach (Control c in parent.Controls)
            {
                Style(c, f, p);
                // Do not restyle internal native editor/scrollbar children of compound controls.
                if (!(c is DataGridView || c is ComboBox || c is NumericUpDown || c is TextBoxBase))
                    Walk(c, f, p);
            }
        }

        static void Style(Control c, Form f, FluentPalette p)
        {
            switch (c)
            {
                case GroupBox g:
                    g.BackColor = p.Card;
                    g.ForeColor = p.Text;
                    Groups.Add(g, p);
                    g.Paint += PaintCard;
                    g.Resize += (o, e) => g.Invalidate();
                    break;
                case TabControl t: StyleTabs(t, p); break;
                case TreeView tv:
                    tv.BackColor=p.Card;tv.ForeColor=p.Text;tv.BorderStyle=BorderStyle.FixedSingle;
                    tv.LineColor=p.Border;DarkScroll(tv,p);
                    break;
                case ListView lv:
                    lv.BackColor=p.Card;lv.ForeColor=p.Text;lv.BorderStyle=BorderStyle.FixedSingle;
                    DarkScroll(lv,p);
                    break;
                case Panel panel:
                    if(panel.BackColor==SystemColors.Control||panel.BackColor==SystemColors.Window)panel.BackColor=p.Bg;
                    panel.ForeColor=p.Text;
                    break;
                case DataGridView d: StyleGrid(d, p); break;
                case Button b: StyleButton(b, f, p); break;
                case TextBox tb:
                    tb.BorderStyle = BorderStyle.FixedSingle;
                    tb.BackColor = p.Ctl; tb.ForeColor = p.Text;
                    DarkScroll(tb, p);
                    break;
                case ComboBox cb:
                    cb.FlatStyle = FlatStyle.Flat;
                    cb.BackColor = p.Ctl; cb.ForeColor = p.Text;
                    DarkScroll(cb,p);
                    break;
                case NumericUpDown n:
                    n.BorderStyle = BorderStyle.FixedSingle;
                    n.BackColor = p.Ctl; n.ForeColor = p.Text;
                    break;
                case ListBox lb:   // в т.ч. CheckedListBox
                    lb.BorderStyle = BorderStyle.FixedSingle;
                    lb.BackColor = p.Ctl; lb.ForeColor = p.Text;
                    DarkScroll(lb, p);
                    break;
                case ProgressBar pb: StyleProgress(pb, p); break;
                case TrackBar tr: tr.BackColor = tr.Parent?.BackColor ?? p.Card; break;
                case CheckBox _:
                case RadioButton _:
                    c.ForeColor = p.Text;
                    break;
                case Label l:
                    if (l.BorderStyle == BorderStyle.Fixed3D && l.Height <= 4)   // разделитель
                    {
                        l.BorderStyle = BorderStyle.None; l.Height = 1; l.BackColor = p.Border;
                    }
                    else if (IsGray(l.ForeColor)) l.ForeColor = p.Text2;
                    else if (l.ForeColor.ToArgb() == SystemColors.ControlText.ToArgb() || l.ForeColor.ToArgb() == f.ForeColor.ToArgb()) l.ForeColor = p.Text;
                    break;
            }
        }

        static bool IsGray(Color c) =>
            c.ToArgb() == SystemColors.GrayText.ToArgb() || c.ToArgb() == Color.Gray.ToArgb() || c.ToArgb() == Color.DimGray.ToArgb();

        // ------------------------------------------------------------ карточки (GroupBox)

        static void PaintCard(object sender, PaintEventArgs e)
        {
            var g = (GroupBox)sender;
            if (g.Width <= 2 || g.Height <= 2 || !Groups.TryGetValue(g, out var p)) return;
            var gr = e.Graphics;
            gr.SmoothingMode = SmoothingMode.AntiAlias;
            gr.Clear(g.Parent?.BackColor ?? p.Bg);
            using (var path = Round(new Rectangle(0, 0, g.Width - 1, g.Height - 1), Pixels(g, 8)))
            using (var br = new SolidBrush(p.Card))
            using (var pen = new Pen(p.Border))
            {
                gr.FillPath(br, path);
                gr.DrawPath(pen, path);
            }
            int inset = Pixels(g, 10);
            var titleBounds = new Rectangle(inset, Pixels(g, 2), Math.Max(1, g.ClientSize.Width - 2 * inset), Math.Max(1, Math.Min(g.ClientSize.Height, Semibold.Height + Pixels(g, 2))));
            TextRenderer.DrawText(gr, g.Text, Semibold, titleBounds, p.Text, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }

        // ------------------------------------------------------------ кнопки

        static void StyleButton(Button b, Form f, FluentPalette p)
        {
            int role = !b.UseVisualStyleBackColor && b.BackColor.ToArgb() != SystemColors.Control.ToArgb() ? 2
                     : f.AcceptButton == b || (b.Parent == f && b.Top > f.ClientSize.Height - 70 && Array.IndexOf(PrimaryTexts, b.Text) >= 0) ? 1
                     : 0;
            // Leave image buttons and multiline controls to their native painter.
            if (b.Image != null || b.ImageList != null || b.BackgroundImage != null || b.Text.Contains("\n") || b.AutoSize)
            {
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderColor = p.CtlBorder;
                if (role != 2) { b.BackColor = p.Ctl; b.ForeColor = p.Text; }
                return;
            }
            Btn.Add(b, new BtnState { Role = role, Palette = p });
            if (role != 2) b.BackColor = b.Parent?.BackColor ?? p.Bg;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = b.FlatAppearance.MouseDownBackColor = b.Parent?.BackColor ?? p.Bg;
            b.Cursor = Cursors.Hand;
            b.MouseEnter += (s, e) => { State(b).Hover = true; b.Invalidate(); };
            b.MouseLeave += (s, e) => { var st = State(b); st.Hover = st.Down = false; b.Invalidate(); };
            b.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) State(b).Down = true; b.Invalidate(); };
            b.MouseUp += (s, e) => { State(b).Down = false; b.Invalidate(); };
            b.MouseCaptureChanged += (s, e) => { if (!b.Capture) State(b).Down = false; b.Invalidate(); };
            b.GotFocus += (s, e) => b.Invalidate();
            b.LostFocus += (s, e) => b.Invalidate();
            b.EnabledChanged += (s, e) => b.Invalidate();
            b.TextChanged += (s, e) => b.Invalidate();
            b.Paint += PaintButton;
            b.Resize += (s, e) => b.Invalidate();
        }

        static BtnState State(Button b) => Btn.TryGetValue(b, out var s) ? s : new BtnState();

        static void PaintButton(object sender, PaintEventArgs e)
        {
            var b = (Button)sender;
            if (b.Width <= 2 || b.Height <= 2 || !Btn.TryGetValue(b, out var st)) return;
            var p = st.Palette;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(b.Parent?.BackColor ?? p.Bg);

            Color fill, border, text;
            if (st.Role == 1)
            {
                fill = !b.Enabled ? Mix(p.Accent, p.Bg, 0.6) : st.Down ? p.AccentPressed : st.Hover ? p.AccentHover : p.Accent;
                border = fill;
                text = b.Enabled ? p.OnAccent : Mix(p.OnAccent, fill, 0.5);
            }
            else if (st.Role == 2)
            {
                fill = st.Down ? Mix(b.BackColor, Color.Black, 0.15) : st.Hover ? Mix(b.BackColor, Color.White, 0.12) : b.BackColor;
                border = p.CtlBorder;
                text = b.ForeColor;
            }
            else
            {
                fill = st.Down ? p.CtlPressed : st.Hover && b.Enabled ? p.CtlHover : p.Ctl;
                border = p.CtlBorder;
                text = b.Enabled ? p.Text : p.Disabled;
            }

            var r = new Rectangle(0, 0, b.Width - 1, b.Height - 1);
            using (var path = Round(r, Pixels(b, 7)))
            using (var br = new SolidBrush(fill))
            using (var pen = new Pen(border))
            {
                g.FillPath(br, path);
                g.DrawPath(pen, path);
            }
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            Rectangle tr = r;
            if (b.TextAlign == ContentAlignment.MiddleLeft) { flags |= TextFormatFlags.Left; tr.Inflate(-Math.Min(Pixels(b, 8), Math.Max(0, (tr.Width - 1) / 2)), 0); }
            else flags |= TextFormatFlags.HorizontalCenter;
            if (b.UseMnemonic) flags &= ~TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(g, b.Text, b.Font, tr, text, flags);
            if (b.Focused && b.Enabled && r.Width > 8 && r.Height > 8)
            {
                r.Inflate(-3, -3);
                ControlPaint.DrawFocusRectangle(g, r, text, fill);
            }
        }

        // ------------------------------------------------------------ таблицы

        static void StyleGrid(DataGridView d, FluentPalette p)
        {
            d.EnableHeadersVisualStyles = false;
            d.BackgroundColor = p.Card;
            d.BorderStyle = BorderStyle.None;
            d.GridColor = p.Border;
            d.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            d.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            // Keep each grid's header and row sizing rules; custom editors may need more room.
            var h = d.ColumnHeadersDefaultCellStyle;
            h.BackColor = p.Card; h.ForeColor = p.Text2; h.Font = Semibold;
            h.SelectionBackColor = p.Card; h.SelectionForeColor = p.Text2;
            // Keep original padding: compact checkbox and icon columns can be only a few pixels wide.
            var c = d.DefaultCellStyle;
            c.BackColor = p.Card; c.ForeColor = p.Text;
            c.SelectionBackColor = p.Sel; c.SelectionForeColor = p.SelText;
            // Keep each grid’s original cell padding and native editor space.
            d.AlternatingRowsDefaultCellStyle.BackColor = p.Alt;
            d.AlternatingRowsDefaultCellStyle.SelectionBackColor = p.Sel;
            foreach (DataGridViewColumn col in d.Columns)
                if (col is DataGridViewComboBoxColumn cc) cc.FlatStyle = FlatStyle.Flat;
            if (p.Dark)
            {
                void Scrolls() { foreach (Control sb in d.Controls) if (sb is ScrollBar) DarkScroll(sb, p); }
                if (d.IsHandleCreated) Scrolls(); else d.HandleCreated += (s, e) => Scrolls();
            }
        }

        // ------------------------------------------------------------ вкладки (Pivot)

        static void StyleTabs(TabControl t, FluentPalette p)
        {
            t.ShowToolTips = UiTips.Enabled;
            t.BackColor=p.Bg;t.ForeColor=p.Text;
            t.Padding=new Point(Pixels(t,12),Pixels(t,5));
            if(t.IsHandleCreated)SetWindowTheme(t.Handle,"","");else t.HandleCreated+=(s,e)=>SetWindowTheme(t.Handle,"","");
            foreach (TabPage tp in t.TabPages)
            {
                if (string.IsNullOrEmpty(tp.ToolTipText)) tp.ToolTipText = tp.Text;
                tp.UseVisualStyleBackColor = false;
                tp.BackColor = p.Card;
                tp.ForeColor = p.Text;
            }
            // Native tab layout and keyboard navigation stay intact. No reflection into Control.SetStyle.
            // Existing owner-drawn tabs keep their own renderer.
            if (t is FluentTabControl || t.DrawMode != TabDrawMode.Normal || t.ImageList != null) return;
            t.DrawMode = TabDrawMode.OwnerDrawFixed;
            t.DrawItem += (sender, e) =>
            {
                if (e.Index < 0 || e.Index >= t.TabCount || e.Bounds.Width <= 2 || e.Bounds.Height <= 2) return;
                var r = e.Bounds;
                bool selected = e.Index == t.SelectedIndex;
                using (var br = new SolidBrush(selected ? p.Card : p.Bg)) e.Graphics.FillRectangle(br, r);
                TextRenderer.DrawText(e.Graphics, t.TabPages[e.Index].Text, selected ? Semibold : t.Font, r,
                    selected ? p.Text : p.Text2, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
                if (selected && r.Height > 5)
                    using (var br = new SolidBrush(p.Accent)) e.Graphics.FillRectangle(br, r.X + 2, r.Bottom - 3, r.Width - 4 > 0 ? r.Width - 4 : 1, 2);
                if ((e.State & DrawItemState.Focus) != 0 && r.Width > 8 && r.Height > 8) e.DrawFocusRectangle();
            };
        }

        // ------------------------------------------------------------ прогресс, прокрутка, окно

        static void StyleProgress(ProgressBar pb, FluentPalette p)
        {
            void Set()
            {
                try
                {
                    SetWindowTheme(pb.Handle, "", "");   // без визуального стиля — тогда цвет задаётся сообщениями
                    SendMessage(pb.Handle, 0x0409, IntPtr.Zero, (IntPtr)ColorTranslator.ToWin32(p.Accent)); // PBM_SETBARCOLOR
                    SendMessage(pb.Handle, 0x2001, IntPtr.Zero, (IntPtr)ColorTranslator.ToWin32(p.Ctl));    // PBM_SETBKCOLOR
                }
                catch { }
            }
            if (pb.IsHandleCreated) Set(); else pb.HandleCreated += (s, e) => Set();
        }

        static void DarkScroll(Control c, FluentPalette p)
        {
            if (!p.Dark) return;
            void Set() { try { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch { } }
            if (c.IsHandleCreated) Set(); else c.HandleCreated += (s, e) => Set();
        }

        /// <summary>Тёмный заголовок, цвет заголовка и скруглённые углы окна (Windows 11; на Windows 10 — частично).</summary>
        static void Window(Form f, FluentPalette p)
        {
            try
            {
                int dark = p.Dark ? 1 : 0;
                DwmSetWindowAttribute(f.Handle, 20, ref dark, 4);                       // DWMWA_USE_IMMERSIVE_DARK_MODE
                int round = 2;
                DwmSetWindowAttribute(f.Handle, 33, ref round, 4);                      // DWMWA_WINDOW_CORNER_PREFERENCE = ROUND
                int caption = ColorTranslator.ToWin32(p.Card);
                DwmSetWindowAttribute(f.Handle, 35, ref caption, 4);                    // DWMWA_CAPTION_COLOR
                int text = ColorTranslator.ToWin32(p.Text);
                DwmSetWindowAttribute(f.Handle, 36, ref text, 4);
                int border=ColorTranslator.ToWin32(p.Border);
                DwmSetWindowAttribute(f.Handle,34,ref border,4);                       // DWMWA_TEXT_COLOR
            }
            catch { }
        }

        public static GraphicsPath Round(Rectangle r, int radius)
        {
            var path = new GraphicsPath();
            if (r.Width <= 0 || r.Height <= 0) return path;
            int d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
    }
}
