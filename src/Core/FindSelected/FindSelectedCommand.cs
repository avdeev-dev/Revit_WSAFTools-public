using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities
{
    /// <summary>«Найти выбранное»: зум активного вида (не переключая вид) к выделенным элементам, в т.ч. к элементам связей.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class FindSelectedCommand : IExternalCommand
    {
        const string Title = "Найти выбранное";

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var uidoc = data.Application.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null) return Result.Cancelled;
            try
            {
                var view = doc.ActiveView;
                var ids = uidoc.Selection.GetElementIds().ToList();
                // выделенные элементы связей (Tab по связи) — через ссылки
                var refs = new List<Reference>();
                try { refs = uidoc.Selection.GetReferences().Where(r => r != null && r.LinkedElementId != ElementId.InvalidElementId).ToList(); } catch { }
                if (ids.Count == 0 && refs.Count == 0)
                {
                    TaskDialog.Show(Title, "Выделите элемент (или несколько) и нажмите кнопку снова — вид приблизится к ним.");
                    return Result.Cancelled;
                }

                double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
                int found = 0;
                void Add(BoundingBoxXYZ bb, Transform t)
                {
                    if (bb == null) return;
                    var tr = bb.Transform ?? Transform.Identity;
                    if (t != null) tr = t.Multiply(tr);
                    foreach (double px in new[] { bb.Min.X, bb.Max.X })
                        foreach (double py in new[] { bb.Min.Y, bb.Max.Y })
                            foreach (double pz in new[] { bb.Min.Z, bb.Max.Z })
                            {
                                var p = tr.OfPoint(new XYZ(px, py, pz));
                                x0 = Math.Min(x0, p.X); y0 = Math.Min(y0, p.Y); z0 = Math.Min(z0, p.Z);
                                x1 = Math.Max(x1, p.X); y1 = Math.Max(y1, p.Y); z1 = Math.Max(z1, p.Z);
                            }
                    found++;
                }
                foreach (var id in ids)
                {
                    var e = doc.GetElement(id);
                    if (e == null) continue;
                    BoundingBoxXYZ bb = null;
                    try { bb = e.get_BoundingBox(view); } catch { }
                    if (bb == null) try { bb = e.get_BoundingBox(null); } catch { }
                    Add(bb, null);
                }
                foreach (var r in refs)
                {
                    if (!(doc.GetElement(r.ElementId) is RevitLinkInstance li)) continue;
                    var le = li.GetLinkDocument()?.GetElement(r.LinkedElementId);
                    if (le == null) continue;
                    BoundingBoxXYZ bb = null;
                    try { bb = le.get_BoundingBox(null); } catch { }
                    Add(bb, li.GetTotalTransform());
                }

                var uiview = uidoc.GetOpenUIViews().FirstOrDefault(v => v.ViewId == view.Id);
                bool zoomable = uiview != null && !(view is ViewSheet) && !(view is ViewSchedule) && view.ViewType != ViewType.ProjectBrowser;
                if (found == 0 || !zoomable)
                {
                    // нет габарита или вид без масштабирования — стандартный «Показать» Revit
                    if (ids.Count > 0) uidoc.ShowElements(ids);
                    return Result.Succeeded;
                }

                // запас вокруг: 25 % габарита, но не меньше 1 м — чтобы было видно окружение
                double pad = Math.Max(U.Mm(1000), 0.25 * Math.Max(x1 - x0, Math.Max(y1 - y0, z1 - z0)));
                var a = new XYZ(x0 - pad, y0 - pad, z0 - pad);
                var b = new XYZ(x1 + pad, y1 + pad, z1 + pad);
                uiview.ZoomAndCenterRectangle(a, b);
                try { if (ids.Count > 0) uidoc.Selection.SetElementIds(ids); } catch { }
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show(Title + " — ошибка", ex.ToString());
                return Result.Failed;
            }
        }
    }
}
