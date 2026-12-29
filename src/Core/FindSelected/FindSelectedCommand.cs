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
                var references = new List<Reference>();
                try { references = uidoc.Selection.GetReferences().Where(r => r != null).ToList(); } catch { }
                var refs = references.Where(r => r.LinkedElementId != ElementId.InvalidElementId).ToList();
                // GetElementIds may also contain a selected linked element's parent link instance.
                // Include a whole link only if the user explicitly selected the instance itself.
                var parentLinks = new HashSet<ElementId>(refs.Select(r => r.ElementId));
                var explicitHost = new HashSet<ElementId>(references.Where(r => r.LinkedElementId == ElementId.InvalidElementId).Select(r => r.ElementId));
                var hostIds = ids.Where(id => !parentLinks.Contains(id) || explicitHost.Contains(id))
                    .Concat(explicitHost).Where(id => id != ElementId.InvalidElementId).Distinct().ToList();
                if (hostIds.Count == 0 && refs.Count == 0)
                {
                    TaskDialog.Show(Title, "Выделите элемент (или несколько) и нажмите кнопку снова — вид приблизится к ним.");
                    return Result.Cancelled;
                }

                var uiview = uidoc.GetOpenUIViews().FirstOrDefault(v => v.ViewId == view.Id);
                bool zoomable = uiview != null && !(view is ViewSheet) && !(view is ViewSchedule) && view.ViewType != ViewType.ProjectBrowser;
                if (!zoomable)
                {
                    TaskDialog.Show(Title, "Активный вид не поддерживает приближение к выделению. Откройте план, разрез или 3D-вид.");
                    return Result.Cancelled;
                }
                bool planar = !(view is View3D v3 && v3.IsPerspective);
                var right = planar ? view.RightDirection : XYZ.BasisX;
                var up = planar ? view.UpDirection : XYZ.BasisY;
                var normal = planar ? view.ViewDirection : XYZ.BasisZ;
                var bounds = new FindSelectedBounds();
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
                                bounds.Add(p.DotProduct(right), p.DotProduct(up), p.DotProduct(normal));
                            }
                }
                foreach (var id in hostIds)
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

                if (!bounds.TryGet(U.Mm(1000), planar, out var a, out var b))
                {
                    TaskDialog.Show(Title, "Не удалось определить габариты выделенных элементов на активном виде.");
                    return Result.Cancelled;
                }
                // Zoom within the active viewport; never replace the selection with host IDs,
                // because that discards references to individual linked elements.
                uiview.ZoomAndCenterRectangle(right * a.x + up * a.y + normal * a.z,
                    right * b.x + up * b.y + normal * b.z);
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
