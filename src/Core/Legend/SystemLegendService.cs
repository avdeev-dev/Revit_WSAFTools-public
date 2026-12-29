using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using VKiPT.Utilities.Documentation;

namespace VKiPT.Utilities
{
    /// <summary>Строка условных обозначений: одна система.</summary>
    public class LegendRow
    {
        public bool Use = true;
        public string Designation = "";      // «В1.5»
        public string Name = "";             // «Система хозяйственно-питьевого водоснабжения…»
        public Color Color = new Color(0, 0, 0);
        public ElementId PatternId = ElementId.InvalidElementId;   // тип линии (InvalidElementId — сплошная)
        public string ColorSource = "";
        public int Pipes;
    }

    public class LegendStyle
    {
        public string Title = "Условные обозначения";
        public string HeaderDesignation = "Обозначение";
        public string HeaderName = "Наименование системы";
        public ElementId TitleTextType, HeaderTextType, BodyTextType;
        public GraphicsStyle FrameStyle, SampleStyle;
        public int ColorMode;                // 0 — подобрать стиль по цвету, иначе переопределить; 1 — всегда переопределять; 2 — только стиль, без переопределений
        public double Col1Mm = 60, Col2Mm = 125, HeaderMm = 15, RowMinMm = 10;
        public bool FitWidth, Group;            // FitWidth — вписать колонки в ширину рамки; иначе ширина как задано
    }

    internal class BodyRow
    {
        public LegendRow R;
        public TextNote Des, Name;
        public bool Below;              // линия-образец под обозначением (обозначение не помещается с линиями по бокам)
    }

    public static class SystemLegendService
    {
        public static readonly string[] DesignationSources = { "Сокращение (тип системы)", "Имя системы", "Имя типа системы" };
        public static readonly string[] NameSources = { "Описание типа системы", "Комментарии к типоразмеру", "Имя типа системы", "Имя системы" };

        // ------------------------------------------------------------ анализ вида

        static string TypeText(Element t, BuiltInParameter bip) =>
            t?.get_Parameter(bip)?.AsString()?.Trim() ?? "";

        static string Read(Document doc, Pipe p, PipingSystemType st, string source)
        {
            switch (source)
            {
                case "Сокращение (тип системы)":
                    string a = TypeText(st, BuiltInParameter.RBS_SYSTEM_ABBREVIATION_PARAM);
                    return a.Length > 0 ? a : InsulationData.ReadText(p, InsulationData.ParamAbbrev, BuiltInParameter.RBS_SYSTEM_ABBREVIATION_PARAM) ?? "";
                case "Имя системы": return p.MEPSystem?.Name ?? InsulationData.ReadText(p, "Имя системы", BuiltInParameter.RBS_SYSTEM_NAME_PARAM) ?? "";
                case "Имя типа системы": return st?.Name ?? "";
                case "Описание типа системы": return TypeText(st, BuiltInParameter.ALL_MODEL_DESCRIPTION);
                case "Комментарии к типоразмеру": return TypeText(st, BuiltInParameter.ALL_MODEL_TYPE_COMMENTS);
                default:   // свой параметр: у типа системы, затем у трубы
                    var par = st?.LookupParameter(source) ?? p.LookupParameter(source);
                    if (par == null) return "";
                    return (par.StorageType == StorageType.String ? par.AsString() : par.AsValueString())?.Trim() ?? "";
            }
        }

        /// <summary>Системы основной модели на виде с цветом и типом линии, как они видны на этом виде.</summary>
        public static List<LegendRow> Analyze(Document doc, View view, string desigSource, string nameSource, List<string> log)
        {
            var pipes = new FilteredElementCollector(doc, view.Id).OfClass(typeof(Pipe)).Cast<Pipe>().ToList();
            log.Add($"Труб основной модели на виде «{view.Name}»: {pipes.Count}.");

            // фильтры вида (или шаблона, если фильтрами управляет шаблон)
            View src = view;
            List<ElementId> filters = Filters(view);
            if (filters.Count == 0 && view.ViewTemplateId != ElementId.InvalidElementId && doc.GetElement(view.ViewTemplateId) is View tmpl)
            { src = tmpl; filters = Filters(tmpl); }
            var pipeCat = new ElementId(BuiltInCategory.OST_PipeCurves);

            var rows = new Dictionary<string, LegendRow>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in pipes)
            {
                var st = doc.GetElement(p.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId() ?? ElementId.InvalidElementId) as PipingSystemType;
                string des = Read(doc, p, st, desigSource);
                if (des.Length == 0) des = st?.Name ?? "<без системы>";
                if (rows.TryGetValue(des, out var ex)) { ex.Pipes++; continue; }

                var row = new LegendRow { Designation = des, Name = Read(doc, p, st, nameSource), Pipes = 1 };
                if (row.Name.Length == 0) row.Name = st?.Name ?? "";

                // цвет: первый подходящий фильтр вида с цветом линий, иначе — графика типа системы
                bool found = false;
                foreach (var fid in filters)
                {
                    try
                    {
                        if (!(doc.GetElement(fid) is ParameterFilterElement pfe) || !pfe.GetCategories().Contains(pipeCat)) continue;
                        if (!src.GetFilterVisibility(fid)) continue;
                        try { if (!src.GetIsFilterEnabled(fid)) continue; } catch { }
                        var ogs = src.GetFilterOverrides(fid);
                        if (!ogs.ProjectionLineColor.IsValid) continue;
                        var ef = pfe.GetElementFilter();
                        if (ef != null && !ef.PassesFilter(p)) continue;
                        row.Color = ogs.ProjectionLineColor;
                        row.PatternId = ogs.ProjectionLinePatternId;
                        row.ColorSource = $"фильтр «{pfe.Name}»";
                        found = true;
                        break;
                    }
                    catch { }
                }
                if (!found && st != null)
                {
                    if (st.LineColor.IsValid) row.Color = st.LineColor;
                    row.PatternId = st.LinePatternId;
                    row.ColorSource = $"тип системы «{st.Name}»";
                }
                rows[des] = row;
            }
            return rows.Values.OrderBy(r => r.Designation, NaturalComparer.Instance).ToList();
        }

        /// <summary>
        /// Системы с нескольких видов — одна строка на обозначение: количество труб суммируется,
        /// цвет — с первого вида; если на других видах цвет другой — это отмечается в «Откуда цвет».
        /// </summary>
        public static List<LegendRow> AnalyzeMany(Document doc, IList<View> views, string desigSource, string nameSource, List<string> log)
        {
            var merged = new Dictionary<string, LegendRow>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();
            foreach (var v in views)
                foreach (var r in Analyze(doc, v, desigSource, nameSource, log))
                {
                    if (!merged.TryGetValue(r.Designation, out var m))
                    {
                        merged[r.Designation] = r;
                        order.Add(r.Designation);
                        continue;
                    }
                    m.Pipes += r.Pipes;
                    if (m.Name.Length == 0) m.Name = r.Name;
                    bool sameColor = m.Color.Red == r.Color.Red && m.Color.Green == r.Color.Green && m.Color.Blue == r.Color.Blue;
                    if (!sameColor && !m.ColorSource.Contains("на других видах"))
                        m.ColorSource += $"; ⚠ на других видах другой цвет ({r.Color.Red},{r.Color.Green},{r.Color.Blue})";
                }
            if (views.Count > 1) log.Add($"Видов: {views.Count}, систем всего: {merged.Count}.");
            return order.Select(k => merged[k]).OrderBy(r => r.Designation, NaturalComparer.Instance).ToList();
        }

        static List<ElementId> Filters(View v)
        {
            try { return v.GetOrderedFilters().ToList(); }
            catch { try { return v.GetFilters().ToList(); } catch { return new List<ElementId>(); } }
        }

        // ------------------------------------------------------------ существующие типы проекта

        public static List<TextNoteType> TextTypes(Document doc) =>
            new FilteredElementCollector(doc).OfClass(typeof(TextNoteType)).Cast<TextNoteType>()
                .OrderBy(t => t.Name, NaturalComparer.Instance).ToList();

        public static double TextSizeMm(TextNoteType t) =>
            U.ToMm(t.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() ?? 0);

        public static List<GraphicsStyle> LineStyles(Document doc)
        {
            var res = new List<GraphicsStyle>();
            Category lines = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
            foreach (Category c in lines.SubCategories)
            {
                var gs = c.GetGraphicsStyle(GraphicsStyleType.Projection);
                if (gs != null) res.Add(gs);
            }
            return res.OrderBy(g => g.Name, NaturalComparer.Instance).ToList();
        }

        static bool SameColor(Color a, Color b) => a.IsValid && b.IsValid && a.Red == b.Red && a.Green == b.Green && a.Blue == b.Blue;

        /// <summary>Существующий стиль линий того же цвета (предпочтительно — с обозначением в имени).</summary>
        static GraphicsStyle MatchStyle(Document doc, LegendRow r)
        {
            Category lines = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
            GraphicsStyle byColor = null;
            foreach (Category c in lines.SubCategories)
            {
                if (!SameColor(c.LineColor, r.Color)) continue;
                var gs = c.GetGraphicsStyle(GraphicsStyleType.Projection);
                if (gs == null) continue;
                bool patOk = r.PatternId == ElementId.InvalidElementId
                    ? (c.GetLinePatternId(GraphicsStyleType.Projection) == LinePatternElement.GetSolidPatternId() ||
                       c.GetLinePatternId(GraphicsStyleType.Projection) == ElementId.InvalidElementId)
                    : c.GetLinePatternId(GraphicsStyleType.Projection) == r.PatternId;
                if (!patOk) continue;
                if (c.Name.IndexOf(r.Designation, StringComparison.OrdinalIgnoreCase) >= 0) return gs;
                byColor = byColor ?? gs;
            }
            return byColor;
        }

        // Snapshot sheet-owned graphics before starting any legend writes. A titleblock's
        // bounding box covers the entire sheet, so it is intentionally excluded. Viewport
        // outline and label outline are separate in the Revit 2024 API.
        static List<(ElementId id, string label, SheetRect rect)> OccupiedSheet(Document doc, ViewSheet sheet)
        {
            var occupied = new List<(ElementId, string, SheetRect)>();
            void Add(Element e, string label, SheetRect rect)
            {
                if (!LegendPlacementGuard.IsReadable(rect))
                    throw new InvalidOperationException($"Не определены границы элемента листа {e.Id.Value} ({label}).");
                occupied.Add((e.Id, label, rect));
            }
            void AddOutline(Viewport v, Outline outline, string label)
            {
                if (outline == null || outline.IsEmpty) return;
                var a = outline.MinimumPoint; var b = outline.MaximumPoint;
                Add(v, label, new SheetRect(a.X, a.Y, b.X, b.Y));
            }
            foreach (ElementId id in sheet.GetAllViewports())
            {
                if (!(doc.GetElement(id) is Viewport v))
                    throw new InvalidOperationException("Не удалось определить видовой экран на листе.");
                AddOutline(v, v.GetBoxOutline(), "видовой экран");
                AddOutline(v, v.GetLabelOutline(), "название вида");
            }
            foreach (Element e in new FilteredElementCollector(doc).OwnedByView(sheet.Id).WhereElementIsNotElementType())
            {
                if (e is Viewport || e.Category?.Id.Value == (long)BuiltInCategory.OST_TitleBlocks) continue;
                // Exclude non-graphical records. Include detail elements, annotation and
                // schedule instances even when their category is not marked Annotation.
                if (!(e is ScheduleSheetInstance || e is TextNote || e is CurveElement || e is Dimension ||
                      e is Group || e is FamilyInstance || e.Category?.CategoryType == CategoryType.Annotation)) continue;
                if (e.IsHidden(sheet)) continue;
                var b = e.get_BoundingBox(sheet);
                if (b == null) continue; // Non-graphical or without displayable bounds on this sheet.
                double l = double.PositiveInfinity, bottom = double.PositiveInfinity, r = double.NegativeInfinity, top = double.NegativeInfinity;
                foreach (double x in new[] { b.Min.X, b.Max.X })
                    foreach (double y in new[] { b.Min.Y, b.Max.Y })
                        foreach (double z in new[] { b.Min.Z, b.Max.Z })
                        {
                            XYZ p = b.Transform.OfPoint(new XYZ(x, y, z));
                            l = Math.Min(l, p.X); bottom = Math.Min(bottom, p.Y);
                            r = Math.Max(r, p.X); top = Math.Max(top, p.Y);
                        }
                Add(e, e.Category?.Name ?? "графика листа", new SheetRect(l, bottom, r, top));
            }
            return occupied;
        }

        // ------------------------------------------------------------ построение таблицы

        public static List<string> Build(Document doc, ViewSheet sheet, XYZ p1, XYZ p2, List<LegendRow> rows, LegendStyle s)
        {
            var log = new List<string>();
            double left = Math.Min(p1.X, p2.X), right = Math.Max(p1.X, p2.X);
            double top = Math.Max(p1.Y, p2.Y), bottom = Math.Min(p1.Y, p2.Y);

            if(rows==null||rows.Count==0||rows.Count>500)throw new InvalidOperationException("Выберите от 1 до 500 строк.");
            if(right-left<U.Mm(30)||top-bottom<U.Mm(10))throw new InvalidOperationException("Выберите достаточную область листа.");
            double c1 = U.Mm(s.Col1Mm), c2 = U.Mm(s.Col2Mm);
            if (s.FitWidth && right - left > U.Mm(30))
            {
                double k = (right - left) / (c1 + c2);
                c1 *= k; c2 *= k;
            }
            double x0 = left, xs = left + c1, x1 = left + c1 + c2;
            double pad = U.Mm(2), gap = U.Mm(1.5), titleGap = U.Mm(4);
            if(c1<=U.Mm(4)||c2<=U.Mm(4)||x1>right+U.Mm(0.1))throw new InvalidOperationException("Таблица шире выбранной области. Увеличьте область или включите подгонку ширины.");
            // Read only: no old or manually placed annotation is ever deleted.
            var occupied = OccupiedSheet(doc, sheet);
            var created = new List<ElementId>();
            var matches=new Dictionary<LegendRow,GraphicsStyle>();
            int overridden = 0, matched = 0;

            using (var t = new Transaction(doc, "Условные обозначения систем"))
            {
                if(t.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать создание обозначений.");
                var safety = ModelEditSafety.Attach(t);

                TextNote Note(string text, ElementId type, double width, HorizontalTextAlignment align)
                {
                    var o = new TextNoteOptions(type) { HorizontalAlignment = align, VerticalAlignment = VerticalTextAlignment.Top };
                    var pos = new XYZ(left, top, 0);
                    TextNote tn;
                    if (width > 0)
                    {
                        double min = TextNote.GetMinimumAllowedWidth(doc, type), max = TextNote.GetMaximumAllowedWidth(doc, type);
                        tn = TextNote.Create(doc, sheet.Id, pos, Math.Max(min, Math.Min(max, width)), text, o);
                    }
                    else tn = TextNote.Create(doc, sheet.Id, pos, text, o);
                    created.Add(tn.Id);
                    return tn;
                }

                // 1. Все тексты — затем одна регенерация и замер
                var title = string.IsNullOrWhiteSpace(s.Title) ? null : Note(s.Title, s.TitleTextType, 0, HorizontalTextAlignment.Center);
                var h1 = Note(s.HeaderDesignation, s.HeaderTextType, c1 - 2 * pad, HorizontalTextAlignment.Center);
                var h2 = Note(s.HeaderName, s.HeaderTextType, c2 - 2 * pad, HorizontalTextAlignment.Center);
                var body = rows.Select(r => new BodyRow
                {
                    R = r,
                    Des = Note(r.Designation, s.BodyTextType, 0, HorizontalTextAlignment.Center),
                    Name = Note(r.Name, s.BodyTextType, c2 - 2 * pad, HorizontalTextAlignment.Left)
                }).ToList();
                doc.Regenerate();

                BoundingBoxXYZ BB(TextNote n) => n.get_BoundingBox(sheet) ?? throw new InvalidOperationException("Не определены габариты текста.");
                double H(TextNote n) { var b = BB(n); return b == null ? U.Mm(3) : b.Max.Y - b.Min.Y; }
                double W(TextNote n) { var b = BB(n); return b == null ? U.Mm(10) : b.Max.X - b.Min.X; }
                void Place(TextNote n, double cx, double cy, bool leftAlign = false)
                {
                    var b = BB(n);
                    if (b == null) return;
                    double bx = leftAlign ? b.Min.X : (b.Min.X + b.Max.X) / 2, by = (b.Min.Y + b.Max.Y) / 2;
                    ElementTransformUtils.MoveElement(doc, n.Id, new XYZ(cx - bx, cy - by, 0));
                }
                void Line(double ax, double ay, double bx, double by, GraphicsStyle gs, LegendRow sample = null)
                {
                    if (Math.Abs(ax - bx) + Math.Abs(ay - by) < U.Mm(1)) return;
                    var dc = doc.Create.NewDetailCurve(sheet, Autodesk.Revit.DB.Line.CreateBound(new XYZ(ax, ay, 0), new XYZ(bx, by, 0)));
                    if (gs != null) dc.LineStyle = gs;
                    created.Add(dc.Id);
                    if (sample == null) return;

                    // линия-образец цвета системы: существующий стиль того же цвета, иначе переопределение графики на листе
                    if(!matches.TryGetValue(sample,out var m))matches[sample]=m=s.ColorMode==1?null:MatchStyle(doc,sample);
                    if (m != null) { dc.LineStyle = m; matched++; return; }
                    if (s.ColorMode == 2) return;
                    try
                    {
                        var ogs = new OverrideGraphicSettings();
                        ogs.SetProjectionLineColor(sample.Color);
                        if (sample.PatternId != ElementId.InvalidElementId) ogs.SetProjectionLinePatternId(sample.PatternId);
                        sheet.SetElementOverrides(dc.Id, ogs);
                        overridden++;
                    }
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                    catch (Exception ex) { log.Add($"«{sample.Designation}»: не удалось задать цвет линии на листе — {ex.Message}"); }
                }

                // 1а. Перенос: заголовок шире таблицы — по ширине таблицы;
                //     обозначение не помещается с линиями по бокам — по ширине колонки, линия-образец под ним
                double minSide = U.Mm(3) + U.Mm(2) + gap;     // отступ + минимальная линия + зазор с каждой стороны
                bool rebuilt = false;
                if (title != null && W(title) > x1 - x0)
                {
                    created.Remove(title.Id); doc.Delete(title.Id);
                    title = Note(s.Title, s.TitleTextType, x1 - x0, HorizontalTextAlignment.Center);
                    rebuilt = true;
                }
                foreach (var br in body)
                {
                    if (W(br.Des) + 2 * minSide <= c1) continue;
                    br.Below = true;
                    if (W(br.Des) > c1 - 2 * pad)
                    {
                        created.Remove(br.Des.Id); doc.Delete(br.Des.Id);
                        br.Des = Note(br.R.Designation, s.BodyTextType, c1 - 2 * pad, HorizontalTextAlignment.Center);
                        rebuilt = true;
                    }
                }
                if (rebuilt) doc.Regenerate();

                // 2. Заголовок
                double y = top;
                if (title != null)
                {
                    double th = H(title);
                    Place(title, (x0 + x1) / 2, y - th / 2);
                    y -= th + titleGap;
                }

                // 3. Шапка таблицы
                double tableTop = y;
                double hh = Math.Max(U.Mm(s.HeaderMm), Math.Max(H(h1), H(h2)) + 2 * pad);
                Place(h1, (x0 + xs) / 2, y - hh / 2);
                Place(h2, (xs + x1) / 2, y - hh / 2);
                var rowLines = new List<double> { y, y - hh };
                y -= hh;

                // 4. Строки систем
                foreach (var br in body)
                {
                    var r = br.R; var des = br.Des; var name = br.Name;
                    double desBlock = H(des) + (br.Below ? gap * 2 : 0);
                    double rh = Math.Max(U.Mm(s.RowMinMm), Math.Max(H(name), desBlock) + 2 * pad);
                    double cy = y - rh / 2;
                    double cx1 = (x0 + xs) / 2;
                    double lineL = x0 + U.Mm(3), lineR = xs - U.Mm(3);
                    Place(name, xs + pad, cy, leftAlign: true);

                    if (br.Below)
                    {
                        // обозначение сверху, линия-образец под ним на всю колонку
                        double desCy = cy + gap;
                        Place(des, cx1, desCy);
                        Line(lineL, desCy - H(des) / 2 - gap, lineR, desCy - H(des) / 2 - gap, s.SampleStyle, r);
                    }
                    else
                    {
                        Place(des, cx1, cy);
                        double w = W(des);
                        if (cx1 - w / 2 - gap - lineL > U.Mm(2)) Line(lineL, cy, cx1 - w / 2 - gap, cy, s.SampleStyle, r);
                        if (lineR - (cx1 + w / 2 + gap) > U.Mm(2)) Line(cx1 + w / 2 + gap, cy, lineR, cy, s.SampleStyle, r);
                    }

                    y -= rh;
                    rowLines.Add(y);
                }

                // 5. Сетка таблицы
                foreach (var ly in rowLines) Line(x0, ly, x1, ly, s.FrameStyle);
                foreach (var lx in new[] { x0, xs, x1 }) Line(lx, tableTop, lx, y, s.FrameStyle);

                if(y<bottom-U.Mm(0.1))throw new InvalidOperationException("Таблица не помещается по высоте. Выберите большую область.");
                doc.Regenerate();
                var footprint = new SheetRect(x0, y, x1, top);
                foreach(var id in created)
                {
                    var element=doc.GetElement(id);
                    var bounds=element?.get_BoundingBox(sheet);
                    if(bounds==null)throw new InvalidOperationException("Не подтверждены габариты обозначений.");
                    foreach(double x in new[]{bounds.Min.X,bounds.Max.X})
                    foreach(double yy in new[]{bounds.Min.Y,bounds.Max.Y})
                    foreach(double z in new[]{bounds.Min.Z,bounds.Max.Z})
                    {
                        var p=bounds.Transform.OfPoint(new XYZ(x,yy,z));
                        footprint = footprint.Union(new SheetRect(p.X,p.Y,p.X,p.Y));
                        if(p.X<left-U.Mm(0.5)||p.X>right+U.Mm(0.5)||p.Y<bottom-U.Mm(0.5)||p.Y>top+U.Mm(0.5))
                            throw new InvalidOperationException("Фактические габариты таблицы выходят за выбранную область; создание отменено.");
                    }
                }
                var conflicts = occupied.Where(o => LegendPlacementGuard.Intrudes(footprint, o.rect, U.Mm(0.5)))
                    .GroupBy(o => o.id).Select(g => g.First()).ToList();
                if (conflicts.Count > 0)
                    throw new InvalidOperationException("Условные обозначения пересекают существующую графику листа; создание отменено, прежние элементы не изменены. " +
                        "Выберите свободную область. Пересечений: " + conflicts.Count + ". " +
                        string.Join("; ", conflicts.Take(8).Select(o => o.label + " (ID " + o.id.Value + ")")));
                if (s.Group && created.Count > 1)
                {
                    try { doc.Create.NewGroup(created); }
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                    catch (Exception ex) { log.Add("Не удалось сгруппировать: " + ex.Message); }
                }
                if(t.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил создание обозначений. " + safety.Reason);
            }
            log.Insert(0, $"Размещено систем: {rows.Count}. Линии-образцы: стиль по цвету — {matched}, переопределение цвета — {overridden}.");
            return log;
        }
    }
}
