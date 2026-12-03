using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using Form = System.Windows.Forms.Form;
using Label = System.Windows.Forms.Label;
using Button = System.Windows.Forms.Button;
using CheckBox = System.Windows.Forms.CheckBox;
using ComboBox = System.Windows.Forms.ComboBox;
using Control = System.Windows.Forms.Control;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

namespace VKiPT.Utilities
{
    /// <summary>Переключатель «Мультипостроение» (как «Наследовать отметку»): включить — выбрать пучок; повторно — выключить.</summary>
    [Transaction(TransactionMode.Manual)]
    public class MultiBuildToggleCommand : IExternalCommand
    {
        class PipeFilter : ISelectionFilter
        {
            public bool AllowElement(Element e) => e is Pipe;
            public bool AllowReference(Reference r, XYZ p) => false;
        }

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "Мультипостроение";
            var app = data.Application;
            var uidoc = app.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument) return Result.Cancelled;
            try
            {
                if (MultiBuild.Active) { MultiBuild.Stop(app); return Result.Succeeded; }

                var ids = uidoc.Selection.GetElementIds().Where(id => doc.GetElement(id) is Pipe).ToList();
                if (ids.Count < 2)
                    try { ids = uidoc.Selection.PickObjects(ObjectType.Element, new PipeFilter(), "Выберите трубы пучка и нажмите «Готово»").Select(r => r.ElementId).ToList(); }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
                string err = MultiBuild.Start(app, doc, ids);
                if (err != null) { TaskDialog.Show(title, err); return Result.Cancelled; }

                var o = MultiBuildOptions.Load();
                if (!o.HideHint)
                {
                    var td = new TaskDialog(title)
                    {
                        MainInstruction = $"Мультипостроение включено: труб в пучке — {MultiBuild.BundleCount}",
                        MainContent = "Начертите продолжение любой трубы пучка — остальные построятся сами: параллельно, с теми же расстояниями между осями, " +
                                      (o.KeepDz ? "с сохранением разницы отметок." : "на отметке нового участка.") +
                                      "\nСледующий участок продолжает пучок. Чтобы выключить — нажмите кнопку ещё раз.",
                        VerificationText = "Больше не показывать",
                        CommonButtons = TaskDialogCommonButtons.Ok
                    };
                    td.Show();
                    if (td.WasVerificationChecked()) { o.HideHint = true; o.Save(); }
                }
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show(title + " — ошибка", ex.ToString());
                return Result.Failed;
            }
        }
    }

    /// <summary>Настройки мультипостроения.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class MultiBuildSettingsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var o = MultiBuildOptions.Load();
            using (var f = new Form
            {
                Text = "Мультипостроение — настройки", Font = new Font("Segoe UI", 9f), FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(520, 236)
            })
            {
                FormHandle.Ensure(f);
                f.Controls.Add(new Label { Text = "Отметка достраиваемых труб:", Left = 10, Top = 15, Width = 190 });
                var cmb = new ComboBox { Left = 204, Top = 12, Width = 306, DropDownStyle = ComboBoxStyle.DropDownList };
                cmb.Items.AddRange(new object[] { "как у нового участка (все на одной отметке)", "сохранять разницу отметок в пучке" });
                cmb.SelectedIndex = o.KeepDz ? 1 : 0;
                var cbCon = new CheckBox { Text = "Подключать новые трубы к прежним (отвод; при смене отметки — вертикальный участок)", Left = 10, Top = 46, Width = 500, Checked = o.Connect };
                f.Controls.Add(new Label { Text = "Искать начало нового участка у конца трубы пучка не дальше, мм:", Left = 10, Top = 81, Width = 400 });
                var num = new NumericUpDown { Left = 414, Top = 78, Width = 96, Minimum = 50, Maximum = 5000, Increment = 50, Value = (decimal)Math.Max(50, Math.Min(5000, o.SearchMm)) };
                var cbHint = new CheckBox { Text = "Показывать подсказку при включении", Left = 10, Top = 110, Width = 500, Checked = !o.HideHint };
                f.Controls.Add(new Label
                {
                    Text = "Включите кнопкой «Мультипостроение», выберите пучок параллельных труб и чертите продолжение любой из них. " +
                           "Достраиваются горизонтальные участки; после каждого участка пучок переносится на новые трубы. " +
                           "Журнал последнего построения: %AppData%\\VKiPT_Utilities\\multibuild_log.txt.",
                    Left = 10, Top = 140, Width = 500, Height = 50, ForeColor = SystemColors.GrayText
                });
                var ok = new Button { Text = "Сохранить", Left = 326, Top = 196, Width = 90, Height = 30, DialogResult = DialogResult.OK };
                var cancel = new Button { Text = "Отмена", Left = 420, Top = 196, Width = 90, Height = 30, DialogResult = DialogResult.Cancel };
                f.Controls.AddRange(new Control[] { cmb, cbCon, num, cbHint, ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;
                FluentTheme.Apply(f);
                if (f.ShowDialog(new WindowWrapper(data.Application.MainWindowHandle)) != DialogResult.OK) return Result.Cancelled;
                o.KeepDz = cmb.SelectedIndex == 1; o.Connect = cbCon.Checked; o.SearchMm = (double)num.Value; o.HideHint = !cbHint.Checked;
                o.Save();
            }
            return Result.Succeeded;
        }
    }
}
