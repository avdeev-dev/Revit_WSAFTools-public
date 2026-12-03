using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows.Forms;

namespace VKiPT.Utilities
{
    /// <summary>
    /// Окна плагина: растягиваемые (элементы сами привязываются к краям — таблицы и списки растут,
    /// кнопки остаются на местах), открываются по центру окна Revit на его мониторе, без отдельной
    /// кнопки на панели задач, и запоминают свой размер.
    /// </summary>
    public static class WindowLayout
    {
        static string FilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "windows.ini");

        static readonly ConditionalWeakTable<Form, object> Attached = new ConditionalWeakTable<Form, object>();
        static readonly ConditionalWeakTable<Form, object> Compact = new ConditionalWeakTable<Form, object>();

        public static void Attach(Form f)
        {
            if (f == null || f.IsDisposed || Attached.TryGetValue(f, out _)) return;
            Attached.Add(f, new object());
            bool sizable = f.FormBorderStyle == FormBorderStyle.Sizable || f.FormBorderStyle == FormBorderStyle.SizableToolWindow;
            bool grow = HasGrowable(f);

            if (!sizable && grow)
            {
                AutoAnchor(f);                          // привязки — пока размеры исходные
                Size client = f.ClientSize;
                f.FormBorderStyle = FormBorderStyle.Sizable;
                f.MaximizeBox = true;
                f.ClientSize = client;
                f.MinimumSize = f.Size;                 // меньше исходного не сжимается
                sizable = true;
            }

            f.ShowInTaskbar = false;
            f.StartPosition = FormStartPosition.Manual;
            bool remember = sizable && f.GetType() != typeof(Form);
            f.Load += (s, e) => Place(f, remember);
            // Only after the user finishes dragging/resizing, never during Revit's move loop.
            f.ResizeEnd += (s, e) => { if (!f.IsDisposed && !f.Disposing) CrashLog.Safe(() => FitWorkArea(f, Screen.FromRectangle(f.Bounds).WorkingArea), "размер окна"); };
            if (remember) f.FormClosing += (s, e) => { if (!Compact.TryGetValue(f, out _)) Save(f); };
        }

        // ------------------------------------------------------------ привязка к краям

        static bool IsGrowable(Control c) =>
            c is DataGridView || c is ListBox || c is TabControl || (c is TextBox tb && tb.Multiline);

        static bool HasGrowable(Control c) =>
            IsGrowable(c) || c.Controls.Cast<Control>().Any(HasGrowable);

        static bool IsLeafControl(Control c) =>
            c is DataGridView || c is NumericUpDown || c is ComboBox || c is TextBoxBase || c is ListBox ||
            c is ButtonBase || c is TrackBar || c is ProgressBar || c is Label;

        /// <summary>
        /// Привязка элементов к краям — чтобы при растягивании окна таблицы и списки росли, а не оставляли пустые поля,
        /// и чтобы плотные ряды (подпись — поле — кнопки) не разрывались.
        ///  • Элементы с Dock не трогаем (назначение Anchor сбросило бы Dock = Fill у таблиц на вкладках).
        ///  • По вертикали: главный растущий элемент тянется, всё, что ниже него, едет вместе с нижним краем.
        ///  • По горизонтали: тянется широкое и растущее; к правому краю прижимается только то, что стоит отдельно
        ///    (перед ним в ряду большой промежуток — как «ОК / Отмена»); плотный ряд остаётся целым слева.
        /// size — реальный размер контейнера (у невыбранных вкладок собственный размер ещё не настоящий).
        /// </summary>
        static void AutoAnchor(Control parent, Size? size = null)
        {
            // Layout-managed containers already own positioning; do not overwrite their rules.
            if (parent is FlowLayoutPanel || parent is TableLayoutPanel || (parent is ScrollableControl sc && sc.AutoScroll)) return;
            Size ps = size ?? parent.ClientSize;
            if (ps.Width <= 0 || ps.Height <= 0) return;
            var kids = parent.Controls.Cast<Control>().ToList();
            var free = kids.Where(c => c.Dock == DockStyle.None).ToList();
            double Score(Control c) => HasGrowable(c) ? c.Width * c.Height : 0;
            Control flex = free.Where(c => Score(c) > 0).OrderByDescending(Score).FirstOrDefault();

            // ряды: что прижать вправо (слева направо — правый сосед прижатого тоже прижат)
            var toRight = new HashSet<Control>();
            foreach (var row in free.GroupBy(c => (int)Math.Round((c.Top + c.Height / 2.0) / 14.0)))
            {
                Control prev = null;
                foreach (var c in row.OrderBy(x => x.Left))
                {
                    bool wide = c.Width >= ps.Width * 0.5;
                    if (!wide)
                    {
                        int gap = prev == null ? c.Left : c.Left - prev.Right;
                        bool nearRight = c.Right >= ps.Width - 40;
                        if ((prev != null && toRight.Contains(prev)) ||                    // сосед слева уже прижат вправо
                            (gap > 60 && c.Left >= ps.Width * 0.5 && (nearRight || row.Any(k => k.Right >= ps.Width - 40))))
                            toRight.Add(c);
                    }
                    prev = c;
                }
            }

            foreach (var c in kids)
            {
                if (c.Dock == DockStyle.None && c.Anchor == (AnchorStyles.Top | AnchorStyles.Left))
                {
                    AnchorStyles a = AnchorStyles.None;
                    if (flex != null && (c == flex || (Score(c) > 0 && Math.Abs(c.Bottom - flex.Bottom) <= 12 && c.Top < flex.Bottom)))
                        a |= AnchorStyles.Top | AnchorStyles.Bottom;
                    else if (flex != null && c.Top >= flex.Bottom - 4)
                        a |= AnchorStyles.Bottom;
                    else
                        a |= AnchorStyles.Top;

                    bool touchesRight = c.Right >= ps.Width - 24;
                    bool rightNeighbor = free.Any(k => k != c && k.Left >= c.Right - 2 && k.Top < c.Bottom && k.Bottom > c.Top);
                    bool stretchable = c.Width >= ps.Width * 0.5 ||
                                       (touchesRight && c.Width > 120 && (Score(c) > 0 || c is GroupBox || c is Panel));
                    if (stretchable && !rightNeighbor)
                        a |= AnchorStyles.Left | AnchorStyles.Right;
                    else if (toRight.Contains(c))
                        a |= AnchorStyles.Right;
                    else
                        a |= AnchorStyles.Left;
                    c.Anchor = a;
                }

                if (c is TabControl t)
                {
                    // Do not force handle creation while Revit owns the window lifecycle.
                    foreach (TabPage p in t.TabPages) AutoAnchor(p, t.DisplayRectangle.Size);
                }
                else if (c.HasChildren && !IsLeafControl(c))
                    AutoAnchor(c);
            }
        }

        // ------------------------------------------------------------ положение и размер

        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }

        static Rectangle RevitRect(Form f)
        {
            try
            {
                IntPtr h = f.Owner?.Handle ?? Process.GetCurrentProcess().MainWindowHandle;
                if (h != IntPtr.Zero && GetWindowRect(h, out RECT r) && r.Right > r.Left)
                    return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            }
            catch { }
            return Screen.PrimaryScreen.WorkingArea;
        }

        static void Place(Form f, bool remember)
        {
            Rectangle revit = RevitRect(f);
            Rectangle work = Screen.FromRectangle(revit).WorkingArea;
            bool maximized = false;

            if (remember && Load().TryGetValue(Key(f), out var saved))
            {
                f.Size = new Size(Math.Max(f.MinimumSize.Width, Math.Min(work.Width, saved.w)),
                                  Math.Max(f.MinimumSize.Height, Math.Min(work.Height, saved.h)));
                maximized = saved.max;
            }

            FitWorkArea(f, work);
            int x = revit.Left + (revit.Width - f.Width) / 2, y = revit.Top + (revit.Height - f.Height) / 2;
            x = Math.Max(work.Left, Math.Min(x, work.Right - f.Width));
            y = Math.Max(work.Top, Math.Min(y, work.Bottom - f.Height));
            f.Location = new Point(x, y);
            if (maximized) f.WindowState = FormWindowState.Maximized;
        }

        static void FitWorkArea(Form f, Rectangle work)
        {
            if (f.IsDisposed || f.Disposing || f.WindowState != FormWindowState.Normal || work.Width <= 0 || work.Height <= 0) return;
            if (f.Width <= work.Width && f.Height <= work.Height) return;
            // Absolute-position WinForms dialogs only. Do not reparent, change docking,
            // or touch modeless/dockable WPF panels or layout-managed forms.
            if (f.AutoSize || f.Controls.Count == 0 || f.Controls.Cast<Control>().Any(c => c.Dock != DockStyle.None)) return;
            if (!Compact.TryGetValue(f, out _))
            {
                Size original = f.ClientSize;
                f.SuspendLayout();
                try
                {
                    // AutoScroll cannot scroll right/bottom anchored children. Keep the original
                    // canvas positions and sizes; only the visible viewport becomes smaller.
                    foreach (Control c in f.Controls) c.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                    f.MinimumSize = Size.Empty;
                    f.AutoScroll = true;
                    f.AutoScrollMinSize = original;
                    Compact.Add(f, new object());
                }
                finally { f.ResumeLayout(false); }
            }
            f.Size = new Size(Math.Min(f.Width, work.Width), Math.Min(f.Height, work.Height));
            f.Location = new Point(Math.Max(work.Left, Math.Min(f.Left, work.Right - f.Width)),
                                   Math.Max(work.Top, Math.Min(f.Top, work.Bottom - f.Height)));
        }

        static string Key(Form f) => f.GetType().FullName;

        static Dictionary<string, (int w, int h, bool max)> Load()
        {
            var d = new Dictionary<string, (int, int, bool)>();
            try
            {
                if (!File.Exists(FilePath)) return d;
                foreach (var l in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    var p = l.Split('\t');
                    if (p.Length >= 4 && int.TryParse(p[1], out int w) && int.TryParse(p[2], out int h)) d[p[0]] = (w, h, p[3] == "1");
                }
            }
            catch { }
            return d;
        }

        static void Save(Form f)
        {
            try
            {
                var d = Load();
                Size sz = f.WindowState == FormWindowState.Normal ? f.Size : f.RestoreBounds.Size;
                d[Key(f)] = (sz.Width, sz.Height, f.WindowState == FormWindowState.Maximized);
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllLines(FilePath, d.Select(kv => $"{kv.Key}\t{kv.Value.w}\t{kv.Value.h}\t{(kv.Value.max ? 1 : 0)}"), Encoding.UTF8);
            }
            catch { }
        }
    }
}
