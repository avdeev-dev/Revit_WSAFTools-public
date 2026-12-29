using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using VKiPT.Utilities;

namespace VKiPT.Utilities.GwsLength
{
    internal sealed class GwsRenderResult
    {
        public int Lines;
        public int GuideLines;
        public int Notes;
        public int DisplayedRoutes;
        public int UnknownShaftNotes;
        public int UnpairedFixtureNotes;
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
            int current=0;
            var pulse=Stopwatch.StartNew();
            void Checkpoint()
            {
                if(cancelRequested())throw new OperationCanceledException("Создание трасс ГВС отменено.");
                if(pulse.ElapsedMilliseconds>=100)
                {
                    progress.Report(current);
                    pulse.Restart();
                    if(cancelRequested())throw new OperationCanceledException("Создание трасс ГВС отменено.");
                }
            }
            Schema schema = GetSchema();
            progress.Phase("Очистка предыдущих результатов…",1);
            result.Deleted = DeleteOld(doc, view, schema,Checkpoint);
            progress.Report(++current);
            // Compact mode: one farthest assigned valid route per shaft.
            // Every unresolved fixture is annotated, not assigned to a shaft.
            // Full mode draws only one winning pair per fixture.
            var routes=new List<GwsRouteCandidate>();
            if(settings.ShowCompliantRoutes)
                routes.AddRange(settings.DrawAllRoutes?analysis.Assignments:
                    GwsRoutePlanner.FarthestPerShaft(analysis.Assignments,x=>x.Shaft.Element.Id.Value,x=>x.TotalMm,x=>x.Fixture.ElementId));
            routes.AddRange(analysis.DiagnosticAssignments);
            routes=routes.OrderBy(x=>x.Shaft.Element.Id.Value).ThenBy(x=>x.LowerBoundOnly).ThenBy(x=>x.Fixture.ElementId).ToList();
            result.DisplayedRoutes=routes.Count;

            var textTypes=new Dictionary<string,TextNoteType>(StringComparer.Ordinal);
            var occupiedLabels=new List<RouteRect>();
            XYZ right=view.RightDirection,up=view.UpDirection;
            double labelPad=Mm(2*Math.Max(1,view.Scale));
            var diagnosticFixtures=new HashSet<GwsFixture>(analysis.DiagnosticAssignments.Select(r=>r.Fixture));
            var diagnosticShafts=new HashSet<ElementId>(analysis.DiagnosticAssignments.Select(r=>r.Shaft.Element.Id));
            var unpaired=analysis.Unserved.Where(f=>!diagnosticFixtures.Contains(f)).ToList();
            var unknown=analysis.UnknownShaftIds.Distinct().Where(id=>!diagnosticShafts.Contains(id)).ToList();
            progress.Phase("Построение линий и подписей…", routes.Count+unpaired.Count+unknown.Count);
            current = 0;
            double z = view.GenLevel?.ProjectElevation ?? 0;
            double minLength = doc.Application.ShortCurveTolerance * 1.5;
            foreach (GwsRouteCandidate route in routes)
            {
                Checkpoint();
                bool compliant=route.TotalMm<=settings.MaxRouteLengthMm+1e-6&&!route.ProvenExcess&&!route.LowerBoundOnly&&!route.Unverified;
                bool excess=route.ProvenExcess;
                string status=compliant?"OK":excess?"Excess":"Unknown";
                Color color=compliant?CompliantColor:excess?RouteColor:UnknownColor;
                if(!textTypes.TryGetValue(status,out var textType))
                    textTypes[status]=textType=GetTextType(doc,schema,status,color);
                var lineOverrides=new OverrideGraphicSettings();
                lineOverrides.SetProjectionLineColor(color);
                lineOverrides.SetCutLineColor(color);
                lineOverrides.SetProjectionLineWeight(route.LowerBoundOnly?1:4);
                lineOverrides.SetCutLineWeight(route.LowerBoundOnly?1:4);
                // A lower bound is not a route: only annotate the fixture,
                // never draw a fictitious line through shafts/obstacles.
                bool drawGeometry=(compliant||settings.DrawAllRoutes)&&route.VerticalEvidence!=VerticalAxisEvidence.Blocked;
                var points = (drawGeometry?route.Plan?.Points:null)??new List<RoutePoint>{
                    new RoutePoint(ToMm(route.Fixture.Point.X),ToMm(route.Fixture.Point.Y))};
                for (int i = 1; i < points.Count; i++)
                {
                    Checkpoint();
                    XYZ a = new XYZ(Mm(points[i - 1].X), Mm(points[i - 1].Y), z);
                    XYZ b = new XYZ(Mm(points[i].X), Mm(points[i].Y), z);
                    if (a.DistanceTo(b) < minLength) continue;
                    DetailCurve curve = doc.Create.NewDetailCurve(view, Line.CreateBound(a, b));
                    curve.SetEntity(Marker(schema, route.LowerBoundOnly?"Guide":"Route"));
                    view.SetElementOverrides(curve.Id, lineOverrides);
                    if(route.LowerBoundOnly)result.GuideLines++;else result.Lines++;
                }

                // The leader end is on the drawn route, not on the displaced text.
                XYZ leaderEnd=RouteAnchor(points,z);
                XYZ labelPoint=leaderEnd+right*Mm(7*Math.Max(1,view.Scale))+up*Mm(4*Math.Max(1,view.Scale));
                string statusText=compliant?"Допустимо по оценке":route.LowerBoundOnly?"Мин. "+Format(route.TotalMm)+" м; НЕ трасса"+
                    (route.VerticalEvidence==VerticalAxisEvidence.Blocked?"; коллизия вертикали":""):
                    route.VerticalEvidence==VerticalAxisEvidence.Unknown?"Вертикаль не подтверждена":
                    route.SlabUnverified?"КР не подтверждён":excess?"Превышение":"Длинный маршрут; минимум не доказан";
                string text=(route.LowerBoundOnly?statusText:Format(route.TotalMm)+" м — "+statusText)+
                    (compliant?"\nШ ":"\nНе назначен; Ш ")+route.Shaft.Element.Id.Value+" · лот "+route.Shaft.LotNumber+
                    (compliant?"":"; прибор "+route.Fixture.ElementId)+
                    (route.Plan?.EndpointAllowanceMm>1e-6?"; запас "+Format(route.Plan.EndpointAllowanceMm)+" м":"")+
                    (route.InitialDropMm>0?"; опуск "+Format(route.InitialDropMm)+" м":"")+
                    (route.Plan?.EndpointTransitions==true?"; лок. примыкание":"");
                PlaceNote(text,leaderEnd,labelPoint,textType);
                progress.Report(++current);
            }

            // Also expose fixtures for which no diagnostic pair could be calculated.
            foreach(var fixture in unpaired)
            {
                Checkpoint();
                var anchor=new XYZ(fixture.Point.X,fixture.Point.Y,z);
                var labelPoint=anchor+right*Mm(7*Math.Max(1,view.Scale))+up*Mm(4*Math.Max(1,view.Scale));
                if(!textTypes.TryGetValue("Unknown",out var textType))
                    textTypes["Unknown"]=textType=GetTextType(doc,schema,"Unknown",UnknownColor);
                PlaceNote("Не назначен; нет расчётной пары\nПрибор "+fixture.ElementId+" · лот "+fixture.LotNumber,anchor,labelPoint,textType);
                result.UnpairedFixtureNotes++;
                progress.Report(++current);
            }
            // Show unverified shafts even when no diagnostic was selected for them.
            foreach(var id in unknown)
            {
                Checkpoint();
                var bb=doc.GetElement(id)?.get_BoundingBox(null);
                if(bb==null){progress.Report(++current);continue;}
                XYZ anchor=bb.Transform.OfPoint((bb.Min+bb.Max)*0.5);
                anchor=new XYZ(anchor.X,anchor.Y,z);
                XYZ labelPoint=anchor+right*Mm(7*Math.Max(1,view.Scale))+up*Mm(4*Math.Max(1,view.Scale));
                if(!textTypes.TryGetValue("Unknown",out var textType))
                    textTypes["Unknown"]=textType=GetTextType(doc,schema,"Unknown",UnknownColor);
                string reason=analysis.Shafts.Any(s=>s.Shaft.Element.Id==id)?"Допустимость не установлена":"Нет подтверждённой геометрии";
                PlaceNote("Ш "+id.Value+" — не проверена\n"+reason,anchor,labelPoint,textType);
                result.UnknownShaftNotes++;
                progress.Report(++current);
            }

            void PlaceNote(string text,XYZ leaderEnd,XYZ labelPoint,TextNoteType textType)
            {
                TextNote note=TextNote.Create(doc,view.Id,labelPoint,text,textType.Id);
                note.SetEntity(Marker(schema,"Label"));
                // Use actual rendered note bounds in view coordinates, not
                // fixed world offsets. Move down until no existing note overlaps.
                doc.Regenerate();
                RouteRect box=NoteBounds(note,view,right,up,labelPoint);
                for(int attempt=0;attempt<=occupiedLabels.Count;attempt++)
                {
                    Checkpoint();
                    var overlaps=occupiedLabels.Where(other=>BoxesOverlap(box,other,labelPad)).ToList();
                    if(overlaps.Count==0)break;
                    double delta=overlaps.Min(other=>other.MinY)-labelPad-box.MaxY-labelPad;
                    ElementTransformUtils.MoveElement(doc,note.Id,up*delta);
                    box=new RouteRect(box.MinX,box.MinY+delta,box.MaxX,box.MaxY+delta);
                }
                occupiedLabels.Add(box);
                Leader leader=note.AddLeader(TextNoteLeaderTypes.TNLT_STRAIGHT_L);
                leader.End=leaderEnd;
                result.Notes++;
            }

            progress.Phase("Обновление фильтров шахт…",2);
            current=0;
            result.FailedShafts = analysis.FailedShaftIds.Distinct().Count();
            result.FilterName = UpdateShaftFilter(doc, view, analysis.FailedShaftIds.Distinct().ToList(), schema,FilterBaseName,"Filter:",RouteColor,Checkpoint);
            progress.Report(++current);
            UpdateShaftFilter(doc,view,analysis.UnknownShaftIds.Distinct().ToList(),schema,"3_Виды_ШахтыГВС_Не определено","UnknownFilter:",UnknownColor,Checkpoint);
            progress.Report(++current);
            return result;
        }

        static int DeleteOld(Document doc, View view, Schema schema,Action checkpoint)
        {
            var ids = new List<ElementId>();
            foreach (Element element in new FilteredElementCollector(doc).OwnedByView(view.Id).WhereElementIsNotElementType())
            {
                checkpoint();
                try
                {
                    Entity entity = element.GetEntity(schema);
                    if (entity.IsValid()) ids.Add(element.Id);
                }
                catch { }
            }
            checkpoint();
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

        static string UpdateShaftFilter(Document doc, ViewPlan view, IList<ElementId> failedIds, Schema schema,string filterBase,string markerPrefix,Color color,Action checkpoint)
        {
            string marker = markerPrefix + view.UniqueId;
            var filters = new FilteredElementCollector(doc).OfClass(typeof(SelectionFilterElement))
                .Cast<SelectionFilterElement>().ToList();
            // Never mutate an unmarked filter or a filter shared with another view/template.
            var marked = filters.Where(f => HasMarker(f, schema, marker)).ToList();
            var owned = marked.Where(f => !AppliedInOtherViews(doc, f.Id, view.Id,checkpoint)).ToList();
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

        static bool AppliedInOtherViews(Document doc, ElementId filterId, ElementId currentViewId,Action checkpoint)
        {
            foreach (View other in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>())
            {
                checkpoint();
                if (other.Id == currentViewId || !other.AreGraphicsOverridesAllowed()) continue;
                try { if (other.GetFilters().Contains(filterId)) return true; }
                catch { return true; }
            }
            return false;
        }

        static bool BoxesOverlap(RouteRect a,RouteRect b,double pad)
            =>a.MinX<b.MaxX+pad&&a.MaxX>b.MinX-pad&&a.MinY<b.MaxY+pad&&a.MaxY>b.MinY-pad;

        static RouteRect NoteBounds(TextNote note,View view,XYZ right,XYZ up,XYZ anchor)
        {
            var bb=note.get_BoundingBox(view);
            if(bb!=null)
            {
                var pts=(from x in new[]{bb.Min.X,bb.Max.X} from y in new[]{bb.Min.Y,bb.Max.Y}
                    from z in new[]{bb.Min.Z,bb.Max.Z} select bb.Transform.OfPoint(new XYZ(x,y,z))).ToList();
                return new RouteRect(pts.Min(p=>p.DotProduct(right)),pts.Min(p=>p.DotProduct(up)),
                    pts.Max(p=>p.DotProduct(right)),pts.Max(p=>p.DotProduct(up)));
            }
            double x0=anchor.DotProduct(right),y0=anchor.DotProduct(up);
            return new RouteRect(x0-Mm(2*view.Scale),y0-Mm(24*view.Scale),x0+Mm(100*view.Scale),y0+Mm(4*view.Scale));
        }

        static XYZ RouteAnchor(IList<RoutePoint> points, double z)
        {
            if (points == null || points.Count == 0) return new XYZ(0, 0, z);
            double total = 0;
            for (int i = 1; i < points.Count; i++)
                total += GwsRoutePlanner.Euclidean(points[i],points[i-1]);
            double target = total / 2, walked = 0;
            for (int i = 1; i < points.Count; i++)
            {
                RoutePoint a = points[i - 1], b = points[i];
                double length = GwsRoutePlanner.Euclidean(a,b);
                if (walked + length >= target)
                {
                    double t = length <= 1e-8 ? 0 : (target - walked) / length;
                    double x = a.X + (b.X - a.X) * t;
                    double y = a.Y + (b.Y - a.Y) * t;
                    // Exact point on the polyline (no label offset here).
                    return new XYZ(Mm(x), Mm(y), z);
                }
                walked += length;
            }
            return new XYZ(Mm(points[points.Count - 1].X), Mm(points[points.Count - 1].Y), z);
        }

        static string Format(double mm) => (mm / 1000.0).ToString("0.00", System.Globalization.CultureInfo.CurrentCulture);
        static double Mm(double value) => UnitUtils.ConvertToInternalUnits(value, UnitTypeId.Millimeters);
        static double ToMm(double value)=>UnitUtils.ConvertFromInternalUnits(value,UnitTypeId.Millimeters);
    }
}
