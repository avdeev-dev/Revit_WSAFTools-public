using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using VKiPT.Utilities;

namespace VKiPT.Utilities.GwsLength
{
    internal sealed class GwsRenderResult
    {
        public int Lines;
        public int Notes;
        public int Deleted;
        public int FailedShafts;
        public string FilterName;
    }

    internal static class GwsLengthRenderer
    {
        const string FilterBaseName = "3_Виды_ШахтыГВС_Не дотягиваются";
        const string TextTypeName = "WFAS_GWS_Расчёт длины";
        static readonly Guid SchemaGuid = new Guid("2E8C4B13-5F7A-4C2B-9B5E-6D9A4F73C812");
        static readonly Color RouteColor = new Color(220, 45, 45);
        static readonly Color CompliantColor = new Color(32, 155, 80);
        static readonly Color UnknownColor = new Color(230, 150, 25);

        internal static GwsRenderResult Apply(Document doc, ViewPlan view, GwsAnalysisResult analysis,
            GwsLengthSettings settings, IProgressSink progress, Func<bool> cancelRequested)
        {
            progress = progress ?? NullProgress.Instance;
            cancelRequested = cancelRequested ?? (() => false);
            var result = new GwsRenderResult();
            Schema schema = GetSchema();
            result.Deleted = DeleteOld(doc, view, schema);
            var routes = new List<GwsRouteCandidate>();
            foreach (var shaft in analysis.Shafts)
            {
                if (cancelRequested()) throw new OperationCanceledException("Создание трасс ГВС отменено.");
                if(settings.ShowCompliantRoutes)
                {
                    if (settings.DrawAllRoutes) routes.AddRange(shaft.Reachable);
                    else if (shaft.DisplayRoute != null) routes.Add(shaft.DisplayRoute);
                }
                if(settings.DrawAllRoutes)routes.AddRange(shaft.DiagnosticRoutes);
                else
                {
                    var unserved=shaft.DiagnosticRoutes.Where(x=>analysis.Unserved.Any(f=>f.ElementId==x.Fixture.ElementId&&f.SourceKey==x.Fixture.SourceKey)).ToList();
                    var pool=unserved.Count>0?unserved:shaft.Reachable.Count==0?shaft.DiagnosticRoutes:new List<GwsRouteCandidate>();
                    var diagnostic=pool.OrderBy(x=>x.LowerBoundOnly).ThenBy(x=>x.TotalMm).FirstOrDefault();
                    if(diagnostic!=null)routes.Add(diagnostic);
                }
            }

            var textTypes=new Dictionary<string,TextNoteType>(StringComparer.Ordinal);
            progress.Phase("Построение линий и подписей…", routes.Count);
            int current = 0;
            double z = view.GenLevel?.ProjectElevation ?? 0;
            double minLength = doc.Application.ShortCurveTolerance * 1.5;
            foreach (GwsRouteCandidate route in routes)
            {
                if (cancelRequested()) throw new OperationCanceledException("Создание трасс ГВС отменено.");
                bool compliant=route.TotalMm<=settings.MaxRouteLengthMm+1e-6&&!route.ProvenExcess&&!route.LowerBoundOnly;
                string status=compliant?"OK":route.ProvenExcess?"Excess":"Unknown";
                Color color=compliant?CompliantColor:route.ProvenExcess?RouteColor:UnknownColor;
                if(!textTypes.TryGetValue(status,out var textType))
                    textTypes[status]=textType=GetTextType(doc,schema,status,color);
                var lineOverrides=new OverrideGraphicSettings();
                lineOverrides.SetProjectionLineColor(color);
                lineOverrides.SetCutLineColor(color);
                lineOverrides.SetProjectionLineWeight(6);
                lineOverrides.SetCutLineWeight(6);
                var points = route.Plan?.Points??new List<RoutePoint>();
                for (int i = 1; i < points.Count; i++)
                {
                    XYZ a = new XYZ(Mm(points[i - 1].X), Mm(points[i - 1].Y), z);
                    XYZ b = new XYZ(Mm(points[i].X), Mm(points[i].Y), z);
                    if (a.DistanceTo(b) < minLength) continue;
                    DetailCurve curve = doc.Create.NewDetailCurve(view, Line.CreateBound(a, b));
                    curve.SetEntity(Marker(schema, "Route"));
                    view.SetElementOverrides(curve.Id, lineOverrides);
                    result.Lines++;
                }

                XYZ labelPoint = route.LowerBoundOnly
                    ? new XYZ(route.Shaft.Point.X+Mm(180),route.Shaft.Point.Y+Mm(180),z)
                    : LabelPoint(points,z);
                string statusText=compliant?"Допустимый маршрут":route.LowerBoundOnly?"Доказанный минимум ≥ "+Format(route.TotalMm)+" м; маршрут не построен":
                    route.ProvenExcess?"Превышение доказано":"Маршрут длиннее предела; более короткий не подтверждён";
                string text = statusText+"\n"+(route.InitialDropMm > 0 ? "Опуск от узла " + Format(route.InitialDropMm) + " м + " : "") +
                    "Подъём " + Format(route.RiseMm) + " м + "+(route.LowerBoundOnly?"минимум в плане ":"горизонталь ") + Format(route.HorizontalMm) +
                    " м + опуск " + Format(route.DropMm) + " м = " + Format(route.TotalMm) + " м\n" +
                    route.Shaft.DisplayName + " → " + route.Fixture.FamilyName + " / " + route.Fixture.TypeName +
                    "\nЛот "+route.Shaft.LotName+" №"+route.Shaft.LotNumber;
                TextNote note = TextNote.Create(doc, view.Id, labelPoint, text, textType.Id);
                note.SetEntity(Marker(schema, "Label"));
                result.Notes++;
                progress.Report(++current);
            }

            result.FailedShafts = analysis.FailedShaftIds.Distinct().Count();
            result.FilterName = UpdateShaftFilter(doc, view, analysis.FailedShaftIds.Distinct().ToList(), schema,FilterBaseName,"Filter:",RouteColor);
            UpdateShaftFilter(doc,view,analysis.UnknownShaftIds.Distinct().ToList(),schema,"3_Виды_ШахтыГВС_Не определено","UnknownFilter:",UnknownColor);
            return result;
        }

        static int DeleteOld(Document doc, View view, Schema schema)
        {
            var ids = new List<ElementId>();
            foreach (Element element in new FilteredElementCollector(doc).OwnedByView(view.Id).WhereElementIsNotElementType())
            {
                try
                {
                    Entity entity = element.GetEntity(schema);
                    if (entity.IsValid()) ids.Add(element.Id);
                }
                catch { }
            }
            if (ids.Count > 0) doc.Delete(ids);
            return ids.Count;
        }

        static Schema GetSchema()
        {
            Schema schema = Schema.Lookup(SchemaGuid);
            if (schema != null) return schema;
            var builder = new SchemaBuilder(SchemaGuid);
            builder.SetSchemaName("WFAS_GwsLengthResult");
            builder.SetDocumentation("Служебная маркировка линий и текстовых результатов расчёта длины ГВС.");
            builder.SetReadAccessLevel(AccessLevel.Public);
            builder.SetWriteAccessLevel(AccessLevel.Public);
            builder.AddSimpleField("Kind", typeof(string));
            return builder.Finish();
        }

        static Entity Marker(Schema schema, string kind)
        {
            var entity = new Entity(schema);
            entity.Set<string>("Kind", kind);
            return entity;
        }

        static TextNoteType GetTextType(Document doc, Schema schema,string status,Color color)
        {
            var types = new FilteredElementCollector(doc).OfClass(typeof(TextNoteType)).Cast<TextNoteType>().ToList();
            string marker="TextType:"+status;
            var existing = types.FirstOrDefault(x => HasMarker(x, schema, marker));
            if (existing != null) return existing;
            TextNoteType baseType = doc.GetElement(doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType)) as TextNoteType
                ?? types.FirstOrDefault();
            if (baseType == null) throw new InvalidOperationException("В проекте отсутствует тип текстовой заметки Revit.");
            var names = new HashSet<string>(types.Select(x => x.Name), StringComparer.OrdinalIgnoreCase);
            string baseName=TextTypeName+" — "+(status=="OK"?"допустимо":status=="Excess"?"превышение":"не определено");
            string name = baseName;
            int suffix = 2;
            while (names.Contains(name)) name = baseName + " (" + suffix++ + ")";
            var type = (TextNoteType)baseType.Duplicate(name);
            type.SetEntity(Marker(schema, marker));
            type.get_Parameter(BuiltInParameter.TEXT_SIZE)?.Set(Mm(2.5));
            type.get_Parameter(BuiltInParameter.LINE_COLOR)?.Set(color.Red + color.Green * 256 + color.Blue * 65536);
            return type;
        }

        static string UpdateShaftFilter(Document doc, ViewPlan view, IList<ElementId> failedIds, Schema schema,string filterBase,string markerPrefix,Color color)
        {
            string marker = markerPrefix + view.UniqueId;
            var filters = new FilteredElementCollector(doc).OfClass(typeof(SelectionFilterElement))
                .Cast<SelectionFilterElement>().ToList();
            // Never mutate an unmarked filter or a filter shared with another view/template.
            var marked = filters.Where(f => HasMarker(f, schema, marker)).ToList();
            var owned = marked.Where(f => !AppliedInOtherViews(doc, f.Id, view.Id)).ToList();
            SelectionFilterElement filter = owned.FirstOrDefault();
            if (failedIds.Count == 0)
            {
                foreach (var old in marked)
                    if (view.GetFilters().Contains(old.Id)) view.RemoveFilter(old.Id);
                return "не требуется";
            }
            if (filter == null)
            {
                var names = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(FilterElement))
                    .Cast<FilterElement>().Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
                string name = filterBase;
                if (names.Contains(name))
                {
                    string scoped = filterBase + " — вид " + view.Id.Value;
                    name = scoped;
                    int suffix = 2;
                    while (names.Contains(name)) name = scoped + " (" + suffix++ + ")";
                }
                filter = SelectionFilterElement.Create(doc, name);
                filter.SetEntity(Marker(schema, marker));
            }
            foreach (var old in marked.Where(x => x.Id != filter.Id))
                if (view.GetFilters().Contains(old.Id)) view.RemoveFilter(old.Id);
            filter.SetElementIds(failedIds);
            if (!view.GetFilters().Contains(filter.Id)) view.AddFilter(filter.Id);
            var overrides = new OverrideGraphicSettings();
            overrides.SetProjectionLineColor(color);
            overrides.SetCutLineColor(color);
            overrides.SetProjectionLineWeight(6);
            overrides.SetCutLineWeight(6);
            var solidFill = new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement))
                .Cast<FillPatternElement>().FirstOrDefault(x => x.GetFillPattern().IsSolidFill && x.GetFillPattern().Target == FillPatternTarget.Drafting);
            if (solidFill != null)
            {
                overrides.SetSurfaceForegroundPatternId(solidFill.Id);
                overrides.SetSurfaceForegroundPatternColor(color);
                overrides.SetSurfaceForegroundPatternVisible(true);
                overrides.SetCutForegroundPatternId(solidFill.Id);
                overrides.SetCutForegroundPatternColor(color);
                overrides.SetCutForegroundPatternVisible(true);
            }
            view.SetFilterOverrides(filter.Id, overrides);
            view.SetIsFilterEnabled(filter.Id, true);
            view.SetFilterVisibility(filter.Id, true);
            return filter.Name;
        }

        static bool HasMarker(Element element, Schema schema, string marker)
        {
            Entity entity = element.GetEntity(schema);
            return entity.IsValid() && entity.Get<string>("Kind") == marker;
        }

        static bool AppliedInOtherViews(Document doc, ElementId filterId, ElementId currentViewId)
        {
            foreach (View other in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>())
            {
                if (other.Id == currentViewId || !other.AreGraphicsOverridesAllowed()) continue;
                try { if (other.GetFilters().Contains(filterId)) return true; }
                catch { return true; }
            }
            return false;
        }

        static XYZ LabelPoint(IList<RoutePoint> points, double z)
        {
            if (points == null || points.Count == 0) return new XYZ(0, 0, z);
            double total = 0;
            for (int i = 1; i < points.Count; i++)
                total += Math.Abs(points[i].X - points[i - 1].X) + Math.Abs(points[i].Y - points[i - 1].Y);
            double target = total / 2, walked = 0;
            for (int i = 1; i < points.Count; i++)
            {
                RoutePoint a = points[i - 1], b = points[i];
                double length = Math.Abs(b.X - a.X) + Math.Abs(b.Y - a.Y);
                if (walked + length >= target)
                {
                    double t = length <= 1e-8 ? 0 : (target - walked) / length;
                    double x = a.X + (b.X - a.X) * t;
                    double y = a.Y + (b.Y - a.Y) * t;
                    if (Math.Abs(b.X - a.X) >= Math.Abs(b.Y - a.Y)) y += 180;
                    else x += 180;
                    return new XYZ(Mm(x), Mm(y), z);
                }
                walked += length;
            }
            return new XYZ(Mm(points[points.Count - 1].X + 180), Mm(points[points.Count - 1].Y + 180), z);
        }

        static string Format(double mm) => (mm / 1000.0).ToString("0.00", System.Globalization.CultureInfo.CurrentCulture);
        static double Mm(double value) => UnitUtils.ConvertToInternalUnits(value, UnitTypeId.Millimeters);
    }
}