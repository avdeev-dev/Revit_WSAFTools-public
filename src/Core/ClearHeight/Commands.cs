using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using TaskDialogResult = Autodesk.Revit.UI.TaskDialogResult;
using TaskDialogCommonButtons = Autodesk.Revit.UI.TaskDialogCommonButtons;

namespace VKiPT.Utilities
{
    [Transaction(TransactionMode.Manual)]
    public class ClearHeightCommand : IExternalCommand
    {
        static readonly string Title = "Высота в чистоте " + VersionInfo.Short;

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            UIDocument uidoc = data.Application.ActiveUIDocument;
            Document doc = uidoc?.Document;
            if (doc == null) return Result.Cancelled;

            if (!(doc.ActiveView is ViewPlan view) || view.IsTemplate || view.GenLevel == null)
            {
                TaskDialog.Show(Title, "Откройте план этажа (или потолка) и запустите команду снова.");
                return Result.Cancelled;
            }

            var owner = new WindowWrapper(data.Application.MainWindowHandle);
            try
            {
                // 1. Настройки
                var sources = ModelSource.Collect(doc);
                var settings = CheckSettings.Load();
                SettingsForm form = new SettingsForm(settings, sources, doc, data.Application.MainWindowHandle);
                using (form)
                {
                    if (!form.ShowDialog()) return Result.Cancelled;
                }
                settings.Save();

                // 2. Анализ и разметка — с окном прогресса
                AnalysisResult res;
                var zones = new System.Collections.Generic.List<Zone>();
                int painted = 0, tiles = 0;
                ViewPlan target = view;
                var callouts = new System.Collections.Generic.Dictionary<int, string>();
                var notes = new System.Collections.Generic.List<string>();
                var progress = new ProgressForm();
                try
                {
                    progress.Show(owner);
                    res = new ClearHeightAnalyzer(settings).Run(doc, view, form.FloorSources, form.MepSources,
                        settings.UseRooms ? form.RoomSource : null, progress);

                    if (res.FloorCount == 0)
                    {
                        progress.Close();
                        TaskDialog.Show(Title, "В выбранных моделях не найдено перекрытий в зоне вида. " +
                                               "Проверьте выбор моделей с полами и подрезку вида.");
                        return Result.Cancelled;
                    }

                    zones = ZoneBuilder.Build(res.Violations,
                        U.Mm(Math.Max(settings.ClusterSizeMm, settings.SampleStepMm * 1.5)));

                    if (settings.MakeCallouts && zones.Count > 30)
                    {
                        var ask = new TaskDialog(Title)
                        {
                            MainInstruction = $"Будет создано {zones.Count} выносных видов",
                            MainContent = "Это много. Можно увеличить параметр «Объединять нарушения в зону» " +
                                          "на вкладке «Общие», чтобы зон стало меньше. Продолжить?",
                            CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No
                        };
                        if (ask.Show() != TaskDialogResult.Yes) throw new OperationCanceledException();
                    }

                    // группа: при отмене или ошибке откатывается всё сразу
                    using (var tg = new TransactionGroup(doc, "Проверка высоты в чистоте " + VersionInfo.Short))
                    {
                    tg.Start();
                    using (var t = new Transaction(doc, "Проверка высоты в чистоте"))
                    {
                        t.Start();
                        var cleaner = FailureCleaner.Attach(t);
                        target = CalloutMaker.PrepareTargetView(doc, view, settings);
                        if (settings.DeleteOldMarks)
                        {
                            ViolationMarker.DeleteOld(doc, target);
                            ElementPainter.DeleteOld(doc, target);
                        }
                        if (settings.CopyViewRange && target.Id != view.Id &&
                            !CalloutMaker.ApplyOverviewRange(doc, target, res, settings))
                            notes.Add("Не удалось задать секущий диапазон копии вида.");
                        if (settings.MarkFill && res.Elements.Count > 0)
                        {
                            painted = ElementPainter.Paint(doc, target, res.Elements, settings, progress);
                            if (settings.DrawLegend) ElementPainter.DrawLegend(doc, target, res.Elements, settings);
                        }
                        if (settings.MarkFrames && zones.Count > 0)
                            ViolationMarker.Draw(doc, target, zones, settings, progress);
                        if (settings.MakeCallouts)
                            callouts = CalloutMaker.CreateCallouts(doc, target, zones, settings, progress, notes);
                        if (settings.DeleteOldMarks)
                            PlanRegionTiles.DeleteOld(doc, target);
                        t.Commit();
                    }

                    // фрагменты плана — отдельной транзакцией: если Revit отклонит их, остальное сохранится
                    if (settings.UsePlanRegionTiles && form.LibraryView != null && res.Violations.Count > 0)
                    {
                        using (var t2 = new Transaction(doc, "Фрагменты плана (высота в чистоте)"))
                        {
                            t2.Start();
                            var fh = new PlanRegionTiles.FailureHandler();
                            var fo = t2.GetFailureHandlingOptions();
                            fo.SetFailuresPreprocessor(fh);
                            fo.SetClearAfterRollback(true);
                            t2.SetFailureHandlingOptions(fo);
                            tiles = PlanRegionTiles.Create(doc, target, form.LibraryView, res, settings, progress, notes);
                            if (t2.Commit() != TransactionStatus.Committed || fh.HadError)
                            {
                                notes.Add("Revit отклонил создание фрагментов плана (ошибка при фиксации) — они не созданы.");
                                tiles = 0;
                            }
                        }
                    }
                    tg.Assimilate();
                    }
                }
                catch (OperationCanceledException)
                {
                    TaskDialog.Show(Title, "Проверка отменена. Изменения в модель не внесены.");
                    return Result.Cancelled;
                }
                finally
                {
                    if (!progress.IsDisposed) { progress.Close(); progress.Dispose(); }
                }

                if (target.Id != view.Id)
                {
                    try { uidoc.ActiveView = target; } catch { }
                }

                // 3. Excel
                string xlsx = null;
                if (settings.ExportExcel)
                    xlsx = SaveExcel(owner, doc, view, res, zones, settings, callouts);

                // 4. Итог
                if (target.Id != view.Id) notes.Insert(0, $"Результаты размещены на виде «{target.Name}».");
                if (callouts.Count > 0) notes.Add($"Создано выносных видов с локальным секущим диапазоном: {callouts.Count}.");
                if (tiles > 0) notes.Add($"Создано фрагментов плана (плиток): {tiles}.");
                ShowSummary(res, zones, settings, xlsx, painted, notes);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show(Title + " — ошибка", ex.ToString());
                return Result.Failed;
            }
        }

        static string SaveExcel(IWin32Window owner, Document doc, ViewPlan view, AnalysisResult res,
                                System.Collections.Generic.List<Zone> zones, CheckSettings settings,
                                System.Collections.Generic.Dictionary<int, string> callouts)
        {
            string dir = !string.IsNullOrEmpty(doc.PathName) && File.Exists(doc.PathName)
                ? Path.GetDirectoryName(doc.PathName)
                : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string name = $"Высота в чистоте - {view.Name} - {DateTime.Now:yyyy-MM-dd HH-mm}.xlsx";
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');

            using (var dlg = new SaveFileDialog
            {
                Title = "Сохранить отчёт Excel",
                Filter = "Книга Excel (*.xlsx)|*.xlsx",
                InitialDirectory = dir,
                FileName = name,
                OverwritePrompt = true
            })
            {
                while (true)
                {
                    if (dlg.ShowDialog(owner) != DialogResult.OK) return null;
                    try
                    {
                        ExcelReport.Write(dlg.FileName, res, zones, settings, doc.Title, view.Name, callouts);
                        return dlg.FileName;
                    }
                    catch (IOException ex)
                    {
                        if (MessageBox.Show(owner, $"Не удалось сохранить файл (возможно, он открыт в Excel):\n{ex.Message}\n\nВыбрать другой файл?",
                                Title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                            return null;
                    }
                }
            }
        }

        static void ShowSummary(AnalysisResult res, System.Collections.Generic.List<Zone> zones,
                                CheckSettings settings, string xlsx, int painted,
                                System.Collections.Generic.List<string> notes)
        {
            string byDisc = res.Elements.Count == 0 ? "" :
                "\nЭлементов с нарушением: " + res.Elements.Count + " (" +
                string.Join(", ", res.Elements.GroupBy(e => e.Discipline.Name).Select(g => $"{g.Key}: {g.Count()}")) + ")" +
                (settings.MarkFill ? $"\nЗакрашено областей: {painted}" : "");
            string min = res.Samples.Count > 0 ? $"{U.ToMm(res.Samples.Min(p => p.Clear)):0} мм" : "—";
            string rooms = res.UsedRooms
                ? $"Помещений в зоне вида: {res.Rooms.Count}\n" +
                  $"Точек пропущено (тип помещения не проверяется): {res.SkippedByRoomType}\n"
                : "";

            var td = new TaskDialog(Title)
            {
                CommonButtons = TaskDialogCommonButtons.Close,
                MainInstruction = res.Elements.Count == 0
                    ? "Нарушений не найдено"
                    : $"Нарушения у {res.Elements.Count} элементов, зон: {zones.Count}",
                MainContent =
                    $"Инженерных элементов проанализировано: {res.MepCount}\n" +
                    $"Перекрытий в зоне вида: {res.FloorCount}\n" + rooms +
                    $"Точек замера: {res.Samples.Count} (без пола под ними: {res.NoFloorCount})\n" +
                    $"Минимальная высота в чистоте (факт): {min}\n" +
                    $"Точек с нарушением: {res.Violations.Count}" + byDisc +
                    (notes.Count > 0 ? "\n\n" + string.Join("\n", notes) : "") +
                    (xlsx != null ? $"\n\nОтчёт: {xlsx}" : "")
            };
            if (xlsx != null)
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Открыть отчёт Excel");

            if (td.Show() == TaskDialogResult.CommandLink1 && xlsx != null)
            {
                try { Process.Start(new ProcessStartInfo(xlsx) { UseShellExecute = true }); }
                catch { /* нет программы для .xlsx */ }
            }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class ClearMarksCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            Document doc = data.Application.ActiveUIDocument?.Document;
            if (doc == null) return Result.Cancelled;
            using (var t = new Transaction(doc, "Удалить метки высоты в чистоте"))
            {
                t.Start();
                int n = ViolationMarker.DeleteOld(doc, doc.ActiveView) + ElementPainter.DeleteOld(doc, doc.ActiveView)
                        + CalloutMaker.DeleteCallouts(doc, doc.ActiveView.Name)
                        + PlanRegionTiles.DeleteOld(doc, doc.ActiveView);
                t.Commit();
                TaskDialog.Show("Высота в чистоте " + VersionInfo.Short, $"Удалено элементов: {n}");
            }
            return Result.Succeeded;
        }
    }

    internal class WindowWrapper : IWin32Window
    {
        public WindowWrapper(IntPtr h) { Handle = h; }
        public IntPtr Handle { get; }
    }
}
