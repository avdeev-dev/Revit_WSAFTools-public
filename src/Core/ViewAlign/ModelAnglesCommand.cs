using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using Form = System.Windows.Forms.Form;
using Label = System.Windows.Forms.Label;
using Button = System.Windows.Forms.Button;
using ListBox = System.Windows.Forms.ListBox;
using Control = System.Windows.Forms.Control;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using View = Autodesk.Revit.DB.View;

namespace VKiPT.Utilities
{
    /// <summary>
    /// «Моделирование по углам модели». Revit привязывает углы (90/45/30…) относительно осей вида (экрана). Плагин поворачивает план так,
    /// чтобы выбранная система осей (например под 9,72°) стала на экране ортогональной — трубы чертятся ровно по этим осям обычными
    /// привязками. Список углов — по всем осям основной модели и связей. Исходный поворот хранится в виде — «Вернуть» возвращает точно.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class ModelAnglesCommand : IExternalCommand
    {
        static readonly Guid SchemaGuid = new Guid("5B7D2E94-1A6C-4F38-9E25-3C8A0D6F1B47");

        sealed class AngleGroup
        {
            public double Deg;                         // 0 ≤ угол < 90
            public XYZ Dir;                            // направление одной из осей группы
            public List<string> Names = new List<string>();
            public HashSet<string> Sources = new HashSet<string>();
            public override string ToString()
            {
                var names = Names.Distinct().OrderBy(n => n, NaturalComparer.Instance).ToList();
                string list = string.Join(", ", names.Take(8)) + (names.Count > 8 ? $" … (всего {names.Count})" : "");
                return $"{Deg.ToString("0.00", CultureInfo.GetCultureInfo("ru-RU"))}°   —   оси {list}   ({string.Join(", ", Sources)})";
            }
        }

        static Schema GetSchema()
        {
            var s = Schema.Lookup(SchemaGuid);
            if (s != null) return s;
            var b = new SchemaBuilder(SchemaGuid);
            b.SetSchemaName("VKiPT_ViewRotation");
            b.SetReadAccessLevel(AccessLevel.Public);
            b.SetWriteAccessLevel(AccessLevel.Public);
            b.AddSimpleField("Orig", typeof(string));
            return b.Finish();
        }

        /// <summary>Исходный поворот вида (угол RightDirection к оси X внутреннего начала), если плагин его запомнил.</summary>
        static double? Original(View v)
        {
            try
            {
                var s = Schema.Lookup(SchemaGuid);
                if (s == null) return null;
                var e = v.GetEntity(s);
                if (!e.IsValid()) return null;
                return double.TryParse(e.Get<string>("Orig"), NumberStyles.Float, CultureInfo.InvariantCulture, out double a) ? a : (double?)null;
            }
            catch { return null; }
        }

        static void Remember(View v, double? angle)
        {
            if (angle == null) { try { var s = Schema.Lookup(SchemaGuid); if (s != null) v.DeleteEntity(s); } catch { } return; }
            var en = new Entity(GetSchema());
            en.Set("Orig", angle.Value.ToString("R", CultureInfo.InvariantCulture));
            v.SetEntity(en);
        }

        static List<AngleGroup> CollectAngles(Document doc)
        {
            var groups = new List<AngleGroup>();
            void Add(Grid g, Transform t, string src)
            {
                if (!(g.Curve is Line l)) return;                   // дуговые оси — без направления
                var d = t != null ? t.OfVector(l.Direction) : l.Direction;
                d = new XYZ(d.X, d.Y, 0);
                if (d.GetLength() < 1e-6) return;
                d = d.Normalize();
                double deg = Math.Atan2(d.Y, d.X) * 180 / Math.PI;
                deg = ((deg % 90) + 90) % 90;
                if (deg > 89.995) deg = 0;
                var grp = groups.FirstOrDefault(x => Math.Abs(x.Deg - deg) < 0.01 || Math.Abs(Math.Abs(x.Deg - deg) - 90) < 0.01);
                if (grp == null) groups.Add(grp = new AngleGroup { Deg = Math.Round(deg, 2), Dir = d });
                grp.Names.Add(g.Name);
                grp.Sources.Add(src);
            }
            foreach (Grid g in new FilteredElementCollector(doc).OfClass(typeof(Grid))) Add(g, null, "основная модель");
            foreach (RevitLinkInstance li in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)))
            {
                var ld = li.GetLinkDocument();
                if (ld == null) continue;
                var tr = li.GetTotalTransform();
                string name = (doc.GetElement(li.GetTypeId())?.Name ?? li.Name).Replace(".rvt", "");
                foreach (Grid g in new FilteredElementCollector(ld).OfClass(typeof(Grid))) Add(g, tr, name);
            }
            return groups.OrderBy(g => g.Deg).ToList();
        }

        class AxisFilter : ISelectionFilter
        {
            public bool AllowElement(Element e) => e is Grid || e is CurveElement || e.Location is LocationCurve || e is RevitLinkInstance;
            public bool AllowReference(Reference r, XYZ p) => true;
        }

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "Моделирование по углам модели";
            var uidoc = data.Application.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null) return Result.Cancelled;
            if (!(doc.ActiveView is ViewPlan v) || v.IsTemplate) { TaskDialog.Show(title, "Откройте план — привязки углов работают относительно осей плана."); return Result.Cancelled; }
            try
            {
                var groups = CollectAngles(doc);
                double? orig = Original(v);
                double cur = ViewAlignService.PlanAngle(XYZ.BasisX, v.RightDirection);

                // окно выбора
                int choice = -1; bool pick = false, restore = false;
                var dialog=new FluentDialog(data.Application.MainWindowHandle,title,750,530,460,370);
                var body=new System.Windows.Controls.DockPanel{LastChildFill=true};
                var summary=new System.Windows.Controls.StackPanel();
                summary.Children.Add(dialog.Text("Revit привязывает углы относительно осей вида. Выберите угол, чтобы эти оси стали горизонтальными и вертикальными на экране.",13));
                summary.Children.Add(dialog.Text($"Сейчас вид повёрнут на {ViewAlignService.Fmt(cur)} относительно внутреннего начала"+(orig.HasValue?$"; исходный поворот — {ViewAlignService.Fmt(orig.Value)}.":"."),12,dialog.Muted));
                System.Windows.Controls.DockPanel.SetDock(summary,System.Windows.Controls.Dock.Top);body.Children.Add(summary);
                var actions=new System.Windows.Controls.WrapPanel();
                var apply=dialog.MakeButton("Повернуть по углу",true);var axis=dialog.MakeButton("Указать ось на виде…");var restoreButton=dialog.MakeButton("Вернуть исходный поворот");
                var cancel=dialog.MakeButton("Отмена");cancel.IsCancel=true;cancel.Click+=(s,e)=>dialog.Close();
                restoreButton.IsEnabled=orig.HasValue;
                actions.Children.Add(apply);actions.Children.Add(axis);actions.Children.Add(restoreButton);actions.Children.Add(cancel);
                System.Windows.Controls.DockPanel.SetDock(actions,System.Windows.Controls.Dock.Bottom);body.Children.Add(actions);
                var lb=new System.Windows.Controls.ListBox{Background=dialog.Card,Foreground=dialog.Ink,BorderBrush=dialog.BorderBrushSoft,Margin=new System.Windows.Thickness(3)};
                FluentTable.ThemeResources(lb,dialog);
                System.Windows.Controls.ScrollViewer.SetHorizontalScrollBarVisibility(lb,System.Windows.Controls.ScrollBarVisibility.Auto);
                foreach(var g in groups)lb.Items.Add(g);
                if(groups.Count==0)lb.Items.Add("Прямых осей не найдено. Укажите ось или линию на виде.");
                double curMod=((cur*180/Math.PI%90)+90)%90;
                int ci=groups.FindIndex(g=>Math.Abs(g.Deg-curMod)<0.01||Math.Abs(Math.Abs(g.Deg-curMod)-90)<0.01);
                int sel=-1;for(int k=0;k<groups.Count;k++)if(k!=ci){sel=k;break;}
                lb.SelectedIndex=groups.Count==0?-1:(sel>=0?sel:0);
                apply.IsEnabled=lb.SelectedItem is AngleGroup;
                lb.SelectionChanged+=(s,e)=>apply.IsEnabled=lb.SelectedItem is AngleGroup;
                void Choose(){if(lb.SelectedItem is AngleGroup){choice=lb.SelectedIndex;dialog.DialogResult=true;}}
                apply.Click+=(s,e)=>Choose();
                lb.MouseDoubleClick+=(s,e)=>{if(e.OriginalSource is System.Windows.DependencyObject source&&System.Windows.Controls.ItemsControl.ContainerFromElement(lb,source) is System.Windows.Controls.ListBoxItem)Choose();};
                axis.Click+=(s,e)=>{pick=true;dialog.DialogResult=true;};
                restoreButton.Click+=(s,e)=>{restore=true;dialog.DialogResult=true;};
                body.Children.Add(lb);dialog.SetBody(body);
                if(dialog.ShowDialog()!=true)return Result.Cancelled;

                // вернуть исходный поворот
                if (restore && orig.HasValue)
                {
                    double back = ViewAlignService.PlanAngle(v.RightDirection, new XYZ(Math.Cos(orig.Value), Math.Sin(orig.Value), 0));
                    var err = ViewAlignService.RotatePlan(doc, v, back, "Вернуть поворот вида", () => Remember(v, null));
                    if (err != null) { TaskDialog.Show(title, err); return Result.Failed; }
                    return Result.Succeeded;
                }

                // направление: выбранный угол или указанная ось
                XYZ dir = null;
                if (pick)
                {
                    try
                    {
                        var r = uidoc.Selection.PickObject(ObjectType.Element, new AxisFilter(), "Укажите ось (или линию, стену, трубу), по которой моделировать");
                        var el = doc.GetElement(r);
                        if (el is RevitLinkInstance)
                        {
                            var lr = uidoc.Selection.PickObject(ObjectType.LinkedElement, "Укажите ось в связанной модели");
                            var li = doc.GetElement(lr.ElementId) as RevitLinkInstance;
                            var le = li?.GetLinkDocument()?.GetElement(lr.LinkedElementId);
                            dir = le == null ? null : ViewAlignService.Direction(le, li.GetTotalTransform());
                        }
                        else dir = ViewAlignService.Direction(el);
                    }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
                }
                else if (choice >= 0 && choice < groups.Count) dir = groups[choice].Dir;
                if (dir == null) { TaskDialog.Show(title, "Не удалось определить направление."); return Result.Cancelled; }

                double ang = ViewAlignService.ToOrtho(v.RightDirection, dir);
                double first = cur;
                var err2 = ViewAlignService.RotatePlan(doc, v, ang, "Моделирование по углам модели", () => { if (!orig.HasValue) Remember(v, first); });
                if (err2 != null) { TaskDialog.Show(title, err2); return Result.Failed; }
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
}
