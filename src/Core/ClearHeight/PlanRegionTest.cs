using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace VKiPT.Utilities
{
    /// <summary>
    /// Диагностика: можно ли через API копировать «Фрагмент плана» (Plan Region)
    /// и менять его контур. Если да — плагин сможет делать настоящие локальные
    /// секущие диапазоны прямо на плане, копируя заранее настроенный фрагмент.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class PlanRegionTestCommand : IExternalCommand
    {
        static readonly string Title = "Тест фрагмента плана " + VersionInfo.Short;

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            UIDocument uidoc = data.Application.ActiveUIDocument;
            Document doc = uidoc?.Document;
            if (doc == null) return Result.Cancelled;
            if (!(doc.ActiveView is ViewPlan view))
            {
                TaskDialog.Show(Title, "Откройте план этажа, на котором вы вручную создали фрагмент плана.");
                return Result.Cancelled;
            }

            // --- выбор фрагмента
            Element region = uidoc.Selection.GetElementIds().Select(doc.GetElement).FirstOrDefault(IsPlanRegion);
            if (region == null)
            {
                try
                {
                    Reference r = uidoc.Selection.PickObject(ObjectType.Element, new PlanRegionFilter(),
                        "Выберите фрагмент плана (щёлкните по его границе)");
                    region = doc.GetElement(r);
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            }

            var log = new StringBuilder();
            var app = data.Application.Application;
            log.AppendLine($"=== Тест фрагмента плана — Revit {app.VersionNumber} ({app.VersionBuild}), плагин {VersionInfo.Display} ===");
            log.AppendLine($"Вид: {view.Name}");

            bool copied = false, edited = false, shapeOk = false;
            bool? supported = null;

            try
            {
                // 1. Элемент, его класс, параметры, эскиз
                Type type = region.GetType();
                log.AppendLine();
                log.AppendLine("[1] Элемент");
                log.AppendLine($"ID: {region.Id.Value}; категория: {region.Category?.Name}; класс .NET: {type.FullName}");

                var ownMethods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                                     .Where(m => !m.IsSpecialName).Select(m => m.Name).Distinct().ToList();
                var ownProps = type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                                   .Select(p => p.Name).ToList();
                log.AppendLine("Собственные методы класса: " + (ownMethods.Count > 0 ? string.Join(", ", ownMethods) : "нет"));
                log.AppendLine("Собственные свойства класса: " + (ownProps.Count > 0 ? string.Join(", ", ownProps) : "нет"));

                log.AppendLine("Параметры:");
                foreach (Parameter p in region.Parameters)
                {
                    string val;
                    try { val = p.AsValueString() ?? p.AsString() ?? ""; } catch { val = "?"; }
                    log.AppendLine($"  {p.Definition?.Name} [{p.StorageType}{(p.IsReadOnly ? ", только чтение" : "")}] = {val}");
                }

                Sketch sketch = FindSketch(doc, region);
                log.AppendLine(sketch != null
                    ? $"Эскиз найден: ID {sketch.Id.Value}, контуров {sketch.Profile.Size}, линий {CurveCount(sketch)}"
                    : "Эскиз НЕ найден");

                // 2. Поддержка редактирования эскиза
                log.AppendLine();
                log.AppendLine("[2] Поддержка редактирования эскиза (SketchEditScope)");
                if (sketch != null)
                {
                    try
                    {
                        // через отражение — набор этих методов отличается между версиями Revit
                        using (var probe = new SketchEditScope(doc, "probe"))
                        {
                            object r1 = CallBool(probe, "IsSketchEditingSupported", sketch.Id, log);
                            if (r1 is bool b1) supported = b1;
                            CallBool(probe, "IsSketchEditingSupportedForSketchBasedElement", region.Id, log);
                        }
                    }
                    catch (Exception ex) { log.AppendLine("Ошибка проверки: " + ex.Message); }
                }

                // 3. Копирование
                log.AppendLine();
                log.AppendLine("[3] Копирование фрагмента");
                Element copy = null;
                Box src = sketch != null ? ProfileBox(sketch) : default;
                double dx = sketch != null ? (src.MaxX - src.MinX) + U.Mm(1000) : U.Mm(5000);
                try
                {
                    using (var t = new Transaction(doc, "Тест: копия фрагмента плана"))
                    {
                        t.Start();
                        SwallowWarnings(t);
                        var ids = ElementTransformUtils.CopyElement(doc, region.Id, new XYZ(dx, 0, 0));
                        copy = ids.Select(doc.GetElement).FirstOrDefault(IsPlanRegion);
                        t.Commit();
                    }
                    copied = copy != null;
                    log.AppendLine(copied
                        ? $"Копия создана: ID {copy.Id.Value} (сдвинута вправо на {U.ToMm(dx):0} мм)"
                        : "Копирование выполнено, но новый фрагмент среди скопированного не найден");
                }
                catch (Exception ex) { log.AppendLine("ОШИБКА копирования: " + ex.Message); }

                // 4. Изменение контура копии
                log.AppendLine();
                log.AppendLine("[4] Изменение контура копии (расширение на 500 мм с каждой стороны)");
                Sketch cs = copied ? FindSketch(doc, copy) : null;
                if (cs == null)
                {
                    log.AppendLine("Пропущено: нет копии или её эскиза");
                }
                else
                {
                    Box b = ProfileBox(cs);
                    double pad = U.Mm(500);
                    double x0 = b.MinX - pad, y0 = b.MinY - pad, x1 = b.MaxX + pad, y1 = b.MaxY + pad;

                    using (var scope = new SketchEditScope(doc, "Тест: новый контур фрагмента"))
                    {
                        try
                        {
                            scope.Start(cs.Id);
                            log.AppendLine("Режим редактирования эскиза запущен");
                            using (var t = new Transaction(doc, "Новый контур"))
                            {
                                t.Start();
                                double z = cs.SketchPlane.GetPlane().Origin.Z;
                                var old = cs.GetAllElements();
                                log.AppendLine($"Старых элементов эскиза: {old.Count}");
                                doc.Delete(old);
                                var pts = new[] { new XYZ(x0, y0, z), new XYZ(x1, y0, z), new XYZ(x1, y1, z), new XYZ(x0, y1, z) };
                                for (int i = 0; i < 4; i++)
                                    doc.Create.NewModelCurve(Line.CreateBound(pts[i], pts[(i + 1) % 4]), cs.SketchPlane);
                                t.Commit();
                            }
                            scope.Commit(new WarningSwallower());
                            edited = true;
                            log.AppendLine("Изменение эскиза завершено без ошибок");
                        }
                        catch (Exception ex)
                        {
                            log.AppendLine($"ОШИБКА изменения эскиза: {ex.GetType().Name}: {ex.Message}");
                            try { if (scope.IsActive) scope.Cancel(); } catch { }
                        }
                    }

                    if (edited)
                    {
                        Sketch after = FindSketch(doc, doc.GetElement(copy.Id));
                        if (after != null)
                        {
                            Box a = ProfileBox(after);
                            log.AppendLine($"Габарит копии после изменения: {U.ToMm(a.MaxX - a.MinX):0} × {U.ToMm(a.MaxY - a.MinY):0} мм " +
                                           $"(ожидалось {U.ToMm(x1 - x0):0} × {U.ToMm(y1 - y0):0})");
                            shapeOk = Math.Abs((a.MaxX - a.MinX) - (x1 - x0)) < U.Mm(5) &&
                                      Math.Abs((a.MaxY - a.MinY) - (y1 - y0)) < U.Mm(5);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                log.AppendLine();
                log.AppendLine("НЕОЖИДАННАЯ ОШИБКА: " + ex);
            }

            // --- итог
            log.AppendLine();
            log.AppendLine("[Итог]");
            log.AppendLine($"Копирование: {(copied ? "да" : "нет")}; изменение контура: {(edited ? "да" : "нет")}; " +
                           $"размер совпал: {(shapeOk ? "да" : "нет")}; поддержка по мнению Revit: {supported?.ToString() ?? "?"}");

            string verdict = copied && edited && shapeOk
                ? "ПОХОЖЕ, ПОЛУЧИЛОСЬ! Осталось проверить вручную, что копия сохранила секущий диапазон: " +
                  "выберите копию (справа от вашего фрагмента) → «Изменить» в параметрах «Секущий диапазон»."
                : copied
                    ? "Копировать фрагмент можно, но менять его контур через API — нет."
                    : "Через API фрагмент плана не копируется.";
            log.AppendLine(verdict);

            string path = Path.Combine(Path.GetTempPath(), $"PlanRegionTest_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
            try { File.WriteAllText(path, log.ToString(), new UTF8Encoding(true)); } catch { path = null; }
            bool clip = false;
            try { System.Windows.Forms.Clipboard.SetText(log.ToString()); clip = true; } catch { }

            var td = new TaskDialog(Title)
            {
                MainInstruction = verdict,
                MainContent = (clip ? "Полный отчёт скопирован в буфер обмена — вставьте его (Ctrl+V) в чат.\n" : "") +
                              (path != null ? $"Отчёт сохранён: {path}\n" : "") +
                              "Копию фрагмента после проверки можно удалить.",
                ExpandedContent = log.ToString(),
                CommonButtons = TaskDialogCommonButtons.Close
            };
            td.Show();
            return Result.Succeeded;
        }

        // ---------------------------------------------------------------------

        static object CallBool(object target, string method, ElementId arg, StringBuilder log)
        {
            MethodInfo mi = target.GetType().GetMethod(method, new[] { typeof(ElementId) });
            if (mi == null) { log.AppendLine($"{method}: метода нет в этой версии API"); return null; }
            try
            {
                object r = mi.Invoke(target, new object[] { arg });
                log.AppendLine($"{method} = {r}");
                return r;
            }
            catch (TargetInvocationException ex)
            {
                log.AppendLine($"{method}: {ex.InnerException?.Message}");
                return null;
            }
        }

        static bool IsPlanRegion(Element e) =>
            e?.Category != null && e.Category.Id == new ElementId(BuiltInCategory.OST_PlanRegion);

        class PlanRegionFilter : ISelectionFilter
        {
            public bool AllowElement(Element e) => IsPlanRegion(e);
            public bool AllowReference(Reference r, XYZ p) => true;
        }

        static Sketch FindSketch(Document doc, Element e)
        {
            try
            {
                foreach (ElementId id in e.GetDependentElements(new ElementClassFilter(typeof(Sketch))))
                    if (doc.GetElement(id) is Sketch s) return s;
            }
            catch { }
            return null;
        }

        static int CurveCount(Sketch s)
        {
            int n = 0;
            foreach (CurveArray arr in s.Profile) n += arr.Size;
            return n;
        }

        static Box ProfileBox(Sketch s)
        {
            var b = new Box { MinX = double.MaxValue, MinY = double.MaxValue, MaxX = double.MinValue, MaxY = double.MinValue };
            foreach (CurveArray arr in s.Profile)
                foreach (Curve c in arr)
                    foreach (XYZ p in c.Tessellate())
                    {
                        b.MinX = Math.Min(b.MinX, p.X); b.MaxX = Math.Max(b.MaxX, p.X);
                        b.MinY = Math.Min(b.MinY, p.Y); b.MaxY = Math.Max(b.MaxY, p.Y);
                    }
            return b;
        }

        static void SwallowWarnings(Transaction t)
        {
            var o = t.GetFailureHandlingOptions();
            o.SetFailuresPreprocessor(new WarningSwallower());
            t.SetFailureHandlingOptions(o);
        }
    }

    /// <summary>Пропускает предупреждения, ошибки оставляет как есть.</summary>
    internal class WarningSwallower : IFailuresPreprocessor
    {
        public FailureProcessingResult PreprocessFailures(FailuresAccessor a)
        {
            foreach (FailureMessageAccessor f in a.GetFailureMessages())
                if (f.GetSeverity() == FailureSeverity.Warning) a.DeleteWarning(f);
            return FailureProcessingResult.Continue;
        }
    }
}
