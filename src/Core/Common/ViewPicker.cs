using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using DB = Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    /// <summary>Выбор видов с поиском (общий для блоков плагина).</summary>
    public static class ViewPicker
    {
        public static List<DB.View> GraphicViews(DB.Document doc, bool includeTemplates) =>
            new DB.FilteredElementCollector(doc).OfClass(typeof(DB.View)).Cast<DB.View>()
                .Where(v => (includeTemplates || !v.IsTemplate) && v.ViewType != DB.ViewType.ProjectBrowser &&
                            v.ViewType != DB.ViewType.SystemBrowser && v.ViewType != DB.ViewType.Internal &&
                            v.ViewType != DB.ViewType.Undefined && v.ViewType != DB.ViewType.DrawingSheet &&
                            v.ViewType != DB.ViewType.Schedule && Allowed(v))
                .OrderBy(v => v.IsTemplate).ThenBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        static bool Allowed(DB.View v) { try { return v.AreGraphicsOverridesAllowed(); } catch { return false; } }

        /// <returns>true — пользователь нажал ОК (selection обновлён)</returns>
        public static bool Show(IWin32Window owner, Font font, List<DB.View> views, HashSet<long> selection, string title = "Виды")
        {
            using (var f = new Form
            {
                Text = title, Font = font, FormBorderStyle = FormBorderStyle.Sizable, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(540, 560), ShowInTaskbar = false
            })
            {
                var work = new HashSet<long>(selection);
                var search = new TextBox { Left = 8, Top = 8, Width = 524, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
                var list = new CheckedListBox { Left = 8, Top = 36, Width = 524, Height = 474, CheckOnClick = true, IntegralHeight = false,
                                                Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom };
                var shown = new List<DB.View>();
                bool filling = false;
                void Fill()
                {
                    filling = true;
                    list.Items.Clear(); shown.Clear();
                    string q = search.Text.Trim();
                    foreach (var v in views.Where(v => q.Length == 0 || v.Name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0))
                    {
                        shown.Add(v);
                        list.Items.Add((v.IsTemplate ? "[шаблон] " : "") + v.Name + "   — " + v.ViewType, work.Contains(v.Id.Value));
                    }
                    filling = false;
                }
                list.ItemCheck += (o, e) =>
                {
                    if (filling) return;
                    long id = shown[e.Index].Id.Value;
                    if (e.NewValue == CheckState.Checked) work.Add(id); else work.Remove(id);
                };
                search.TextChanged += (o, e) => Fill();
                var all = new Button { Text = "Все видимые", Left = 8, Top = 520, Width = 110, Height = 30, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
                var none = new Button { Text = "Снять", Left = 124, Top = 520, Width = 80, Height = 30, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
                var ok = new Button { Text = "ОК", Left = 356, Top = 520, Width = 84, Height = 30, DialogResult = DialogResult.OK, Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
                var cancel = new Button { Text = "Отмена", Left = 448, Top = 520, Width = 84, Height = 30, DialogResult = DialogResult.Cancel, Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
                all.Click += (o, e) => { for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, true); };
                none.Click += (o, e) => { for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, false); };
                f.Controls.AddRange(new Control[] { search, list, all, none, ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;
                Fill();
                FluentTheme.Apply(f);
                if (f.ShowDialog(owner) != DialogResult.OK) return false;
                selection.Clear();
                selection.UnionWith(work);
                return true;
            }
        }
    }
}
