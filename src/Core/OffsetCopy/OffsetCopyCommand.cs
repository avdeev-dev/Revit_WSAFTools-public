using System;
using System.Drawing;
using System.Globalization;
using System.IO;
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
    /// <summary>«Копировать со смещением»: параллельная копия выделенной трассы труб — смещение, система, затем щелчок с нужной стороны.</summary>
    [Transaction(TransactionMode.Manual)]
    public class OffsetCopyCommand : IExternalCommand
    {
        static string Ini => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "offset_copy.ini");

        class PipeFilter : ISelectionFilter
        {
            public bool AllowElement(Element e) => e is Pipe;
            public bool AllowReference(Reference r, XYZ p) => false;
        }

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "Копировать со смещением";
            var uidoc = data.Application.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument) return Result.Cancelled;
            try
            {
                // 1. трубы трассы
                var pipes = uidoc.Selection.GetElementIds().Select(doc.GetElement).OfType<Pipe>().ToList();
                if (pipes.Count == 0)
                    try { pipes = uidoc.Selection.PickObjects(ObjectType.Element, new PipeFilter(), "Выберите трубы трассы (рамкой) и нажмите «Готово»").Select(r => doc.GetElement(r)).OfType<Pipe>().ToList(); }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
                if (pipes.Count == 0) return Result.Cancelled;

                // 2. окно
                var o = new OffsetCopyOptions();
                try
                {
                    if (File.Exists(Ini))
                    {
                        var p = File.ReadAllText(Ini).Split('|');
                        if (p.Length >= 5)
                        {
                            double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out o.OffsetMm);
                            int.TryParse(p[1], out o.Copies); o.SameSystem = p[2] == "1"; o.SystemName = p[3]; o.CopyInsulation = p[4] == "1";
                        }
                    }
                }
                catch { }
                var systems = new FilteredElementCollector(doc).OfClass(typeof(PipingSystemType)).Cast<PipingSystemType>()
                    .Select(s => s.Name).OrderBy(n => n, NaturalComparer.Instance).ToList();
                using (var f = new Form
                {
                    Text = title, Font = new Font("Segoe UI", 9f), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                    StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(540, 280)
                })
                {
                    FormHandle.Ensure(f);
                    f.Controls.Add(new Label { Text = $"Выбрано труб: {pipes.Count}", Left = 10, Top = 12, Width = 520 });
                    f.Controls.Add(new Label { Text = "Смещение от оси, мм:", Left = 10, Top = 43, Width = 180 });
                    var off = new NumericUpDown { Left = 194, Top = 40, Width = 100, Minimum = 1, Maximum = 100000, Increment = 10, Value = (decimal)Math.Max(1, Math.Min(100000, o.OffsetMm)) };
                    f.Controls.Add(new Label { Text = "Количество копий:", Left = 310, Top = 43, Width = 140 });
                    var cnt = new NumericUpDown { Left = 454, Top = 40, Width = 76, Minimum = 1, Maximum = 20, Value = Math.Max(1, Math.Min(20, o.Copies)) };
                    var same = new CheckBox { Text = "Оставить такую же систему", Left = 10, Top = 76, Width = 460, Checked = o.SameSystem };
                    f.Controls.Add(new Label { Text = "Система копий:", Left = 10, Top = 109, Width = 180 });
                    var sys = new ComboBox { Left = 194, Top = 106, Width = 336, DropDownStyle = ComboBoxStyle.DropDownList };
                    foreach (var s in systems) sys.Items.Add(s);
                    int si = sys.Items.IndexOf(o.SystemName); if (sys.Items.Count > 0) sys.SelectedIndex = Math.Max(0, si);
                    sys.Enabled = !same.Checked;
                    same.CheckedChanged += (s, e) => sys.Enabled = !same.Checked;
                    var insul = new CheckBox { Text = "Копировать изоляцию труб", Left = 10, Top = 138, Width = 460, Checked = o.CopyInsulation };
                    f.Controls.Add(new Label
                    {
                        Text = "После «ОК» щёлкните на плане с той стороны трассы, куда сместить копию. Несколько копий — каждая на шаг дальше.",
                        Left = 10, Top = 168, Width = 520, Height = 60, ForeColor = SystemColors.GrayText
                    });
                    var ok = new Button { Text = "ОК", Left = 346, Top = 240, Width = 90, Height = 30, DialogResult = DialogResult.OK };
                    var cancel = new Button { Text = "Отмена", Left = 440, Top = 240, Width = 90, Height = 30, DialogResult = DialogResult.Cancel };
                    f.Controls.AddRange(new Control[] { off, cnt, same, sys, insul, ok, cancel });
                    f.AcceptButton = ok; f.CancelButton = cancel;
                    FluentTheme.Apply(f);
                    if (f.ShowDialog(new WindowWrapper(data.Application.MainWindowHandle)) != DialogResult.OK) return Result.Cancelled;
                    o.OffsetMm = (double)off.Value; o.Copies = (int)cnt.Value; o.SameSystem = same.Checked;
                    o.SystemName = sys.SelectedItem as string ?? ""; o.CopyInsulation = insul.Checked;
                }
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Ini));
                    File.WriteAllText(Ini, string.Join("|", o.OffsetMm.ToString(CultureInfo.InvariantCulture), o.Copies, o.SameSystem ? "1" : "0", o.SystemName.Replace("|", " "), o.CopyInsulation ? "1" : "0"));
                }
                catch { }

                // 3. сторона — щелчком
                XYZ click;
                try { click = uidoc.Selection.PickPoint("Щёлкните с той стороны трассы, куда сместить копию"); }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
                catch (Exception) { TaskDialog.Show(title, "Не удалось указать точку на этом виде. Откройте план и повторите."); return Result.Cancelled; }

                var log = OffsetCopyService.Run(doc, pipes, click, o, out var created);
                if (created.Count > 0) uidoc.Selection.SetElementIds(created);
                if (log.Count > 1 || created.Count == 0 || log.Any(l => l.Contains("Не удалось") || l.Contains("не помест")))
                    TaskDialog.Show(title, string.Join("\n", log));
                return created.Count > 0 ? Result.Succeeded : Result.Cancelled;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show(title + " — ошибка", ex.ToString());
                return Result.Failed;
            }
        }
    }
}
