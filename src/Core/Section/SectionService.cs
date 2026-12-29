using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using VKiPT.Utilities.Documentation;

namespace VKiPT.Utilities
{
    /// <summary>Настройки связи для разреза.</summary>
    public class SectionLinkRow
    {
        public string TypeName = "";
        public bool Hide, Halftone, HideGrids, Arch, Mep;
    }

    public class SectionOptions
    {
        public ElementId SectionTypeId = ElementId.InvalidElementId;
        public string NameMask = "Разрез {n}";
        public ElementId TemplateId = ElementId.InvalidElementId;
        public int Scale = 50;
        public double BottomMm = -500, TopMm = 4000, DepthMm = 1000;
        public bool Flip, Open = true;
        public string GroupParam = "SMNX_Группа вида", GroupValue = "", SetParam = "SMNX_Комплект", SetValue = "";
        public List<SectionLinkRow> Links = new List<SectionLinkRow>();
        public List<WorksetId> HideWorksets = new List<WorksetId>();
        public bool HideMarks;                       // разрезы, фасады, выноски, высотные отметки
        public bool Measure, ToCeiling, MeasureHost;
        public int MeasureMode;                      // 0 — размер Revit, если возможно, иначе линия с текстом; 1 — всегда линия с текстом
        public ElementId TextTypeId = ElementId.InvalidElementId;
        public GraphicsStyle LineStyle;
        public string TextMask = "{h}";
    }

    public class SectionResult
    {
        public ViewSection View;
        public List<string> Log = new List<string>();
        public List<LinkInfo> GridLinks = new List<LinkInfo>();
    }

    public static class SectionService
    {
        static readonly BuiltInCategory[] MepCats =
        {
            BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_DuctCurves, BuiltInCategory.OST_CableTray,
            BuiltInCategory.OST_Conduit, BuiltInCategory.OST_FlexPipeCurves, BuiltInCategory.OST_FlexDuctCurves,
            BuiltInCategory.OST_PipeFitting, BuiltInCategory.OST_DuctFitting, BuiltInCategory.OST_CableTrayFitting,
            BuiltInCategory.OST_PipeAccessory, BuiltInCategory.OST_DuctAccessory,
            BuiltInCategory.OST_PipeInsulations, BuiltInCategory.OST_DuctInsulations
        };

        static readonly BuiltInCategory[] MarkCats =
        {
            BuiltInCategory.OST_Sections, BuiltInCategory.OST_Elev, BuiltInCategory.OST_Callouts, BuiltInCategory.OST_SpotElevations
        };

        // ------------------------------------------------------------ имя

        public static string MakeName(Document doc, string mask, ViewPlan plan, ElementId exclude = null)
        {
            var taken = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                .Where(v=>exclude==null||v.Id!=exclude).Select(v=>v.Name).ToList();
            mask=string.IsNullOrWhiteSpace(mask)?"Разрез {n}":mask;
            string date=DateTime.Now.ToString("dd.MM.yyyy");
            string Fill(int n)=>mask.Replace("{n}",n.ToString()).Replace("{level}",plan.GenLevel?.Name??"")
                .Replace("{view}",plan.Name).Replace("{date}",date);
            return SectionNames.Unique(taken,mask,Fill);
        }

        // ------------------------------------------------------------ построение

        public static SectionResult Create(UIDocument uidoc, ViewPlan plan, XYZ p1, XYZ p2, SectionOptions o)
        {
            XYZ a = new XYZ(p1.X, p1.Y, 0), b = new XYZ(p2.X, p2.Y, 0);
            if (o.Flip) { var tmp = a; a = b; b = tmp; }
            double L = a.DistanceTo(b);
            if (L < U.Mm(100)) throw new InvalidOperationException("Точки слишком близко друг к другу.");

            XYZ dir = (b - a).Normalize();
            var t = Transform.Identity;
            t.Origin = (a + b) / 2;
            t.BasisX = dir;
            t.BasisY = XYZ.BasisZ;
            t.BasisZ = dir.CrossProduct(XYZ.BasisZ);      // вид смотрит в сторону −BasisZ
            double lvl = plan.GenLevel?.ProjectElevation ?? 0;
            var box = new BoundingBoxXYZ
            {
                Transform = t,
                Min = new XYZ(-L / 2, lvl + U.Mm(o.BottomMm), -U.Mm(o.DepthMm)),
                Max = new XYZ(L / 2, lvl + U.Mm(o.TopMm), 0)
            };

            return CreateBox(uidoc,plan,box,o);
        }

        internal static SectionResult CreateBox(UIDocument uidoc,ViewPlan plan,BoundingBoxXYZ box,SectionOptions o)
        {
            Document doc=uidoc.Document;
            if(doc==null||!doc.IsValidObject||doc.IsReadOnly||doc.IsModifiable||uidoc.Application.ActiveUIDocument?.Document!=doc||plan==null||!plan.IsValidObject||plan.IsTemplate||doc.ActiveView?.Id!=plan.Id)
                throw new InvalidOperationException("Активный документ или план изменился. Откройте редактируемый план и повторите команду.");
            if(o==null||!(doc.GetElement(o.SectionTypeId) is ViewFamilyType type)||type.ViewFamily!=ViewFamily.Section)
                throw new InvalidOperationException("Выбранный тип разреза недоступен. Выберите его заново.");
            var r=new SectionResult();
            Transform t=box.Transform;
            var links = LinkService.ReadLinks(doc, LinkSettings.Load());
            LinkInfo Find(SectionLinkRow row) => links.FirstOrDefault(l => l.TypeName == row.TypeName);

            using (var tr = new Transaction(doc, "Построение разреза"))
            {
                if(tr.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать создание разреза.");
                var guard=ModelEditSafety.Attach(tr);

                var v = ViewSection.CreateSection(doc, o.SectionTypeId, box);
                r.View = v;
                v.Name = MakeName(doc, o.NameMask, plan, v.Id);   // собственное временное имя нового разреза не считаем занятым

                void SetText(string param, string value)
                {
                    if (string.IsNullOrWhiteSpace(param)) return;
                    var p = v.LookupParameter(param);
                    if (p == null) { r.Log.Add($"У вида нет параметра «{param}»."); return; }
                    if (p.IsReadOnly || p.StorageType != StorageType.String) { r.Log.Add($"Параметр «{param}» нельзя заполнить."); return; }
                    if(!p.Set(value??"")&&p.AsString()!=(value??""))r.Log.Add($"Revit не подтвердил запись параметра «{param}».");
                }
                SetText(o.GroupParam, o.GroupValue);
                SetText(o.SetParam, o.SetValue);

                if (o.TemplateId != ElementId.InvalidElementId)
                {
                    try { v.ViewTemplateId = o.TemplateId; }
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                    catch (Exception ex) { r.Log.Add("Шаблон вида не применён: " + ex.Message); }
                }
                try { if (o.Scale > 0) v.Scale = o.Scale; } catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; } catch (Exception ex) { r.Log.Add("Масштаб не изменён: "+ex.Message); }

                // --- видимость
                foreach (var row in o.Links)
                {
                    var li = Find(row);
                    if (li == null) continue;
                    foreach (var inst in li.Instances)
                    {
                        try
                        {
                            if (row.Hide && inst.CanBeHidden(v) && !inst.IsHidden(v)) v.HideElements(new List<ElementId> { inst.Id });
                            if (row.Halftone && !row.Hide)
                            {
                                var ogs = v.GetElementOverrides(inst.Id);
                                ogs.SetHalftone(true);
                                v.SetElementOverrides(inst.Id, ogs);
                            }
                        }
                        catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                        catch (Exception ex) { r.Log.Add($"«{li.TypeName}»: {ex.Message}"); }
                    }
                    if (row.HideGrids && !row.Hide) r.GridLinks.Add(li);
                }
                foreach (var ws in o.HideWorksets)
                {
                    try { v.SetWorksetVisibility(ws, WorksetVisibility.Hidden); }
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                    catch (Exception ex) { r.Log.Add("Рабочий набор не скрыт: " + ex.Message); }
                }
                if (o.HideMarks)
                    foreach (var bic in MarkCats)
                    {
                        try
                        {
                            var id = new ElementId(bic);
                            if (v.CanCategoryBeHidden(id)) v.SetCategoryHidden(id, true);
                        }
                        catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                        catch (Exception ex) { r.Log.Add("Категория не скрыта: " + ex.Message); }
                    }

                doc.Regenerate();

                // --- расстояние от самого низкого элемента до пола/потолка АР
                if (o.Measure)
                {
                    var measureLog=new List<string>();
                    using(var sub=new SubTransaction(doc))
                    {
                        if(sub.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать измерение.");
                        try { Measure(doc,v,t,box,o,links,measureLog); }
                        catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
                        catch(Exception ex)
                        {
                            if(sub.RollBack()!=TransactionStatus.RolledBack)throw new InvalidOperationException("Не удалось отменить измерение.");
                            r.Log.Add("Расстояние не определено: "+ex.Message);
                        }
                        if(sub.GetStatus()==TransactionStatus.Started)
                        {
                            if(sub.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил запись измерения.");
                            r.Log.AddRange(measureLog);
                        }
                    }
                }
                if(tr.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил создание разреза. "+guard.Reason);
            }
            if(r.View==null||!r.View.IsValidObject)throw new InvalidOperationException("Созданный разрез недоступен.");
            r.Log.Insert(0, $"Создан разрез «{r.View.Name}», масштаб 1:{r.View.Scale}.");
            return r;
        }

        // ------------------------------------------------------------ измерение

        static List<Solid> Solids(Element e, bool refs = false)
        {
            var list = new List<Solid>();
            void Walk(GeometryElement ge)
            {
                if (ge == null) return;
                foreach (GeometryObject g in ge)
                {
                    if (g is Solid s && s.Faces.Size > 0 && s.Volume > 1e-9) list.Add(s);
                    else if (g is GeometryInstance gi) Walk(gi.GetInstanceGeometry());
                }
            }
            try { Walk(e.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine, ComputeReferences = refs })); } catch { }
            return list;
        }

        static bool InVolume(Box hb, Transform t, BoundingBoxXYZ box)
        {
            Transform inv = t.Inverse;
            double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
            foreach (double x in new[] { hb.MinX, hb.MaxX })
                foreach (double y in new[] { hb.MinY, hb.MaxY })
                    foreach (double z in new[] { hb.MinZ, hb.MaxZ })
                    {
                        XYZ p = inv.OfPoint(new XYZ(x, y, z));
                        x0 = Math.Min(x0, p.X); x1 = Math.Max(x1, p.X);
                        y0 = Math.Min(y0, p.Y); y1 = Math.Max(y1, p.Y);
                        z0 = Math.Min(z0, p.Z); z1 = Math.Max(z1, p.Z);
                    }
            return x1 >= box.Min.X && x0 <= box.Max.X && y1 >= box.Min.Y && y0 <= box.Max.Y && z1 >= box.Min.Z && z0 <= box.Max.Z;
        }

        /// <summary>Точка в объёме разреза над элементом: центр пересечения габарита элемента с объёмом.</summary>
        static XYZ CenterInVolume(Box hb, Transform t, BoundingBoxXYZ box)
        {
            Transform inv = t.Inverse;
            var pts = new List<XYZ>();
            foreach (double x in new[] { hb.MinX, hb.MaxX })
                foreach (double y in new[] { hb.MinY, hb.MaxY })
                    pts.Add(inv.OfPoint(new XYZ(x, y, hb.MinZ)));
            double lx0 = Math.Max(box.Min.X, pts.Min(p => p.X)), lx1 = Math.Min(box.Max.X, pts.Max(p => p.X));
            double lz0 = Math.Max(box.Min.Z, pts.Min(p => p.Z)), lz1 = Math.Min(box.Max.Z, pts.Max(p => p.Z));
            return t.OfPoint(new XYZ((lx0 + lx1) / 2, 0, (lz0 + lz1) / 2));
        }

        static void Measure(Document doc, ViewSection v, Transform t, BoundingBoxXYZ box, SectionOptions o,
                            List<LinkInfo> links, List<string> log)
        {
            // источники инженерии и АР
            var mepSrc = new List<ModelSource>();
            var archSrc = new List<ModelSource>();
            if (o.MeasureHost) mepSrc.Add(new ModelSource { Key = ModelSource.HostKey, DisplayName = doc.Title, Doc = doc, Transform = Transform.Identity, IsHost = true });
            foreach (var row in o.Links)
            {
                var li = links.FirstOrDefault(l => l.TypeName == row.TypeName);
                if (li == null) continue;
                foreach (var inst in li.Instances)
                {
                    var ld = inst.GetLinkDocument();
                    if (ld == null) continue;
                    var src = new ModelSource { Key = li.TypeName, DisplayName = li.TypeName, Doc = ld, Transform = inst.GetTotalTransform() };
                    if (row.Mep) mepSrc.Add(src);
                    if (row.Arch) archSrc.Add(src);
                }
            }
            if (mepSrc.Count == 0) { log.Add("Расстояние: не выбраны модели с инженерией."); return; }
            if (archSrc.Count == 0) { log.Add("Расстояние: не выбрана связь АР."); return; }

            // инженерные элементы в объёме разреза — от нижнего к верхнему
            var cands = new List<(Element e, ModelSource src, Box hb)>();
            foreach (var src in mepSrc)
                foreach (Element e in new FilteredElementCollector(src.Doc).WherePasses(new ElementMulticategoryFilter(MepCats)).WhereElementIsNotElementType())
                {
                    var bb = e.get_BoundingBox(null);
                    if (bb == null) continue;
                    var hb = Box.FromBoundingBox(bb, src.Transform);
                    if (InVolume(hb, t, box)) cands.Add((e, src, hb));
                }
            if (cands.Count == 0) { log.Add("Расстояние: в объёме разреза нет инженерных элементов выбранных моделей."); return; }

            // перекрытия или потолки АР рядом с разрезом
            var archCat = o.ToCeiling ? BuiltInCategory.OST_Ceilings : BuiltInCategory.OST_Floors;
            var surfaces = new List<SolidItem>();
            var expanded = new BoundingBoxXYZ { Transform = box.Transform, Min = box.Min - new XYZ(U.Mm(500), 20, U.Mm(500)), Max = box.Max + new XYZ(U.Mm(500), 20, U.Mm(500)) };
            foreach (var src in archSrc)
                foreach (Element e in new FilteredElementCollector(src.Doc).OfCategory(archCat).WhereElementIsNotElementType())
                {
                    var bb = e.get_BoundingBox(null);
                    if (bb == null) continue;
                    var hb = Box.FromBoundingBox(bb, src.Transform);
                    if (!InVolume(hb, t, expanded)) continue;
                    var sol = Solids(e);
                    if (sol.Count > 0)
                        surfaces.Add(new SolidItem { Element = e, Src = src, Solids = sol, ToHost = src.Transform, ToLocal = src.Transform.Inverse, B = hb });
                }
            string what = o.ToCeiling ? "потолка" : "пола";
            if (surfaces.Count == 0) { log.Add($"Расстояние: у разреза нет {(o.ToCeiling ? "потолков" : "перекрытий")} в выбранной связи АР."); return; }

            foreach (var c in cands.OrderBy(c => c.hb.MinZ).Take(80))
            {
                XYZ p = CenterInVolume(c.hb, t, box);
                double z0 = c.hb.MinZ;
                SolidItem hitItem = null;
                double top = double.MinValue;
                foreach (var s in surfaces)
                {
                    if (!s.B.ContainsXY(p.X, p.Y) || s.B.MinZ > z0) continue;
                    foreach (var (sa, sb) in SolidRay.Segments(s, new XYZ(p.X, p.Y, z0 + U.Mm(1)), new XYZ(p.X, p.Y, z0 - 60)))
                    {
                        double hi = Math.Max(sa.Z, sb.Z);
                        if (hi <= z0 + U.Mm(1) && hi > top) { top = hi; hitItem = s; }
                    }
                }

                double dist; bool below = true;
                if (hitItem == null && o.ToCeiling)
                {
                    // элемент ниже потолка: ищем потолок над ним
                    double low = double.MaxValue;
                    foreach (var s in surfaces)
                    {
                        if (!s.B.ContainsXY(p.X, p.Y) || s.B.MaxZ < z0) continue;
                        foreach (var (sa, sb) in SolidRay.Segments(s, new XYZ(p.X, p.Y, z0), new XYZ(p.X, p.Y, z0 + 30)))
                        {
                            double lo = Math.Min(sa.Z, sb.Z);
                            if (lo >= z0 && lo < low) { low = lo; hitItem = s; }
                        }
                    }
                    if (hitItem == null) continue;
                    top = low; below = false;
                }
                if (hitItem == null) continue;
                dist = Math.Abs(z0 - top);
                if (below && dist < U.Mm(10)) continue;   // лежит на перекрытии — берём следующий

                string cat = c.e.Category?.Name ?? "";
                int mm = (int)Math.Round(U.ToMm(dist));
                string text = (o.TextMask ?? "{h}").Replace("{h}", mm.ToString());
                if (!below) text = "−" + text;
                log.Add($"Самый низкий элемент: {cat}, ID {c.e.Id.Value} ({c.src.DisplayName}); " +
                        (below ? $"до {what}: {mm} мм." : $"висит ниже потолка на {mm} мм."));
                Annotate(doc, v, new XYZ(p.X, p.Y, z0), new XYZ(p.X, p.Y, top), c.e, c.src, hitItem, below, text, o, log);
                return;
            }
            log.Add($"Расстояние: под инженерными элементами разреза не найден {(o.ToCeiling ? "потолок" : "пол")} связи АР.");
        }

        // ------------------------------------------------------------ подпись на разрезе

        static void Annotate(Document doc, ViewSection v, XYZ top, XYZ bottom, Element el, ModelSource elSrc, SolidItem surf,
                             bool below, string text, SectionOptions o, List<string> log)
        {
            XYZ n = v.ViewDirection, O = v.Origin;
            XYZ P(XYZ p) => p - n * (p - O).DotProduct(n);
            XYZ A = P(top), B = P(bottom);
            if (A.DistanceTo(B) < U.Mm(1)) { log.Add("Расстояние слишком мало для подписи."); return; }

            // 1. Настоящий размер Revit — если у обоих элементов есть плоские горизонтальные грани
            if (o.MeasureMode == 0)
            {
                try
                {
                    // низ элемента — всегда низ (и для пола, и для потолка над элементом)
                    Reference r1 = BottomRef(doc, el, elSrc, top.Z, v, out string how);
                    Reference r2 = FaceRef(doc, surf.Element, surf.Src, !below, bottom.Z);
                    if (r1 != null && r2 != null)
                    {
                        using(var attempt=new SubTransaction(doc))
                        {
                            if(attempt.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать размер.");
                            var ra=new ReferenceArray();ra.Append(r1);ra.Append(r2);
                            var dim=doc.Create.NewDimension(v,Line.CreateBound(A,B),ra);
                            if(dim==null)throw new InvalidOperationException("Размер не создан.");
                            if(attempt.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил размер.");
                        }
                        log.Add($"Проставлен размер (к {how}).");
                        return;
                    }
                    log.Add(r1 == null
                        ? "Размер поставить не к чему: у элемента нет ни плоского низа, ни вершины торца в самой низкой точке " +
                          "(окружность торца разбита на дуги по бокам) — подписано расстояние."
                        : "Размер поставить не к чему: у пола/потолка нет плоской горизонтальной грани — подписано расстояние.");
                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                catch (Exception ex) { log.Add("Размер не создан (" + ex.Message + ") — подписано расстояние."); }
            }

            // 2. Размерная линия из линий детализации + текст
            double sc = Math.Max(1, v.Scale);
            void DL(XYZ p, XYZ q)
            {
                var dc = doc.Create.NewDetailCurve(v, Autodesk.Revit.DB.Line.CreateBound(p, q));
                if (o.LineStyle != null) dc.LineStyle = o.LineStyle;
            }
            DL(A, B);
            XYZ tick = (v.RightDirection + v.UpDirection).Normalize() * U.Mm(1.5) * sc;
            DL(A - tick, A + tick);
            DL(B - tick, B + tick);
            var opts = new TextNoteOptions(o.TextTypeId) { HorizontalAlignment = HorizontalTextAlignment.Left };
            XYZ mid = (A + B) / 2 + v.RightDirection * U.Mm(1.5) * sc + v.UpDirection * U.Mm(1.5) * sc;
            TextNote.Create(doc, v.Id, mid, text, opts);
        }

        /// <summary>
        /// Ссылка на самую низкую точку элемента для размера:
        /// 1) плоская горизонтальная нижняя грань (воздуховод, лоток);
        /// 2) вершина ребра в самой низкой точке — у трубы это низ окружности торца
        ///    (если Revit разбил окружность на дуги с вершинами сверху и снизу).
        /// Вершины внутри объёма разреза — в приоритете. Для связи — ссылка через экземпляр связи.
        /// </summary>
        static Reference BottomRef(Document hostDoc, Element e, ModelSource src, double lowZ, ViewSection v, out string how)
        {
            how = "нижней грани";
            Reference face = FaceRef(hostDoc, e, src, true, lowZ);
            if (face != null) return face;

            how = "нижней точке торца";
            double tol = U.Mm(2);
            XYZ n = v.ViewDirection, O = v.Origin;
            double depth = U.Mm(1) + Math.Abs((v.CropBox.Max.Z - v.CropBox.Min.Z));
            Reference best = null; double bestScore = double.MaxValue;
            foreach (var s in Solids(e, refs: true))
                foreach (Edge ed in s.Edges)
                {
                    Curve c;
                    try { c = ed.AsCurve(); } catch { continue; }
                    for (int i = 0; i < 2; i++)
                    {
                        XYZ p = src.Transform.OfPoint(c.GetEndPoint(i));
                        if (Math.Abs(p.Z - lowZ) > tol) continue;
                        Reference r;
                        try { r = ed.GetEndPointReference(i); } catch { continue; }
                        if (r == null) continue;
                        // насколько точка «за» плоскостью разреза: 0 — в объёме, больше — дальше
                        double d = -(p - O).DotProduct(n);
                        double score = d >= -tol && d <= depth ? 0 : Math.Min(Math.Abs(d), Math.Abs(d - depth));
                        if (score < bestScore) { bestScore = score; best = r; }
                    }
                }
            if (best == null) return null;
            return LinkRef(hostDoc, best, src);
        }

        static Reference LinkRef(Document hostDoc, Reference r, ModelSource src)
        {
            if (src.IsHost) return r;
            var inst = new FilteredElementCollector(hostDoc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>()
                .FirstOrDefault(i => i.GetLinkDocument()?.Equals(src.Doc) == true && i.GetTotalTransform().Origin.IsAlmostEqualTo(src.Transform.Origin));
            return inst != null ? r.CreateLinkReference(inst) : null;
        }

        /// <summary>Ссылка на плоскую горизонтальную грань элемента (низ — bottom=true) на отметке nearZ; для связи — ссылка через экземпляр связи.</summary>
        static Reference FaceRef(Document hostDoc, Element e, ModelSource src, bool bottom, double nearZ)
        {
            Reference best = null; double bestD = double.MaxValue;
            foreach (var s in Solids(e, refs: true))
                foreach (Face f in s.Faces)
                {
                    if (!(f is PlanarFace pf) || pf.Reference == null) continue;
                    if (bottom ? pf.FaceNormal.Z > -0.999 : pf.FaceNormal.Z < 0.999) continue;
                    double z = src.Transform.OfPoint(pf.Origin).Z;
                    double d = Math.Abs(z - nearZ);
                    if (d < bestD && d < U.Mm(5)) { bestD = d; best = pf.Reference; }
                }
            return best == null ? null : LinkRef(hostDoc, best, src);
        }
    }
}
