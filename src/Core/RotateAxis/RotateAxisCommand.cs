using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using System.Windows;
using System.Windows.Controls;
using WpfGrid = System.Windows.Controls.Grid;

namespace VKiPT.Utilities
{
    /// <summary>
    /// «Поворот элемента по оси»: выбранные элементы (например, тройник с трубой ответвления) поворачиваются на заданный угол
    /// вокруг оси присоединённой трубы (с её уклоном). Ось не смещается, соединения между повёрнутыми элементами сохраняются;
    /// по желанию поворачивается всё ответвление за выбранными элементами, магистраль (элементы на оси) остаётся на месте.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class RotateAxisCommand : IExternalCommand
    {
        const string Title = "Поворот элемента по оси";
        static string Ini => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "rotate_axis.ini");
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            UIDocument uidoc = data.Application.ActiveUIDocument;
            Document doc = uidoc?.Document;
            if (doc == null) return Result.Cancelled;
            try
            {
                // 1. выбранные элементы (с соединителями)
                var sel = uidoc.Selection.GetElementIds().Select(doc.GetElement).Where(e => e != null && Conns(e).Any()).ToList();
                if (sel.Count == 0)
                {
                    try
                    {
                        var refs = uidoc.Selection.PickObjects(ObjectType.Element, new ConnFilter(), "Поворот по оси: выберите элементы (тройник, трубы ответвления…) и нажмите «Готово»");
                        sel = refs.Select(r => doc.GetElement(r)).Where(e => e != null).ToList();
                    }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
                    if (sel.Count == 0) return Result.Cancelled;
                }

                // 2. угол
                double cw = 0, ccw = 0; bool branch = true;
                try
                {
                    if (File.Exists(Ini))
                    {
                        var p = File.ReadAllText(Ini).Split('|');
                        if (p.Length >= 3) { double.TryParse(p[0], NumberStyles.Float, Inv, out cw); double.TryParse(p[1], NumberStyles.Float, Inv, out ccw); branch = p[2] == "1"; }
                    }
                }
                catch { }
                var dialog=new FluentDialog(data.Application.MainWindowHandle,Title,720,540,540,420);
                var body=new StackPanel();
                body.Children.Add(dialog.Text($"Выбрано элементов: {sel.Count}. Угол поворота, °",15));
                var grid=new WpfGrid();
                grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition());
                var cwPanel=new StackPanel();var ccwPanel=new StackPanel();
                var nCw=new FluentNumberField(dialog,cwPanel,"По часовой",cw,0,360,2);
                var nCcw=new FluentNumberField(dialog,ccwPanel,"Против часовой",ccw,0,360,2);
                WpfGrid.SetColumn(ccwPanel,1);grid.Children.Add(cwPanel);grid.Children.Add(ccwPanel);
                if(nCw.TryRead(out var initialCw)&&initialCw>0)nCcw.Box.Text="0";
                else if(nCcw.TryRead(out var initialCcw)&&initialCcw>0)nCw.Box.Text="0";
                nCw.Box.TextChanged+=(s,e)=>{if(nCw.TryRead(out var v)&&v>0)nCcw.Box.Text="0";};
                nCcw.Box.TextChanged+=(s,e)=>{if(nCcw.TryRead(out var v)&&v>0)nCw.Box.Text="0";};
                body.Children.Add(grid);
                var cbBranch=dialog.Check("",branch);cbBranch.Content=dialog.Text("Поворачивать всё ответвление (присоединённые элементы за выбранными)");cbBranch.ToolTip="Отмечено — вместе с выбранными поворачиваются присоединённые к ним трубы, фитинги, арматура и приборы дальше по ответвлению. Элементы на оси поворота (магистраль) не поворачиваются и не сдвигаются.";
                body.Children.Add(cbBranch);
                body.Children.Add(dialog.Panel(dialog.Text("После подтверждения выберите трубу, вокруг оси которой поворачивать (только трубы, присоединённые к выбранным элементам). Направление: если ось направлена «на вас» на текущем виде (стояк на плане) — как видно на экране; иначе — если смотреть от выбранных элементов вдоль выбранной трубы. Уклон трубы учитывается.",12,dialog.Muted)));
                dialog.SetBody(dialog.Scroll(body));
                dialog.SetActions("Продолжить",()=>{
                    if(!nCw.Validate(dialog,out var vCw)||!nCcw.Validate(dialog,out var vCcw))return false;
                    cw=vCw;ccw=vCcw;branch=cbBranch.IsChecked==true;
                    if(cw>0)ccw=0;else if(ccw>0)cw=0;
                    return true;
                });
                if(dialog.ShowDialog()!=true)return Result.Cancelled;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Ini));
                    File.WriteAllText(Ini, string.Join("|", cw.ToString(Inv), ccw.ToString(Inv), branch ? "1" : "0"));
                }
                catch { }
                double deg = cw > 0 ? cw : -ccw;
                if (Math.Abs(deg) < 1e-9) { TaskDialog.Show(Title, "Угол не задан."); return Result.Cancelled; }

                // 3. ось — присоединённая труба
                var selIds = new HashSet<ElementId>(sel.Select(e => e.Id));
                var allowed = new HashSet<ElementId>();
                foreach (var e in sel)
                {
                    if (e is MEPCurve && e.Location is LocationCurve lc0 && lc0.Curve is Line) allowed.Add(e.Id);
                    foreach (var nb in Neighbors(e))
                        if (nb is MEPCurve && nb.Location is LocationCurve lc && lc.Curve is Line) allowed.Add(nb.Id);
                }
                if (allowed.Count == 0) { TaskDialog.Show(Title, "К выбранным элементам не присоединена ни одна прямая труба (воздуховод, лоток) — ось выбрать не из чего."); return Result.Cancelled; }
                MEPCurve axisEl;
                try
                {
                    var r = uidoc.Selection.PickObject(ObjectType.Element, new IdFilter(allowed), "Выберите трубу — ось поворота (только присоединённые к выбранным элементам)");
                    axisEl = doc.GetElement(r) as MEPCurve;
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
                if (axisEl == null) return Result.Cancelled;
                var axisLine = (Line)((LocationCurve)axisEl.Location).Curve;
                XYZ a0 = axisLine.GetEndPoint(0), a1 = axisLine.GetEndPoint(1), d = axisLine.Direction;

                // направление взгляда: ось «на зрителя» на виде — по экрану; иначе — от выбранных элементов вдоль трубы
                XYZ v; string how;
                var vd = doc.ActiveView?.ViewDirection != null ? doc.ActiveView.ViewDirection.Negate() : null;
                if (vd != null && Math.Abs(d.DotProduct(vd)) > 0.7) { v = d.DotProduct(vd) > 0 ? d : d.Negate(); how = "как видно на текущем виде"; }
                else
                {
                    // конец трубы-оси, присоединённый к выбранным элементам
                    XYZ near = null;
                    foreach (var c in Conns(axisEl))
                        if (c.IsConnected)
                            foreach (Connector rc in c.AllRefs)
                                if (IsPhysical(rc) && selIds.Contains(rc.Owner.Id) && c.IsConnectedTo(rc)) near = c.Origin;
                    if (near == null && selIds.Contains(axisEl.Id))
                    {
                        // ось — сама выбранная труба: от её конца, присоединённого к другим выбранным, иначе от начала
                        near = a0;
                    }
                    if (near == null)
                    {
                        var cen = Centroid(sel);
                        near = cen.DistanceTo(a0) <= cen.DistanceTo(a1) ? a0 : a1;
                    }
                    v = near.DistanceTo(a0) <= near.DistanceTo(a1) ? d : d.Negate();
                    how = "если смотреть от выбранных элементов вдоль трубы";
                }
                // по часовой (как видит смотрящий вдоль v) = положительный поворот вокруг v
                double ang = deg * Math.PI / 180.0;
                var axis = Line.CreateBound(a0, a0 + v);

                // 4. что поворачивать
                double tol = U.Mm(1);
                bool OnAxis(XYZ p) => p.Subtract(a0).CrossProduct(d).GetLength() <= tol;
                bool AllOnAxis(Element e) { var cs = Conns(e).ToList(); return cs.Count > 0 && cs.All(c => OnAxis(c.Origin)); }
                var rot = new HashSet<ElementId>();
                foreach (var e in sel) if (e.Id != axisEl.Id && !(e is MEPCurve && AllOnAxis(e))) rot.Add(e.Id);
                if (rot.Count > 20000)
                    throw new InvalidOperationException("Слишком много элементов для безопасной проверки. Поворот отменён.");
                if (branch)
                {
                    var q = new Queue<Element>(sel.Where(e => rot.Contains(e.Id)));
                    var seen = new HashSet<ElementId>(rot) { axisEl.Id };
                    while (q.Count > 0)
                    {
                        var e = q.Dequeue();
                        foreach (var nb in Neighbors(e))
                        {
                            if (!seen.Add(nb.Id)) continue;
                            if (AllOnAxis(nb)) continue;       // магистраль и её фитинги на оси — остаются
                            if (rot.Count >= 20000)
                                throw new InvalidOperationException("Ответвление превышает 20000 элементов. Поворот отменён до изменения модели.");
                            rot.Add(nb.Id);
                            q.Enqueue(nb);
                        }
                    }
                }
                var pinned = rot.Where(id => doc.GetElement(id).Pinned).ToList();
                foreach (var id in pinned) rot.Remove(id);
                if (rot.Count == 0) { TaskDialog.Show(Title, "Нечего поворачивать: выбранные элементы лежат на оси или закреплены."); return Result.Cancelled; }

                // Проверяем все реальные связи (внутренние и внешние), а не только совпадение координат.
                // Объединение транзакций позволяет откатить также изменения, возникающие при Commit.
                var topology = ConnectorTopologySnapshot.Capture(doc, rot);
                using (var group = new TransactionGroup(doc, Title))
                {
                    if (group.Start() != TransactionStatus.Started)
                        throw new InvalidOperationException("Не удалось начать поворот.");
                    using (var tr = new Transaction(doc, Title))
                    {
                        if (tr.Start() != TransactionStatus.Started)
                            throw new InvalidOperationException("Не удалось начать транзакцию поворота.");
                        var guard = ModelEditSafety.Attach(tr);
                        ElementTransformUtils.RotateElements(doc, rot, axis, ang);
                        doc.Regenerate();
                        topology.Verify(doc);
                        if (tr.Commit() != TransactionStatus.Committed)
                            throw new InvalidOperationException("Revit отменил поворот. " + guard.Reason);
                    }
                    topology.Verify(doc);
                    if (group.Assimilate() != TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit не подтвердил поворот.");
                }
                try { uidoc.Selection.SetElementIds(rot.ToList()); } catch { }

                var td = new TaskDialog(Title)
                {
                    MainInstruction = $"Повёрнуто элементов: {rot.Count} на {Math.Abs(deg):0.##}° {(deg > 0 ? "по часовой" : "против часовой")}",
                    MainContent = $"Ось — {axisEl.Name} (ID {axisEl.Id.Value}), направление — {how}." +
                                  (Math.Abs(d.Z) > 1e-6 && Math.Abs(d.Z) < 0.999 ? $" Уклон оси учтён ({Math.Abs(d.Z) / Math.Sqrt(Math.Max(1e-12, 1 - d.Z * d.Z)) * 1000:0.#} ‰)." : "") +
                                  (pinned.Count > 0 ? $"\nЗакреплённые элементы не повёрнуты: {pinned.Count}." : "") +
                                  "\nСоединения не нарушены.",
                    CommonButtons = TaskDialogCommonButtons.Close
                };
                td.Show();
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show(Title + " — ошибка", ex.ToString());
                return Result.Failed;
            }
        }

        internal static IEnumerable<Connector> Conns(Element e)
        {
            var cm = ConnectorTopologySnapshot.Manager(e);
            if (cm == null) yield break;
            foreach (Connector c in cm.Connectors)
                if (c.ConnectorType == ConnectorType.End || c.ConnectorType == ConnectorType.Curve || c.ConnectorType == ConnectorType.Physical) yield return c;
        }

        static bool IsPhysical(Connector r) =>
            ConnectorTopologySnapshot.Physical(r) && r.Owner != null && !(r.Owner is MEPSystem);

        static IEnumerable<Element> Neighbors(Element e)
        {
            foreach (var c in Conns(e))
            {
                if (!c.IsConnected) continue;
                foreach (Connector r in c.AllRefs)
                    if (IsPhysical(r) && r.Owner.Id != e.Id && c.IsConnectedTo(r)) yield return r.Owner;
            }
        }

        static XYZ Centroid(List<Element> els)
        {
            var pts = els.SelectMany(e => Conns(e).Select(c => c.Origin)).ToList();
            if (pts.Count == 0) return XYZ.Zero;
            return new XYZ(pts.Average(p => p.X), pts.Average(p => p.Y), pts.Average(p => p.Z));
        }

        class ConnFilter : ISelectionFilter
        {
            public bool AllowElement(Element e) => Conns(e).Any();
            public bool AllowReference(Reference r, XYZ p) => false;
        }

        class IdFilter : ISelectionFilter
        {
            readonly HashSet<ElementId> _ids;
            public IdFilter(HashSet<ElementId> ids) { _ids = ids; }
            public bool AllowElement(Element e) => e != null && _ids.Contains(e.Id);
            public bool AllowReference(Reference r, XYZ p) => false;
        }
    }
}
