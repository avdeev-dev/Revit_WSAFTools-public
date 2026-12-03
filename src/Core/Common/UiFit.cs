using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows.Forms;

namespace VKiPT.Utilities
{
    /// <summary>Local, UI-thread-only layout assistance. Never reparent a control or call Revit API.</summary>
    internal static class UiFit
    {
        sealed class State
        {
            public ToolTip Tip;
            public readonly HashSet<Control> Watched = new HashSet<Control>();
            public readonly HashSet<Control> HasTip = new HashSet<Control>();
            public string LastAudit;
        }
        static readonly ConditionalWeakTable<Form, State> Attached = new ConditionalWeakTable<Form, State>();
        static string LocalFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities");

        public static void Attach(Form f)
        {
            if (f == null || f.IsDisposed || Attached.TryGetValue(f, out _)) return;
            var state = new State();
            Attached.Add(f, state);
            f.Load += (s, e) => Refresh(f, state, false);
            f.Shown += (s, e) => Refresh(f, state, true);
            f.ResizeEnd += (s, e) => Refresh(f, state, true);
            f.Disposed += (s, e) =>
            {
                if (state.Tip != null) state.Tip.Dispose();
                state.Watched.Clear(); state.HasTip.Clear();
            };
        }

        static void Refresh(Form f, State state, bool audit)
        {
            if (f.IsDisposed || f.Disposing) return;
            try
            {
                Visit(f, state, audit);
                if (audit) { try { Audit(f, state); } catch { /* Optional local diagnostics must never interrupt the form or send logs. */ } }
            }
            catch (Exception ex) { CrashLog.Write(ex, "вёрстка окна"); }
        }

        static bool Compound(Control c) => c is DataGridView || c is ComboBox || c is NumericUpDown || c is TextBoxBase || c is ListBox;

        static void Visit(Control root, State state, bool trim)
        {
            // Snapshot: some controls recreate native children during layout.
            foreach (Control c in root.Controls.Cast<Control>().ToArray())
            {
                if (c.IsDisposed || c.Disposing) continue;
                if (c is ButtonBase || c is Label || c is GroupBox)
                {
                    if (trim && c.Visible && (c is CheckBox || c is RadioButton)) TrimHitArea((ButtonBase)c);
                    Measure(c, state);
                    if (state.Watched.Add(c))
                    {
                        c.TextChanged += (s, e) => SafeMeasure(c, state);
                        c.SizeChanged += (s, e) => SafeMeasure(c, state);
                        c.FontChanged += (s, e) => SafeMeasure(c, state);
                        c.Disposed += (s, e) => { state.Watched.Remove(c); state.HasTip.Remove(c); };
                    }
                }
                if (c is TabControl tabs && state.Watched.Add(c))
                {
                    tabs.SelectedIndexChanged += (s, e) =>
                    {
                        if (!tabs.IsDisposed && tabs.FindForm() is Form form) Refresh(form, state, true);
                    };
                    c.Disposed += (s, e) => state.Watched.Remove(c);
                }
                if (c.HasChildren && !Compound(c)) Visit(c, state, trim);
            }
        }

        static int Px(Control c, int x) => Math.Max(1, (int)Math.Ceiling(x * c.DeviceDpi / 96.0));

        static void TrimHitArea(ButtonBase b)
        {
            // Only trim a real, empty overlapping tail. Do not change a flow/dock layout,
            // a stretchable field, a multiline label or an intentional right-aligned glyph.
            if (b.AutoSize || b.Dock != DockStyle.None || b.Parent == null || b.Parent is FlowLayoutPanel || b.Parent is TableLayoutPanel ||
                (b.Anchor & AnchorStyles.Right) != 0 || b.Height >= b.Font.Height * 2 + Px(b, 4) || string.IsNullOrEmpty(b.Text)) return;
            ContentAlignment ca = b is CheckBox cb ? cb.CheckAlign : ((RadioButton)b).CheckAlign;
            if (ca != ContentAlignment.MiddleLeft && ca != ContentAlignment.TopLeft && ca != ContentAlignment.BottomLeft) return;
            int need = TextRenderer.MeasureText(b.Text, b.Font).Width + Px(b, 32);
            if (need >= b.Width) return;
            int limit = b.Width;
            foreach (Control other in b.Parent.Controls)
            {
                if (other == b || !other.Visible || other.Left <= b.Left || other.Top >= b.Bottom || other.Bottom <= b.Top) continue;
                if (other.Left < b.Right) limit = Math.Min(limit, other.Left - b.Left - Px(b, 2));
            }
            if (need <= limit && limit < b.Width) b.Width = limit;
        }

        static void SafeMeasure(Control c, State state)
        {
            try { Measure(c, state); } catch { /* Native control can be disposing/recreating its handle. */ }
        }

        static bool TextClipped(Control c)
        {
            if (c.IsDisposed || c.Disposing || c.Width <= 0 || c.Height <= 0 || string.IsNullOrEmpty(c.Text) || c.AutoSize) return false;
            int width = c.ClientSize.Width - c.Padding.Horizontal;
            int height = c.ClientSize.Height - c.Padding.Vertical;
            if (c is CheckBox || c is RadioButton) width -= Px(c, 24);
            else if (c is Button) width -= Px(c, 16);
            else if (c is GroupBox) width -= Px(c, 20);
            if (width <= 0 || height <= 0) return true;
            if (c is GroupBox) return TextRenderer.MeasureText(c.Text, c.Font).Width > width;
            var flags = TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak;
            bool single = c.Height < c.Font.Height * 2 + Px(c, 3) || (c is Button && !c.Text.Contains("\n"));
            if (single) return TextRenderer.MeasureText(c.Text, c.Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width > width || c.Font.Height > height;
            var sz = TextRenderer.MeasureText(c.Text, c.Font, new Size(width, int.MaxValue), flags);
            return sz.Height > height + 2 || sz.Width > width;
        }

        static void Measure(Control c, State state)
        {
            if (c.IsDisposed || c.Disposing || c.Width <= 0 || c.Height <= 0) return;
            bool clipped = TextClipped(c);
            if (clipped)
            {
                if (c is Label l) l.AutoEllipsis = true;
                else if (c is ButtonBase b) b.AutoEllipsis = true;
                if (state.Tip == null) state.Tip = UiTips.New();
                if (state.Tip.GetToolTip(c) != c.Text) state.Tip.SetToolTip(c, c.Text);
                state.HasTip.Add(c);
            }
            else if (state.HasTip.Remove(c) && state.Tip != null) state.Tip.SetToolTip(c, null);
        }

        // Explicit developer opt-in only. No model names, control text, users, paths or network writes.
        static void Audit(Form form, State state)
        {
            if (!File.Exists(Path.Combine(LocalFolder, "layout-audit.enabled"))) return;
            var findings = new List<string>();
            Inspect(form, "root", findings);
            string header = form.GetType().FullName + " dpi=" + form.DeviceDpi + " client=" + form.ClientSize.Width + "x" + form.ClientSize.Height;
            string result = header + " candidates=" + findings.Count + "\r\n" + string.Join("\r\n", findings.Take(100));
            if (result == state.LastAudit) return;
            state.LastAudit = result;
            string path = Path.Combine(LocalFolder, "layout-audit.log");
            if (File.Exists(path) && new FileInfo(path).Length > 1024 * 1024) File.Delete(path);
            File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + result + "\r\n\r\n", Encoding.UTF8);
        }

        static void Inspect(Control root, string key, List<string> output)
        {
            var children = root.Controls.Cast<Control>().Where(c => c.Visible && !c.IsDisposed && c.Width > 0 && c.Height > 0).ToArray();
            bool scroll = root is ScrollableControl sc && sc.AutoScroll;
            for (int i = 0; i < children.Length; i++)
            {
                var c = children[i]; string id = key + "/" + c.GetType().Name + "[" + root.Controls.IndexOf(c) + "]";
                if ((c is ButtonBase || c is Label || c is GroupBox) && TextClipped(c)) output.Add("TEXT " + id + " " + c.Width + "x" + c.Height);
                if (!scroll && c.Dock == DockStyle.None && !root.ClientRectangle.Contains(c.Bounds)) output.Add("BOUNDS " + id + " " + c.Bounds);
                if (c is ButtonBase || c is TextBoxBase || c is ComboBox || c is NumericUpDown || c is Label)
                    for (int j = i + 1; j < children.Length; j++)
                    {
                        var d = children[j];
                        if (!(d is ButtonBase || d is TextBoxBase || d is ComboBox || d is NumericUpDown || d is Label)) continue;
                        var overlap = Rectangle.Intersect(c.Bounds, d.Bounds);
                        if (overlap.Width > 3 && overlap.Height > 3) output.Add("OVERLAP " + id + " / " + d.GetType().Name + "[" + root.Controls.IndexOf(d) + "] " + overlap.Size);
                    }
                if (c.HasChildren && !Compound(c)) Inspect(c, id, output);
            }
        }
    }
}
