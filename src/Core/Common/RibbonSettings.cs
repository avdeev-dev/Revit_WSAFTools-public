using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
// в Revit API есть свои Form, Control и др. — берём классы WinForms явно
using Form = System.Windows.Forms.Form;
using Control = System.Windows.Forms.Control;
using Label = System.Windows.Forms.Label;
using Button = System.Windows.Forms.Button;
using CheckedListBox = System.Windows.Forms.CheckedListBox;
using FormBorderStyle = System.Windows.Forms.FormBorderStyle;
using FormStartPosition = System.Windows.Forms.FormStartPosition;
using DialogResult = System.Windows.Forms.DialogResult;
using CheckBox = System.Windows.Forms.CheckBox;

namespace VKiPT.Utilities
{
    /// <summary>
    /// «Настройка ленты»: какие блоки и какие отдельные функции показывать на вкладке плагина. Применяется сразу
    /// и сохраняется (ribbon_hidden.txt — блоки, ribbon_hidden_items.txt — функции) — загрузчик скрывает их при запуске Revit.
    /// Блок «Настройки» не скрывается.
    /// </summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class RibbonSettingsCommand : IExternalCommand
    {
        const string Tab = "ВКиПТ Утилиты";
        const string SettingsPanel = "Настройки";
        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "ribbon_hidden.txt");

        static string ItemsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "ribbon_hidden_items.txt");

        /// <summary>Служебные пункты, видимостью которых управляет сам плагин (списки задач и папок экспорта).</summary>
        static bool Skip(string name) => !Permissions.ButtonAllowed(name) || name.StartsWith("VKiPT_TaskSlot") || name.StartsWith("VKiPT_ExpFolder") && name != "VKiPT_ExpFolders";

        static string Caption(RibbonItem it)
        {
            string t = (it.ItemText ?? "").Replace("\r", "").Replace("\n", " ").Trim();
            return t.Length > 0 ? t : it.Name;
        }

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            List<Autodesk.Revit.UI.RibbonPanel> panels;
            try { panels = data.Application.GetRibbonPanels(Tab).Where(p => p.Name != SettingsPanel).ToList(); }
            catch (Exception ex) { TaskDialog.Show("Настройка ленты", "Вкладка плагина не найдена: " + ex.Message); return Result.Failed; }

            using (var f = new Form
            {
                Text = "Настройка ленты — " + VersionInfo.Full, Font = new Font("Segoe UI", 9f), FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(520, 640)
            })
            {
                f.Controls.Add(new Label
                {
                    Left = 10, Top = 8, Width = 500, Height = 50, ForeColor = SystemColors.GrayText,
                    Text = "Отмеченное показывается на вкладке «ВКиПТ Утилиты». Снимите галочку с блока, чтобы скрыть его целиком, или с отдельной функции внутри блока."
                });
                var savedPanels = new HashSet<string>(File.Exists(FilePath) ? File.ReadAllLines(FilePath) : new string[0]);
                var savedItems = new HashSet<string>(File.Exists(ItemsPath) ? File.ReadAllLines(ItemsPath) : new string[0]);
                var tree = new System.Windows.Forms.TreeView { Left = 10, Top = 62, Width = 500, Height = 492, CheckBoxes = true, ShowLines = true, HideSelection = false };
                foreach (var p in panels)
                {
                    if (!p.GetItems().Any(x => !Skip(x.Name))) continue;
                    var pn = tree.Nodes.Add(p.Name);
                    pn.Tag = p; pn.Checked = !savedPanels.Contains(p.Name);
                    pn.NodeFont = new Font("Segoe UI", 9f, FontStyle.Bold);
                    foreach (var it in p.GetItems())
                    {
                        if (Skip(it.Name)) continue;
                        var n = pn.Nodes.Add(Caption(it));
                        n.Tag = it; n.Checked = !savedItems.Contains(it.Name);
                        if (it is PulldownButton pd)
                            foreach (var c in pd.GetItems())
                            {
                                if (Skip(c.Name)) continue;
                                var cn = n.Nodes.Add(Caption(c));
                                cn.Tag = c; cn.Checked = !savedItems.Contains(c.Name);
                            }
                    }
                }
                var tips = new CheckBox { Text = "Показывать описание функций и блоков при наведении", Left = 10, Top = 562, Width = 500, Checked = UiTips.Enabled };
                var all = new Button { Text = "Все", Left = 10, Top = 596, Width = 70, Height = 32 };
                var expand = new Button { Text = "Развернуть", Left = 86, Top = 596, Width = 100, Height = 32 };
                var ok = new Button { Text = "Применить", Left = 326, Top = 596, Width = 90, Height = 32, DialogResult = DialogResult.OK };
                var cancel = new Button { Text = "Отмена", Left = 420, Top = 596, Width = 90, Height = 32, DialogResult = DialogResult.Cancel };
                void Each(System.Windows.Forms.TreeNodeCollection nodes, Action<System.Windows.Forms.TreeNode> act)
                {
                    foreach (System.Windows.Forms.TreeNode n in nodes) { act(n); Each(n.Nodes, act); }
                }
                all.Click += (o, e) => Each(tree.Nodes, n => n.Checked = true);
                expand.Click += (o, e) => tree.ExpandAll();
                f.Controls.AddRange(new Control[] { tree, tips, all, expand, ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;
                FluentTheme.Apply(f);
                if (f.ShowDialog(new WindowWrapper(data.Application.MainWindowHandle)) != DialogResult.OK) return Result.Cancelled;

                if (tips.Checked != UiTips.Enabled) UiTips.Set(tips.Checked, data.Application);
                var hiddenPanels = new List<string>();
                var hiddenItems = new List<string>();
                Each(tree.Nodes, n =>
                {
                    if (n.Tag is Autodesk.Revit.UI.RibbonPanel rp)
                    {
                        if (!(AppDomain.CurrentDomain.GetData("VKiPT.Ribbon.Refresh") is Action)) try { rp.Visible = n.Checked; } catch { }
                        if (!n.Checked) hiddenPanels.Add(rp.Name);
                    }
                    else if (n.Tag is RibbonItem ri)
                    {
                        if (!(AppDomain.CurrentDomain.GetData("VKiPT.Ribbon.Refresh") is Action)) try { ri.Visible = n.Checked; } catch { }
                        if (!n.Checked) hiddenItems.Add(ri.Name);
                    }
                });
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    File.WriteAllLines(FilePath, hiddenPanels, Encoding.UTF8);
                    File.WriteAllLines(ItemsPath, hiddenItems, Encoding.UTF8);
                    (AppDomain.CurrentDomain.GetData("VKiPT.Ribbon.Refresh") as Action)?.Invoke();
                }
                catch (Exception ex) { message = ex.Message; }
            }
            return Result.Succeeded;
        }
    }
}
