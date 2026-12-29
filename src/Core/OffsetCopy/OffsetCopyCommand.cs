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
                var d=new FluentDialog(data.Application.MainWindowHandle,title,560,490,420,340);
                var body=new System.Windows.Controls.StackPanel();
                body.Children.Add(d.Text($"Выбрано труб: {pipes.Count}",15));
                var off=new FluentNumberField(d,body,"Смещение от оси, мм",o.OffsetMm,1,100000);
                var cnt=new FluentNumberField(d,body,"Количество копий",o.Copies,1,20);
                var same=d.Check("Оставить такую же систему",o.SameSystem);body.Children.Add(same);
                body.Children.Add(d.Text("Система копий",12,d.Muted));
                var sys=FluentTable.Combo(d,systems);int si=systems.IndexOf(o.SystemName);
                if(systems.Count>0)sys.SelectedIndex=Math.Max(0,si);
                sys.IsEnabled=same.IsChecked!=true;body.Children.Add(sys);
                same.Checked+=(s,e)=>sys.IsEnabled=false;same.Unchecked+=(s,e)=>sys.IsEnabled=true;
                var insul=d.Check("Копировать изоляцию труб",o.CopyInsulation);body.Children.Add(insul);
                var bypass=d.Check("Разрешить обход арматуры",false);body.Children.Add(bypass);
                body.Children.Add(d.Text("Арматура не копируется. Без явного разрешения такая трасса будет отклонена целиком.",12,d.Muted));
                body.Children.Add(d.Text("После продолжения щёлкните на плане с той стороны трассы, куда сместить копию. Несколько копий — каждая на шаг дальше.",12,d.Muted));
                d.SetBody(d.Scroll(body));d.SetActions("Продолжить",()=>{
                    if(!off.Validate(d,out var distance)||!cnt.Validate(d,out var copies))return false;
                    o.OffsetMm=distance;o.Copies=(int)copies;o.SameSystem=same.IsChecked==true;
                    o.SystemName=sys.SelectedItem as string??"";o.CopyInsulation=insul.IsChecked==true;o.AllowAccessoryBypass=bypass.IsChecked==true;return true;
                });
                if(d.ShowDialog()!=true)return Result.Cancelled;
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
