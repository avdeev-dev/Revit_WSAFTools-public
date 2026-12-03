using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace VKiPT.Utilities
{
    /// <summary>
    /// «Выровнять поворот»: элементы поворачиваются в плане параллельно выбранной оси — только угол, без смещения на ось.
    /// Порядок без лишних нажатий: щелчок — элемент; Ctrl+щелчок — добавить ещё элемент; следующий обычный щелчок — ось
    /// (основной модели или связи: в связи ось/стена находится сама рядом с точкой щелчка). Заранее выделенные элементы тоже учитываются.
    /// Выбираются только: трубы, оборудование, сантехприборы, обобщённые модели, соединительные детали и арматура трубопроводов.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class AlignRotationCommand : IExternalCommand
    {
        static readonly HashSet<long> Allowed = new HashSet<long>
        {
            (long)BuiltInCategory.OST_PipeCurves, (long)BuiltInCategory.OST_MechanicalEquipment, (long)BuiltInCategory.OST_PlumbingFixtures,
            (long)BuiltInCategory.OST_GenericModel, (long)BuiltInCategory.OST_PipeFitting, (long)BuiltInCategory.OST_PipeAccessory
        };

        static bool IsRotatable(Element e) =>
            e != null && !(e is RevitLinkInstance) && e.Category != null && Allowed.Contains(e.Category.Id.Value) &&
            (e.Location is LocationCurve || e.Location is LocationPoint);

        static bool IsAxis(Element e) => e is Grid || e is CurveElement || e is RevitLinkInstance || (e.Location is LocationCurve lc && lc.Curve is Line);

        class First : ISelectionFilter
        {
            public bool AllowElement(Element e) => IsRotatable(e);
            public bool AllowReference(Reference r, XYZ p) => false;
        }

        class Next : ISelectionFilter      // второй и следующие щелчки: ось — или (с Ctrl) ещё один элемент
        {
            public bool AllowElement(Element e) => IsAxis(e) || IsRotatable(e);
            public bool AllowReference(Reference r, XYZ p) => true;
        }

        static bool Ctrl => (System.Windows.Forms.Control.ModifierKeys & System.Windows.Forms.Keys.Control) != 0;

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "Выровнять поворот";
            var uidoc = data.Application.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null) return Result.Cancelled;
            try
            {
                var items = uidoc.Selection.GetElementIds().Select(doc.GetElement).Where(IsRotatable).ToList();
                XYZ dir = null;
                try
                {
                    // 1. элемент (если ничего подходящего не выделено заранее)
                    if (items.Count == 0)
                        items.Add(doc.GetElement(uidoc.Selection.PickObject(ObjectType.Element, new First(),
                            "Выберите элемент для выравнивания (трубу, оборудование, прибор, деталь, арматуру)")));

                    // 2. следующий щелчок — ось; с зажатым Ctrl — ещё один элемент
                    while (dir == null)
                    {
                        uidoc.Selection.SetElementIds(items.Select(e => e.Id).ToList());        // показать, что выбрано
                        var r = uidoc.Selection.PickObject(ObjectType.Element, new Next(),
                            $"Выбрано элементов: {items.Count}. Щёлкните ось (или линию, стену, трубу). Ctrl+щелчок — добавить ещё элемент");
                        var el = doc.GetElement(r);
                        if (Ctrl)
                        {
                            if (IsRotatable(el))
                            {
                                if (items.Any(x => x.Id == el.Id)) items.RemoveAll(x => x.Id == el.Id);   // повторный Ctrl+щелчок — убрать
                                else items.Add(el);
                            }
                            if (items.Count == 0) return Result.Cancelled;
                            continue;
                        }
                        if (items.Any(x => x.Id == el.Id)) continue;                              // щелчок по самому элементу — не ось
                        dir = el is RevitLinkInstance li ? LinkAxis(uidoc, doc, li, r) : ViewAlignService.Direction(el);
                        if (dir == null)
                        {
                            TaskDialog.Show(title, "У выбранного элемента нет прямого горизонтального направления. Щёлкните ось, линию, стену или трубу.");
                            return Result.Cancelled;
                        }
                    }
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }

                // 3. поворот — только угол
                int rotated = 0, skipped = 0;
                using (var t = new Transaction(doc, "Выровнять поворот"))
                {
                    t.Start();
                    FailureCleaner.Attach(t);
                    foreach (var e in items)
                    {
                        try
                        {
                            if (!Axis(e, out var cur, out var pivot, out double step)) { skipped++; continue; }
                            double a = ViewAlignService.PlanAngle(cur, dir);
                            a -= step * Math.Round(a / step);
                            if (Math.Abs(a) < 1e-7) continue;
                            ElementTransformUtils.RotateElement(doc, e.Id, Line.CreateBound(pivot, pivot + XYZ.BasisZ), a);
                            rotated++;
                        }
                        catch { skipped++; }
                    }
                    t.Commit();
                }
                uidoc.Selection.SetElementIds(items.Select(e => e.Id).ToList());
                if (skipped > 0)
                    TaskDialog.Show(title, $"Повёрнуто: {rotated}; пропущено: {skipped} (вертикальные элементы или Revit не дал повернуть).");
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show(title + " — ошибка", ex.ToString());
                return Result.Failed;
            }
        }

        /// <summary>
        /// Щёлкнули по связи: ось — ближайшая к точке щелчка прямая ось связи (до 2 м), иначе ближайшая стена (до 1 м);
        /// если рядом ничего нет — один дополнительный выбор элемента в связи.
        /// </summary>
        static XYZ LinkAxis(UIDocument uidoc, Document doc, RevitLinkInstance li, Reference r)
        {
            var ld = li.GetLinkDocument();
            if (ld == null) return null;
            var tr = li.GetTotalTransform();
            XYZ gp = null;
            try { gp = r.GlobalPoint; } catch { }
            if (gp != null)
            {
                XYZ p = tr.Inverse.OfPoint(gp);
                double Dist(Line l)
                {
                    XYZ a = l.GetEndPoint(0), d = l.Direction;
                    XYZ v = new XYZ(p.X - a.X, p.Y - a.Y, 0), dd = new XYZ(d.X, d.Y, 0);
                    if (dd.GetLength() < 1e-6) return double.MaxValue;
                    dd = dd.Normalize();
                    return Math.Abs(v.X * dd.Y - v.Y * dd.X);
                }
                Element best = null; double bd = U.Mm(2000);
                foreach (Grid g in new FilteredElementCollector(ld).OfClass(typeof(Grid)))
                    if (g.Curve is Line gl) { double x = Dist(gl); if (x < bd) { bd = x; best = g; } }
                if (best == null)
                {
                    bd = U.Mm(1000);
                    foreach (Wall w in new FilteredElementCollector(ld).OfClass(typeof(Wall)))
                        if (w.Location is LocationCurve lc && lc.Curve is Line wl)
                        {
                            // только если точка в пределах длины стены
                            double tpar = (p - wl.GetEndPoint(0)).DotProduct(wl.Direction);
                            if (tpar < -U.Mm(500) || tpar > wl.Length + U.Mm(500)) continue;
                            double x = Dist(wl);
                            if (x < bd) { bd = x; best = w; }
                        }
                }
                if (best != null) return ViewAlignService.Direction(best, tr);
            }
            var lr = uidoc.Selection.PickObject(ObjectType.LinkedElement, "Рядом со щелчком нет оси — выберите ось или стену в связанной модели");
            var le = (doc.GetElement(lr.ElementId) as RevitLinkInstance)?.GetLinkDocument()?.GetElement(lr.LinkedElementId);
            return le == null ? null : ViewAlignService.Direction(le, tr);
        }

        /// <summary>Направление элемента в плане, центр поворота и шаг: труба — параллельно оси (180°); семейство — ось X семейства вдоль или поперёк оси (90°).</summary>
        static bool Axis(Element e, out XYZ dir, out XYZ pivot, out double step)
        {
            dir = null; pivot = null; step = Math.PI;
            if (e.Location is LocationCurve lc && lc.Curve is Line l)
            {
                var d = new XYZ(l.Direction.X, l.Direction.Y, 0);
                if (d.GetLength() < 1e-3) return false;                         // вертикальный (стояк)
                dir = d.Normalize();
                XYZ p0 = l.GetEndPoint(0), p1 = l.GetEndPoint(1);
                pivot = (p0 + p1) / 2;
                if (e is MEPCurve mc)                                           // подключён одним концом — вокруг него, соединение сохраняется
                    try
                    {
                        bool c0 = false, c1 = false;
                        foreach (Connector c in mc.ConnectorManager.Connectors)
                        {
                            if (!c.IsConnected) continue;
                            if (c.Origin.DistanceTo(p0) < c.Origin.DistanceTo(p1)) c0 = true; else c1 = true;
                        }
                        if (c0 && !c1) pivot = p0;
                        else if (c1 && !c0) pivot = p1;
                    }
                    catch { }
                return true;
            }
            if (e.Location is LocationPoint lp)
            {
                XYZ d = null;
                if (e is FamilyInstance fi)
                    try { var bx = fi.GetTransform().BasisX; d = new XYZ(bx.X, bx.Y, 0); } catch { }
                if (d == null || d.GetLength() < 1e-3) d = ViewAlignService.Direction(e);
                if (d == null || d.GetLength() < 1e-3) return false;
                dir = d.Normalize(); pivot = lp.Point; step = Math.PI / 2;
                return true;
            }
            return false;
        }
    }
}
