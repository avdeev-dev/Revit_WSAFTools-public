using System;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using System.Windows;
using System.Windows.Controls;
using WpfVisibility = System.Windows.Visibility;

namespace VKiPT.Utilities
{
    /// <summary>«Проверить боксы»: уже расставленные боксы — на стены АР (в плитах) и на перекрытия (в стенах), без повторной расстановки.</summary>
    [Transaction(TransactionMode.Manual)]
    public class OpeningCheckCommand : IExternalCommand
    {
        static readonly string Ini = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "openings_check.ini");

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "Проверка боксов";
            var uidoc = data.Application.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument) return Result.Cancelled;
            try
            {
                var c = new BoxCheckOptions();
                try
                {
                    if (System.IO.File.Exists(Ini))
                    {
                        var p = System.IO.File.ReadAllText(Ini).Split('|');
                        if (p.Length >= 6)
                        {
                            c.SlabBoxes = p[0] == "1"; c.WallBoxes = p[1] == "1"; c.AutoShift = p[2] == "1"; c.Colorize = p[3] == "1"; c.IncludeManual = p[4] == "1";
                            double.TryParse(p[5], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out c.TolMm);
                        }
                        if (p.Length >= 7) c.Family = p[6];
                        if (p.Length >= 8) c.KrWalls = p[7] == "1";
                        if (p.Length >= 9) double.TryParse(p[8], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out c.WallGapMm);
                        if (p.Length >= 10) c.ForceShift = p[9] == "1";
                    }
                }
                catch { }
                var sel = uidoc.Selection.GetElementIds();
                bool IsBox(ElementId id) => doc.GetElement(id) is FamilyInstance gm && gm.Category != null && gm.Category.Id.Value == (long)BuiltInCategory.OST_GenericModel;
                var preBoxes = sel.Where(IsBox).ToList();

                // боксы уже выделены — проверка сразу, без окна и без сдвига (только налезание; подкраска — по настройке)
                if (preBoxes.Count > 0)
                {
                    c.Scope = 2; c.AutoShift = false;
                    c.SelectedIds = new System.Collections.Generic.HashSet<long>(preBoxes.Select(id => id.Value));
                    var quick = OpeningService.CheckBoxes(doc, uidoc.ActiveView, c);
                    if (c.UnknownIds.Count > 0)
                        try { uidoc.Selection.SetElementIds(c.UnknownIds.Select(x => new ElementId(x)).ToList()); } catch { }
                    TaskDialog.Show(title, string.Join("\n", quick));
                    return Result.Succeeded;
                }

                var dialog=new FluentDialog(data.Application.MainWindowHandle,title,760,820,560,540);
                var body=new StackPanel();
                body.Children.Add(dialog.Text("Где выполнять проверку",15));
                var scope=FluentTable.Combo(dialog,new[]{"Вся модель","Активный вид","Выбрать боксы (после «Проверить»)"});
                scope.SelectedIndex=Math.Max(0,Math.Min(1,c.Scope));body.Children.Add(scope);
                var cbSlab=dialog.Check("",c.SlabBoxes);cbSlab.Content=dialog.Text("Боксы в перекрытиях — на стены снизу и сверху плиты (сдвиг в плане)");body.Children.Add(cbSlab);
                var cbKrW=dialog.Check("",c.KrWalls);cbKrW.Content=dialog.Text("Учитывать стены АР и КР");cbKrW.ToolTip="Снято — только стены АР; отмечено — стены АР и КР (монолитные стены под плитой).";cbKrW.Margin=new Thickness(4,8,4,4);body.Children.Add(cbKrW);
                var gap=new FluentNumberField(dialog,body,"По проекции: стена у плиты в пределах, мм (0–5000)",c.WallGapMm,0,5000);
                gap.Box.ToolTip="Бокс в плите проверяется по проекции на стену: верх стены снизу (или низ стены сверху) не дальше этого от плиты — бокс может не касаться стены физически, но в плане попадать на неё.";
                var cbWall=dialog.Check("",c.WallBoxes);cbWall.Content=dialog.Text("Боксы в стенах — на перекрытия по сторонам стены (сдвиг по высоте)");body.Children.Add(cbWall);
                var tol=new FluentNumberField(dialog,body,"Искать перекрытия за гранью стены, мм (0–2000)",c.TolMm,0,2000);
                var cbShift=dialog.Check("",c.AutoShift);cbShift.Content=dialog.Text("Сдвигать автоматически (если трубы остаются внутри бокса)");body.Children.Add(cbShift);
                var cbForce=dialog.Check("",c.ForceShift);cbForce.Content=dialog.Text("…даже если трубы выйдут из бокса (или в боксе нет труб)");cbForce.Margin=new Thickness(24,3,3,3);cbForce.IsEnabled=cbShift.IsChecked==true;body.Children.Add(cbForce);
                cbShift.Checked+=(s,e)=>cbForce.IsEnabled=true;cbShift.Unchecked+=(s,e)=>{cbForce.IsEnabled=false;cbForce.IsChecked=false;};
                var cbColor=dialog.Check("",c.Colorize);cbColor.Content=dialog.Text("Подкрасить на активном виде (смещён — фиолетовый, попадает — красный)");body.Children.Add(cbColor);
                body.Children.Add(dialog.Text("Семейство боксов",13));
                var families=new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_GenericModel).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().Select(x=>x.FamilyName).Distinct().OrderBy(x=>x,NaturalComparer.Instance).ToList();
                var familyChoices=new System.Collections.Generic.List<string>{"<боксы, поставленные плагином>"};familyChoices.AddRange(families);
                var cmbFam=FluentTable.Combo(dialog,familyChoices);
                int fi0=string.IsNullOrEmpty(c.Family)?0:familyChoices.IndexOf(c.Family);cmbFam.SelectedIndex=Math.Max(0,fi0);body.Children.Add(cmbFam);
                var cbManual=dialog.Check("",c.IncludeManual);cbManual.Content=dialog.Text("Также боксы, поставленные вручную (то же семейство, что в настройках расстановки)");cbManual.IsEnabled=cmbFam.SelectedIndex==0;body.Children.Add(cbManual);
                cmbFam.SelectionChanged+=(s,e)=>cbManual.IsEnabled=cmbFam.SelectedIndex==0;
                scope.SelectionChanged+=(s,e)=>{bool pick=scope.SelectedIndex==2;cmbFam.Visibility=pick?WpfVisibility.Collapsed:WpfVisibility.Visible;cbManual.Visibility=pick?WpfVisibility.Collapsed:WpfVisibility.Visible;};
                void SyncScope(){bool pick=scope.SelectedIndex==2;cmbFam.Visibility=pick?WpfVisibility.Collapsed:WpfVisibility.Visible;cbManual.Visibility=pick?WpfVisibility.Collapsed:WpfVisibility.Visible;}
                SyncScope();
                body.Children.Add(dialog.Text("Без сдвига боксы только помечаются. Трубы внутри бокса плагин находит сам — по пересечению с телом бокса.",12,dialog.Muted));
                dialog.SetBody(dialog.Scroll(body));
                dialog.SetActions("Проверить",()=>{
                    if(!gap.Validate(dialog,out var gapValue)||!tol.Validate(dialog,out var tolValue))return false;
                    c.Scope=scope.SelectedIndex;c.SlabBoxes=cbSlab.IsChecked==true;c.WallBoxes=cbWall.IsChecked==true;
                    c.AutoShift=cbShift.IsChecked==true;c.ForceShift=cbForce.IsChecked==true;c.Colorize=cbColor.IsChecked==true;
                    c.IncludeManual=cbManual.IsChecked==true;c.TolMm=tolValue;c.Family=cmbFam.SelectedIndex>0?cmbFam.SelectedItem as string:"";
                    c.KrWalls=cbKrW.IsChecked==true;c.WallGapMm=gapValue;return true;
                });
                if(dialog.ShowDialog()!=true)return Result.Cancelled;
                try
                {
                    System.IO.File.WriteAllText(Ini, string.Join("|", c.SlabBoxes ? "1" : "0", c.WallBoxes ? "1" : "0", c.AutoShift ? "1" : "0", c.Colorize ? "1" : "0",
                        c.IncludeManual ? "1" : "0", c.TolMm.ToString(System.Globalization.CultureInfo.InvariantCulture), (c.Family ?? "").Replace("|", " "), c.KrWalls ? "1" : "0", c.WallGapMm.ToString(System.Globalization.CultureInfo.InvariantCulture), c.ForceShift ? "1" : "0"));
                }
                catch { }
                if (c.Scope == 2)
                {
                    // выбор боксов (обобщённые модели любого семейства — семейство определяется по ним)
                    try
                    {
                        var picked = uidoc.Selection.PickObjects(Autodesk.Revit.UI.Selection.ObjectType.Element, new GenericModelFilter(), "Выберите боксы и нажмите «Готово»");
                        c.SelectedIds = new System.Collections.Generic.HashSet<long>(picked.Select(r => r.ElementId.Value));
                    }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
                    if (c.SelectedIds.Count == 0) return Result.Cancelled;
                }
                var log = OpeningService.CheckBoxes(doc, uidoc.ActiveView, c);
                if (c.UnknownIds.Count > 0)
                    try { uidoc.Selection.SetElementIds(c.UnknownIds.Select(x => new ElementId(x)).ToList()); } catch { }
                TaskDialog.Show(title, string.Join("\n", log));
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

    class GenericModelFilter : Autodesk.Revit.UI.Selection.ISelectionFilter
    {
        public bool AllowElement(Element e) => e is FamilyInstance fi && fi.Category != null && fi.Category.Id.Value == (long)BuiltInCategory.OST_GenericModel;
        public bool AllowReference(Reference r, XYZ p) => false;
    }
}
