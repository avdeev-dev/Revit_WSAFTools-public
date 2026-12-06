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
using Form = System.Windows.Forms.Form;
using Label = System.Windows.Forms.Label;
using Button = System.Windows.Forms.Button;
using Control = System.Windows.Forms.Control;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using TreeView = System.Windows.Forms.TreeView;
using TreeNode = System.Windows.Forms.TreeNode;
using TreeViewAction = System.Windows.Forms.TreeViewAction;

namespace VKiPT.Utilities
{
    /// <summary>«Панель быстрого доступа»: отметить любые функции плагина — они появятся на панели быстрого доступа Revit.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class QatSettingsCommand : IExternalCommand
    {
        const string Tab = "ВКиПТ Утилиты";
        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "qat_functions.txt");

        /// <summary>Служебные пункты и кнопки-списки (сами по себе ничего не выполняют).</summary>
        static bool Skip(RibbonItem it) =>
            !Permissions.ButtonAllowed(it.Name) || it is PulldownButton || it is Autodesk.Revit.UI.ComboBox || it.Name.StartsWith("VKiPT_TaskSlot") || it.Name.StartsWith("VKiPT_ExpFolder");

        static string Caption(RibbonItem it)
        {
            string t = (it.ItemText ?? "").Replace("\r", "").Replace("\n", " ").Trim();
            return t.Length > 0 ? t : it.Name;
        }

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            try
            {
                var current = new HashSet<string>(File.Exists(FilePath) ? File.ReadAllLines(FilePath, Encoding.UTF8) : new string[0]);
                using (var f = new Form
                {
                    Text = "Панель быстрого доступа — " + VersionInfo.Full, Font = new Font("Segoe UI", 9f), FormBorderStyle = FormBorderStyle.FixedDialog,
                    MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(500, 600)
                })
                {
                    FormHandle.Ensure(f);
                    f.Controls.Add(new Label
                    {
                        Text = "Отмеченные функции появятся на панели быстрого доступа Revit — со своими значками, в том числе пункты кнопок-списков. " +
                               "Порядок — как в списке.", Left = 10, Top = 8, Width = 480, Height = 48, ForeColor = SystemColors.GrayText
                    });
                    var tree = new TreeView { Left = 10, Top = 58, Width = 480, Height = 488, CheckBoxes = true, ShowLines = true, HideSelection = false };
                    var order = new List<string>();
                    foreach (var p in data.Application.GetRibbonPanels(Tab))
                    {
                        var pn = tree.Nodes.Add(p.Name);
                        pn.NodeFont = new Font("Segoe UI", 9f, FontStyle.Bold);
                        foreach (var it in p.GetItems())
                        {
                            var kids = it is PulldownButton pd ? pd.GetItems().Cast<RibbonItem>().ToList() : new List<RibbonItem> { it };
                            foreach (var k in kids)
                            {
                                if (Skip(k)) continue;
                                string cap = it is PulldownButton && !(it is SplitButton) ? Caption(it) + " → " + Caption(k) : Caption(k);
                                var n = pn.Nodes.Add(cap);
                                n.Tag = k.Name; n.Checked = current.Contains(k.Name);
                                order.Add(k.Name);
                            }
                        }
                        if (pn.Nodes.Count == 0) pn.Remove();
                        else if (pn.Nodes.Cast<TreeNode>().Any(x => x.Checked)) pn.Expand();
                    }
                    tree.AfterCheck += (s, e) =>
                    {
                        if (e.Action == TreeViewAction.Unknown || e.Node.Tag != null) return;
                        foreach (TreeNode c in e.Node.Nodes) c.Checked = e.Node.Checked;     // блок — отметить все его функции
                    };
                    var clear = new Button { Text = "Снять все", Left = 10, Top = 556, Width = 100, Height = 32 };
                    clear.Click += (s, e) => { foreach (TreeNode p in tree.Nodes) { p.Checked = false; foreach (TreeNode c in p.Nodes) c.Checked = false; } };
                    var ok = new Button { Text = "Применить", Left = 306, Top = 556, Width = 90, Height = 32, DialogResult = DialogResult.OK };
                    var cancel = new Button { Text = "Отмена", Left = 400, Top = 556, Width = 90, Height = 32, DialogResult = DialogResult.Cancel };
                    f.Controls.AddRange(new Control[] { tree, clear, ok, cancel });
                    f.AcceptButton = ok; f.CancelButton = cancel;
                    FluentTheme.Apply(f);
                    if (f.ShowDialog(new WindowWrapper(data.Application.MainWindowHandle)) != DialogResult.OK) return Result.Cancelled;

                    var chosen = new List<string>();
                    foreach (TreeNode p in tree.Nodes) foreach (TreeNode c in p.Nodes) if (c.Checked && c.Tag is string nm) chosen.Add(nm);
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    File.WriteAllLines(FilePath, chosen, Encoding.UTF8);
                    if (AppDomain.CurrentDomain.GetData("VKiPT.QatFunctions") is Action<string[]> apply) apply(chosen.ToArray());
                    else TaskDialog.Show("Панель быстрого доступа", "Выбор сохранён — кнопки появятся после перезапуска Revit.");
                }
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show("Панель быстрого доступа — ошибка", ex.ToString());
                return Result.Failed;
            }
        }
    }
}
