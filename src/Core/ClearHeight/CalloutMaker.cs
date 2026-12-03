using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    /// <summary>
    /// Локальные секущие диапазоны. «Области плана» нельзя создать через Revit API,
    /// поэтому для каждой зоны создаётся выносной вид (callout) со своим секущим диапазоном:
    /// секущая плоскость = пол + требуемая высота. Элементы выше неё на плане не видны,
    /// остаются только нарушающие требование.
    /// </summary>
    public static class CalloutMaker
    {
        public const string CopySuffix = " - Hч проверка";
        public const string CalloutPrefix = "Hч ";

        // ------------------------------------------------------------ копия вида

        /// <summary>Вид, на котором размещаются результаты: копия активного или он сам.</summary>
        public static ViewPlan PrepareTargetView(Document doc, ViewPlan source, CheckSettings s)
        {
            if (!s.TargetCopyView || source.Name.EndsWith(CopySuffix)) return source;

            string name = Sanitize(source.Name + CopySuffix);
            View existing = FindView(doc, name);
            if (existing != null)
            {
                if (s.DeleteOldMarks)
                {
                    DeleteCallouts(doc, existing.Name);
                    doc.Delete(existing.Id);
                }
                else name = UniqueName(doc, name, AllViewNames(doc));
            }

            var copy = (ViewPlan)doc.GetElement(source.Duplicate(ViewDuplicateOption.Duplicate));
            copy.Name = name;
            doc.Regenerate(); // новый вид должен «устояться» до создания на нём выносок и областей
            return copy;
        }

        /// <summary>Секущий диапазон всей копии вида по общей минимальной высоте.</summary>
        public static bool ApplyOverviewRange(Document doc, ViewPlan view, AnalysisResult res, CheckSettings s)
        {
            if (res.Samples.Count == 0 || view.GenLevel == null) return false;
            double lvlZ = view.GenLevel.ProjectElevation;
            var offsets = res.Samples.Select(p => p.FloorZ - lvlZ).OrderBy(v => v).ToList();
            double floor = lvlZ + offsets[offsets.Count / 2]; // медиана — типичная отметка чистого пола
            double cut = floor + U.Mm(s.MinClearHeightMm);
            return SetRange(doc, view, cut, floor + U.Mm(s.CalloutBottomOffsetMm));
        }

        // ------------------------------------------------------------ выноски

        public static Dictionary<int, string> CreateCallouts(Document doc, ViewPlan parent, List<Zone> zones,
                                                             CheckSettings s, IProgressSink pr, List<string> notes)
        {
            pr = pr ?? NullProgress.Instance;
            var result = new Dictionary<int, string>();
            if (zones.Count == 0) return result;

            if (parent.ViewType != ViewType.FloorPlan && parent.ViewType != ViewType.EngineeringPlan)
            {
                notes.Add("Выносные виды создаются только на планах этажей (на плане потолка секущий диапазон работает наоборот).");
                return result;
            }

            if (s.DeleteOldMarks) DeleteCallouts(doc, parent.Name);

            ElementId typeId = parent.GetTypeId();
            double lvlZ = parent.GenLevel.ProjectElevation;
            double pad = U.Mm(s.CalloutPadMm);
            var names = AllViewNames(doc);
            int failed = 0;

            pr.Phase("Создание выносных видов…", zones.Count);
            int n = 0;
            foreach (var z in zones)
            {
                pr.Report(++n);
                // секущая плоскость: верхняя граница требования по зоне — чтобы не скрыть ни одного нарушителя
                double cut = z.Points.Max(p => p.FloorZ + p.RequiredFt);
                double bottom = z.Points.Min(p => p.FloorZ) + U.Mm(s.CalloutBottomOffsetMm);

                XYZ p1 = new XYZ(z.MinX - pad, z.MinY - pad, lvlZ);
                XYZ p2 = new XYZ(z.MaxX + pad, z.MaxY + pad, lvlZ);

                ViewPlan cv;
                try { cv = ViewSection.CreateCallout(doc, parent.Id, typeId, p1, p2) as ViewPlan; }
                catch { cv = null; }
                if (cv == null) { failed++; continue; }

                SamplePoint w = z.Worst;
                string room = w.RoomKey != null ? $" пом.{w.RoomNumber} {w.RoomName}" : "";
                string name = UniqueName(doc, Sanitize($"{CalloutPrefix}{parent.Name} №{z.Number:00}{room}"), names);
                try { cv.Name = name; names.Add(name); } catch { name = cv.Name; }

                try { cv.Scale = parent.Scale; } catch { }
                if (!SetRange(doc, cv, cut, bottom, parent)) failed++;
                result[z.Number] = name;
            }

            if (failed > 0)
                notes.Add($"Не удалось создать или настроить выносных видов: {failed}.");
            return result;
        }

        /// <summary>
        /// Задаёт вид без шаблона (параметры шаблона родителя применяются однократно)
        /// и секущий диапазон: верх и секущая = cut, низ и глубина = bottom.
        /// </summary>
        static bool SetRange(Document doc, ViewPlan v, double cut, double bottom, View graphicsFrom = null)
        {
            try
            {
                View template = null;
                ElementId tid = (graphicsFrom ?? v).ViewTemplateId;
                if (tid != null && tid != ElementId.InvalidElementId) template = doc.GetElement(tid) as View;

                if (v.ViewTemplateId != ElementId.InvalidElementId) v.ViewTemplateId = ElementId.InvalidElementId;
                if (template != null) { try { v.ApplyViewTemplateParameters(template); } catch { } }

                ElementId lvl = v.GenLevel.Id;
                double lvlZ = v.GenLevel.ProjectElevation;
                if (bottom > cut - U.Mm(10)) bottom = cut - U.Mm(10);

                PlanViewRange vr = v.GetViewRange();
                foreach (var pl in new[] { PlanViewPlane.TopClipPlane, PlanViewPlane.CutPlane,
                                           PlanViewPlane.BottomClipPlane, PlanViewPlane.ViewDepthPlane })
                    vr.SetLevelId(pl, lvl);
                vr.SetOffset(PlanViewPlane.TopClipPlane, cut - lvlZ + U.Mm(10));
                vr.SetOffset(PlanViewPlane.CutPlane, cut - lvlZ);
                vr.SetOffset(PlanViewPlane.BottomClipPlane, bottom - lvlZ);
                vr.SetOffset(PlanViewPlane.ViewDepthPlane, bottom - lvlZ);
                v.SetViewRange(vr);
                return true;
            }
            catch
            {
                return false;
            }
        }

        // ------------------------------------------------------------ служебное

        public static int DeleteCallouts(Document doc, string parentName)
        {
            string prefix = Sanitize($"{CalloutPrefix}{parentName} №");
            var ids = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>()
                .Where(v => !v.IsTemplate && v.Name.StartsWith(prefix))
                .Select(v => v.Id).ToList();
            if (ids.Count > 0) doc.Delete(ids);
            return ids.Count;
        }

        static View FindView(Document doc, string name) =>
            new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<View>()
                .FirstOrDefault(v => !v.IsTemplate && v.Name == name);

        static HashSet<string> AllViewNames(Document doc) =>
            new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Select(v => v.Name));

        static string UniqueName(Document doc, string name, HashSet<string> taken)
        {
            if (!taken.Contains(name)) return name;
            for (int i = 2; ; i++)
            {
                string n = $"{name} ({i})";
                if (!taken.Contains(n)) return n;
            }
        }

        static string Sanitize(string s)
        {
            foreach (char c in "\\:{}[]|;<>?`~") s = s.Replace(c, '_');
            return s.Trim();
        }
    }
}
