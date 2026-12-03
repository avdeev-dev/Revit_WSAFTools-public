using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using Form = System.Windows.Forms.Form;
using Label = System.Windows.Forms.Label;
using Button = System.Windows.Forms.Button;
using CheckBox = System.Windows.Forms.CheckBox;
using Control = System.Windows.Forms.Control;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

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
                using (var f = new Form
                {
                    Text = Title, Font = new Font("Segoe UI", 9f), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                    StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(440, 252)
                })
                {
                    FormHandle.Ensure(f);
                    f.Controls.Add(new Label { Text = $"Выбрано элементов: {sel.Count}. Угол поворота, °:", Left = 10, Top = 12, Width = 420 });
                    f.Controls.Add(new Label { Text = "по часовой:", Left = 10, Top = 43, Width = 110 });
                    var nCw = new NumericUpDown { Left = 124, Top = 40, Width = 90, Minimum = 0, Maximum = 360, DecimalPlaces = 2, Increment = 5, Value = (decimal)Math.Max(0, Math.Min(360, cw)) };
                    f.Controls.Add(new Label { Text = "против часовой:", Left = 228, Top = 43, Width = 110 });
                    var nCcw = new NumericUpDown { Left = 340, Top = 40, Width = 90, Minimum = 0, Maximum = 360, DecimalPlaces = 2, Increment = 5, Value = (decimal)Math.Max(0, Math.Min(360, ccw)) };
                    if (nCw.Value > 0 && nCcw.Value > 0) nCcw.Value = 0;
                    // заполняется одно поле — второе обнуляется
                    nCw.ValueChanged += (s, e) => { if (nCw.Value > 0) nCcw.Value = 0; };
                    nCcw.ValueChanged += (s, e) => { if (nCcw.Value > 0) nCw.Value = 0; };
                    var cbBranch = new CheckBox { Text = "Поворачивать всё ответвление (присоединённые элементы за выбранными)", Left = 10, Top = 76, Width = 420, Checked = branch };
                    UiTips.New().SetToolTip(cbBranch, "Отмечено — вместе с выбранными поворачиваются присоединённые к ним трубы, фитинги, арматура и приборы дальше по ответвлению. " +
                                                      "Элементы на оси поворота (магистраль) не поворачиваются и не сдвигаются.");
                    f.Controls.Add(new Label
                    {
                        Text = "После «OK» выберите трубу, вокруг оси которой поворачивать (только трубы, присоединённые к выбранным элементам). " +
                               "Направление: если ось направлена «на вас» на текущем виде (стояк на плане) — как видно на экране; иначе — если смотреть " +
                               "от выбранных элементов вдоль выбранной трубы. Уклон трубы учитывается.",
                        Left = 10, Top = 106, Width = 420, Height = 94, ForeColor = SystemColors.GrayText
                    });
                    var ok = new Button { Text = "OK", Left = 250, Top = 212, Width = 86, Height = 30, DialogResult = DialogResult.OK };
                    var cancel = new Button { Text = "Отмена", Left = 344, Top = 212, Width = 86, Height = 30, DialogResult = DialogResult.Cancel };
                    f.Controls.AddRange(new Control[] { nCw, nCcw, cbBranch, ok, cancel });
                    f.AcceptButton = ok; f.CancelButton = cancel;
                    FluentTheme.Apply(f);
                    if (f.ShowDialog(new WindowWrapper(data.Application.MainWindowHandle)) != DialogResult.OK) return Result.Cancelled;
                    cw = (double)nCw.Value; ccw = (double)nCcw.Value; branch = cbBranch.Checked;
                }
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
                                if (rc.Owner != null && selIds.Contains(rc.Owner.Id)) near = c.Origin;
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
                if (branch)
                {
                    var q = new Queue<Element>(sel.Where(e => rot.Contains(e.Id)));
                    var seen = new HashSet<ElementId>(rot) { axisEl.Id };
                    while (q.Count > 0 && rot.Count < 20000)
                    {
                        var e = q.Dequeue();
                        foreach (var nb in Neighbors(e))
                        {
                            if (!seen.Add(nb.Id)) continue;
                            if (AllOnAxis(nb)) continue;       // магистраль и её фитинги на оси — остаются
                            rot.Add(nb.Id);
                            q.Enqueue(nb);
                        }
                    }
                }
                var pinned = rot.Where(id => doc.GetElement(id).Pinned).ToList();
                foreach (var id in pinned) rot.Remove(id);
                if (rot.Count == 0) { TaskDialog.Show(Title, "Нечего поворачивать: выбранные элементы лежат на оси или закреплены."); return Result.Cancelled; }

                // соединения повёрнутых элементов с остальными — проверить после поворота
                var outer = new List<(ElementId a, int ca, ElementId b, int cb)>();
                foreach (var id in rot)
                    foreach (var c in Conns(doc.GetElement(id)))
                        if (c.IsConnected)
                            foreach (Connector rc in c.AllRefs)
                                if (IsPhysical(rc) && rc.Owner.Id != id && !rot.Contains(rc.Owner.Id)) outer.Add((id, c.Id, rc.Owner.Id, rc.Id));

                int broken = 0;
                var brokenIds = new HashSet<ElementId>();
                using (var tr = new Transaction(doc, Title))
                {
                    tr.Start();
                    ElementTransformUtils.RotateElements(doc, rot, axis, ang);
                    doc.Regenerate();
                    foreach (var o in outer)
                    {
                        var ca = Find(doc.GetElement(o.a), o.ca); var cb = Find(doc.GetElement(o.b), o.cb);
                        if (ca == null || cb == null || ca.Origin.DistanceTo(cb.Origin) > tol) { broken++; brokenIds.Add(o.a); brokenIds.Add(o.b); }
                    }
                    tr.Commit();
                }
                try { uidoc.Selection.SetElementIds(brokenIds.Count > 0 ? brokenIds.ToList() : rot.ToList()); } catch { }

                var td = new TaskDialog(Title)
                {
                    MainInstruction = $"Повёрнуто элементов: {rot.Count} на {Math.Abs(deg):0.##}° {(deg > 0 ? "по часовой" : "против часовой")}",
                    MainContent = $"Ось — {axisEl.Name} (ID {axisEl.Id.Value}), направление — {how}." +
                                  (Math.Abs(d.Z) > 1e-6 && Math.Abs(d.Z) < 0.999 ? $" Уклон оси учтён ({Math.Abs(d.Z) / Math.Sqrt(Math.Max(1e-12, 1 - d.Z * d.Z)) * 1000:0.#} ‰)." : "") +
                                  (pinned.Count > 0 ? $"\nЗакреплённые элементы не повёрнуты: {pinned.Count}." : "") +
                                  (broken > 0
                                      ? $"\n\nСоединения с неповёрнутыми элементами разошлись: {broken} — элементы выделены. Возможно, ответвление снова присоединено к магистрали " +
                                        "в другом месте или не отмечено «всё ответвление». Отмените (Ctrl+Z) или поправьте вручную."
                                      : "\nСоединения не нарушены."),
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
            ConnectorManager cm = null;
            try { cm = (e as MEPCurve)?.ConnectorManager ?? (e as FamilyInstance)?.MEPModel?.ConnectorManager; } catch { }
            if (cm == null) yield break;
            foreach (Connector c in cm.Connectors)
                if (c.ConnectorType == ConnectorType.End || c.ConnectorType == ConnectorType.Curve || c.ConnectorType == ConnectorType.Physical) yield return c;
        }

        static bool IsPhysical(Connector r) =>
            r != null && r.Owner != null && !(r.Owner is MEPSystem) && r.ConnectorType != ConnectorType.Logical;

        static IEnumerable<Element> Neighbors(Element e)
        {
            foreach (var c in Conns(e))
            {
                if (!c.IsConnected) continue;
                foreach (Connector r in c.AllRefs)
                    if (IsPhysical(r) && r.Owner.Id != e.Id) yield return r.Owner;
            }
        }

        static Connector Find(Element e, int id)
        {
            if (e == null) return null;
            foreach (var c in Conns(e)) if (c.Id == id) return c;
            return null;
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
