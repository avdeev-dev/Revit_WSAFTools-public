using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace VKiPT.Utilities
{
    /// <summary>Общие расчёты блока «Выровнять вид».</summary>
    public static class ViewAlignService
    {
        static double Deg(double r) => r * 180 / Math.PI;

        /// <summary>Знаковый угол от a к b в плане (против часовой — плюс).</summary>
        public static double PlanAngle(XYZ a, XYZ b)
        {
            var x = new XYZ(a.X, a.Y, 0).Normalize(); var y = new XYZ(b.X, b.Y, 0).Normalize();
            return Math.Atan2(x.X * y.Y - x.Y * y.X, x.X * y.X + x.Y * y.Y);
        }

        /// <summary>Наименьший поворот, после которого направление a совпадёт с b или с перпендикуляром к b (|результат| ≤ 45°).</summary>
        public static double ToOrtho(XYZ a, XYZ b)
        {
            double t = PlanAngle(a, b), q = Math.PI / 2;
            return t - q * Math.Round(t / q);
        }

        /// <summary>Горизонтальное направление выбранного элемента: ось, линия, ось элемента или самая длинная горизонтальная кромка.</summary>
        public static XYZ Direction(Element e, Transform t = null)
        {
            XYZ d = null;
            if (e is Grid g && g.Curve is Line gl) d = gl.Direction;
            else if (e is CurveElement ce && ce.GeometryCurve is Line cl) d = cl.Direction;
            else if (e.Location is LocationCurve lc && lc.Curve is Line ll && Math.Abs(ll.Direction.Z) < 0.99) d = ll.Direction;
            if (d == null) d = LongestHorizontalEdge(e);
            if (d == null && e is FamilyInstance fi) d = fi.HandOrientation;
            if (d == null) return null;
            if (t != null) d = t.OfVector(d);
            var h = new XYZ(d.X, d.Y, 0);
            return h.GetLength() < 1e-6 ? null : h.Normalize();
        }

        static XYZ LongestHorizontalEdge(Element e)
        {
            XYZ best = null; double len = 0;
            void Walk(GeometryElement ge)
            {
                if (ge == null) return;
                foreach (GeometryObject go in ge)
                {
                    if (go is Solid s && s.Volume > 1e-9)
                        foreach (Edge ed in s.Edges)
                            if (ed.AsCurve() is Line l && Math.Abs(l.Direction.Z) < 0.02 && l.Length > len) { len = l.Length; best = l.Direction; }
                    if (go is GeometryInstance gi) Walk(gi.GetInstanceGeometry());
                }
            }
            try { Walk(e.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine })); } catch { }
            return best;
        }

        public static string Fmt(double rad) => Deg(rad).ToString("0.###") + "°";

        /// <summary>
        /// Повернуть план на угол (поворотом рамки обрезки вокруг её центра); состояние рамки (включена/видна) восстанавливается.
        /// inside — дополнительное действие в той же транзакции (например, запомнить исходный поворот). Возвращает текст ошибки или null.
        /// </summary>
        public static string RotatePlan(Document doc, ViewPlan v, double ang, string name, Action inside = null)
        {
            var scope = v.get_Parameter(BuiltInParameter.VIEWER_VOLUME_OF_INTEREST_CROP)?.AsElementId();
            if (scope != null && scope != ElementId.InvalidElementId)
                return $"Обрезкой вида управляет область видимости «{doc.GetElement(scope)?.Name}». Поверните область видимости или снимите её с вида.";
            if (Math.Abs(ang) < 1e-9) { if (inside != null) using (var t0 = new Transaction(doc, name)) { t0.Start(); inside(); t0.Commit(); } return null; }
            var cropId = CropElementId(doc, v);
            if (cropId == null || cropId == ElementId.InvalidElementId) return "Не удалось найти рамку обрезки вида.";
            using (var t = new Transaction(doc, name))
            {
                t.Start();
                bool wasActive = v.CropBoxActive, wasVisible = v.CropBoxVisible;
                v.CropBoxActive = true; v.CropBoxVisible = true;
                doc.Regenerate();
                var bb = v.CropBox;
                var center = bb.Transform.OfPoint((bb.Min + bb.Max) / 2);
                ElementTransformUtils.RotateElement(doc, cropId, Line.CreateBound(center, center + XYZ.BasisZ), ang);
                v.CropBoxActive = wasActive; v.CropBoxVisible = wasVisible;
                inside?.Invoke();
                t.Commit();
            }
            return null;
        }

        /// <summary>
        /// Элемент рамки обрезки вида: разница между элементами вида при видимой и скрытой рамке (изменения откатываются).
        /// </summary>
        public static ElementId CropElementId(Document doc, View v)
        {
            using (var tg = new TransactionGroup(doc, "Рамка обрезки"))
            {
                tg.Start();
                ICollection<ElementId> without;
                using (var t = new Transaction(doc, "a")) { t.Start(); v.CropBoxActive = true; v.CropBoxVisible = false; t.Commit(); }
                without = new FilteredElementCollector(doc, v.Id).ToElementIds();
                using (var t = new Transaction(doc, "b")) { t.Start(); v.CropBoxVisible = true; t.Commit(); }
                var col = new FilteredElementCollector(doc, v.Id);
                if (without.Count > 0) col = col.Excluding(without);
                var id = col.ToElementIds().FirstOrDefault();
                tg.RollBack();
                return id;
            }
        }
    }

    /// <summary>«Выровнять план»: поворот плана так, чтобы выбранная ось стала горизонтальной или вертикальной (или ортогонально внутреннему началу).</summary>
    [Transaction(TransactionMode.Manual)]
    public class AlignPlanCommand : IExternalCommand
    {
        class AxisFilter : ISelectionFilter
        {
            public bool AllowElement(Element e) => e is Grid || e is CurveElement || e.Location is LocationCurve;
            public bool AllowReference(Reference r, XYZ p) => true;
        }

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "Выровнять план";
            var uidoc = data.Application.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null) return Result.Cancelled;
            if (!(doc.ActiveView is ViewPlan v) || v.IsTemplate) { TaskDialog.Show(title, "Откройте план (этажа, потолка, несущих конструкций или зоны)."); return Result.Cancelled; }
            try
            {
                var scope = v.get_Parameter(BuiltInParameter.VIEWER_VOLUME_OF_INTEREST_CROP)?.AsElementId();
                if (scope != null && scope != ElementId.InvalidElementId)
                {
                    TaskDialog.Show(title, $"Обрезкой вида управляет область видимости «{doc.GetElement(scope)?.Name}». Поверните область видимости или снимите её с вида.");
                    return Result.Cancelled;
                }

                // 1. текущий поворот
                XYZ right = v.RightDirection;
                double rot = ViewAlignService.PlanAngle(XYZ.BasisX, right), dev = ViewAlignService.ToOrtho(XYZ.BasisX, right);
                var td = new TaskDialog(title)
                {
                    MainInstruction = Math.Abs(dev) < 1e-6 ? "Вид ортогонален внутреннему началу" : $"Вид повёрнут на {ViewAlignService.Fmt(rot)}",
                    MainContent = $"Поворот относительно внутреннего начала Revit: {ViewAlignService.Fmt(rot)}; отклонение от ортогонального положения: " +
                                  $"{ViewAlignService.Fmt(Math.Abs(dev))}.\n\nПо чему выровнять вид?",
                    CommonButtons = TaskDialogCommonButtons.Cancel
                };
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Выбрать ось в основной модели", "Ось, линия, стена, труба — её направление станет горизонтальным или вертикальным.");
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Выбрать ось в связанной модели", "Ось (или линия, стена) из связи АР/КР.");
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, "Ортогонально внутреннему началу", "Оси вида — параллельно осям X и Y внутреннего начала Revit.");
                var res = td.Show();

                // 2. направление
                XYZ dir;
                if (res == TaskDialogResult.CommandLink3) dir = XYZ.BasisX;
                else if (res == TaskDialogResult.CommandLink1 || res == TaskDialogResult.CommandLink2)
                {
                    try
                    {
                        if (res == TaskDialogResult.CommandLink1)
                        {
                            var r = uidoc.Selection.PickObject(ObjectType.Element, new AxisFilter(), "Выберите ось (или линию, стену, трубу), по которой выровнять вид");
                            dir = ViewAlignService.Direction(doc.GetElement(r));
                        }
                        else
                        {
                            var r = uidoc.Selection.PickObject(ObjectType.LinkedElement, "Выберите ось в связанной модели");
                            var li = doc.GetElement(r.ElementId) as RevitLinkInstance;
                            var le = li?.GetLinkDocument()?.GetElement(r.LinkedElementId);
                            dir = le == null ? null : ViewAlignService.Direction(le, li.GetTotalTransform());
                        }
                    }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
                    if (dir == null) { TaskDialog.Show(title, "У выбранного элемента нет прямого горизонтального направления. Выберите ось, линию или стену."); return Result.Cancelled; }
                }
                else return Result.Cancelled;

                // 3. поворот рамки обрезки
                double ang = ViewAlignService.ToOrtho(right, dir);
                if (Math.Abs(ang) < 1e-7) { TaskDialog.Show(title, "Вид уже выровнен по выбранному направлению."); return Result.Succeeded; }
                var err = ViewAlignService.RotatePlan(doc, v, ang, "Выровнять план");
                if (err != null) { TaskDialog.Show(title, err); return Result.Failed; }
                double after = ViewAlignService.PlanAngle(XYZ.BasisX, v.RightDirection);
                TaskDialog.Show(title, $"Вид повёрнут на {ViewAlignService.Fmt(ang)}. Теперь поворот относительно внутреннего начала: {ViewAlignService.Fmt(after)}.");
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

    /// <summary>«Выровнять 3D»: рамка 3D-вида (и камера) поворачивается по длинной стороне выбранного элемента.</summary>
    [Transaction(TransactionMode.Manual)]
    public class Align3DCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "Выровнять 3D";
            var uidoc = data.Application.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null) return Result.Cancelled;
            if (!(doc.ActiveView is View3D v) || v.IsTemplate) { TaskDialog.Show(title, "Откройте 3D-вид."); return Result.Cancelled; }
            try
            {
                Element el; Transform lt = null;
                try
                {
                    var r = uidoc.Selection.PickObject(ObjectType.Element, "Выберите элемент — рамка 3D-вида повернётся по его длинной стороне");
                    el = doc.GetElement(r);
                    if (el is RevitLinkInstance li)
                    {
                        // элемент внутри связи — выбрать его в связи
                        var rl = uidoc.Selection.PickObject(ObjectType.LinkedElement, "Выберите элемент в связанной модели");
                        li = doc.GetElement(rl.ElementId) as RevitLinkInstance;
                        el = li?.GetLinkDocument()?.GetElement(rl.LinkedElementId);
                        lt = li?.GetTotalTransform();
                    }
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
                if (el == null) return Result.Cancelled;
                var dir = ViewAlignService.Direction(el, lt);
                if (dir == null) { TaskDialog.Show(title, "Не удалось определить длинную сторону элемента в плане (вертикальный элемент без горизонтальных кромок)."); return Result.Cancelled; }

                using (var t = new Transaction(doc, "Выровнять 3D"))
                {
                    t.Start();
                    double ang;
                    XYZ center;
                    if (v.IsSectionBoxActive)
                    {
                        var sb = v.GetSectionBox();
                        center = sb.Transform.OfPoint((sb.Min + sb.Max) / 2);
                        ang = ViewAlignService.ToOrtho(sb.Transform.BasisX, dir);
                        var rot = Transform.CreateRotationAtPoint(XYZ.BasisZ, ang, center);
                        var nb = new BoundingBoxXYZ { Min = sb.Min, Max = sb.Max, Transform = rot.Multiply(sb.Transform) };
                        v.SetSectionBox(nb);
                    }
                    else
                    {
                        // рамка выключена — включить вокруг элемента (запас 1 м), оси рамки — по длинной стороне
                        var bb = el.get_BoundingBox(null);
                        if (bb == null) { TaskDialog.Show(title, "У элемента нет габарита."); t.RollBack(); return Result.Cancelled; }
                        XYZ X = dir, Y = XYZ.BasisZ.CrossProduct(X), Z = XYZ.BasisZ;
                        var pts = new List<XYZ>();
                        foreach (double cx in new[] { bb.Min.X, bb.Max.X })
                            foreach (double cy in new[] { bb.Min.Y, bb.Max.Y })
                                foreach (double cz in new[] { bb.Min.Z, bb.Max.Z })
                                {
                                    var p = new XYZ(cx, cy, cz);
                                    pts.Add(lt != null ? lt.OfPoint(p) : p);
                                }
                        double m = U.Mm(1000);
                        double Dot(XYZ a, XYZ b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
                        var tf = Transform.CreateTranslation(XYZ.Zero); tf.BasisX = X; tf.BasisY = Y; tf.BasisZ = Z;
                        var nb = new BoundingBoxXYZ
                        {
                            Transform = tf,
                            Min = new XYZ(pts.Min(p => Dot(p, X)) - m, pts.Min(p => Dot(p, Y)) - m, pts.Min(p => Dot(p, Z)) - m),
                            Max = new XYZ(pts.Max(p => Dot(p, X)) + m, pts.Max(p => Dot(p, Y)) + m, pts.Max(p => Dot(p, Z)) + m)
                        };
                        v.IsSectionBoxActive = true;
                        v.SetSectionBox(nb);
                        center = tf.OfPoint((nb.Min + nb.Max) / 2);
                        ang = ViewAlignService.ToOrtho(XYZ.BasisX, dir);    // камеру — на тот же угол, что рамку относительно осей проекта
                    }

                    // камера — вместе с рамкой (вид не «уезжает»); у заблокированного вида камеру не трогаем
                    if (!v.IsLocked && Math.Abs(ang) > 1e-7)
                        try
                        {
                            var o = v.GetOrientation();
                            var rot = Transform.CreateRotationAtPoint(XYZ.BasisZ, ang, center);
                            v.SetOrientation(new ViewOrientation3D(rot.OfPoint(o.EyePosition), rot.OfVector(o.UpDirection), rot.OfVector(o.ForwardDirection)));
                        }
                        catch { }
                    t.Commit();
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
}
