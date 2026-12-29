using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using VKiPT.Utilities;

namespace VKiPT.Utilities.GwsLength
{
    [Transaction(TransactionMode.Manual)]
    public class GwsLengthCommand : IExternalCommand
    {
        const string Title = "Расчёт длины ГВС от шахты";

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            Document doc = uidoc?.Document;
            if (doc == null) return Result.Cancelled;
            if (!(doc.ActiveView is ViewPlan view) || view.IsTemplate || view.GenLevel == null)
            {
                TaskDialog.Show(Title, "Откройте план этажа и запустите расчёт на нём.");
                return Result.Cancelled;
            }

            try
            {
                var settings = GwsLengthSettings.Load(doc);
                var sources = GwsModelSource.Collect(doc);
                if (sources.Count == 0)
                {
                    TaskDialog.Show(Title, "Не найдены загруженные связанные модели. Подключите модели АР и КР и повторите запуск.");
                    return Result.Cancelled;
                }

                var settingsDialog = new GwsLengthSettingsDialog(commandData.Application.MainWindowHandle, doc, sources, settings);
                if (!settingsDialog.ShowDialog()) return Result.Cancelled;
                settings.Save(doc);

                IList<GwsModelSource> arSources = sources.Where(x => settings.ArSourceKeys.Contains(x.Key)).ToList();
                IList<GwsModelSource> krSources = sources.Where(x => settings.KrSourceKeys.Contains(x.Key)).ToList();
                if (arSources.Count == 0 || krSources.Count == 0)
                {
                    TaskDialog.Show(Title, "Необходимо выбрать хотя бы одну связь АР и одну связь КР.");
                    return Result.Cancelled;
                }

                IList<Reference> picked;
                try
                {
                    picked = uidoc.Selection.PickObjects(ObjectType.Element, new GwsShaftSelectionFilter(),
                        "Выберите одну или несколько шахт ГВС в категории «Обобщённые модели», затем нажмите «Готово».");
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }

                List<Element> shafts = picked.Select(x => doc.GetElement(x.ElementId))
                    .Where(x => x != null)
                    .GroupBy(x => x.Id.Value)
                    .Select(x => x.First())
                    .ToList();
                if (shafts.Count == 0)
                {
                    TaskDialog.Show(Title, "Не выбрано ни одной шахты категории «Обобщённые модели».");
                    return Result.Cancelled;
                }

                var owner = new WindowWrapper(commandData.Application.MainWindowHandle);
                var progress = new ProgressForm();
                GwsAnalysisResult analysis;
                GwsRenderResult rendered;
                try
                {
                    progress.Show(owner);
                    analysis = new GwsLengthAnalyzer(settings).Run(doc, view, arSources, krSources, shafts,
                        progress, () => progress.CancelRequested,
                        (shaft,lots)=>ChooseShaftLot(commandData.Application.MainWindowHandle,shaft,lots));

                    if (progress.CancelRequested) throw new OperationCanceledException("Расчёт отменён.");

                    using (var group = new TransactionGroup(doc, "Расчёт длины ГВС от шахты"))
                    {
                        group.Start();
                        using (var transaction = new Transaction(doc, "Построение результатов расчёта ГВС"))
                        {
                            transaction.Start();
                            rendered = GwsLengthRenderer.Apply(doc, view, analysis, settings, progress,
                                () => progress.CancelRequested);
                            if (transaction.Commit() != TransactionStatus.Committed)
                                throw new InvalidOperationException("Revit не зафиксировал результаты расчёта ГВС.");
                        }
                        if (group.Assimilate() != TransactionStatus.Committed)
                            throw new InvalidOperationException("Группа транзакций расчёта ГВС не была зафиксирована.");
                    }
                }
                catch (OperationCanceledException)
                {
                    TaskDialog.Show(Title, "Расчёт отменён. Изменения чертежа не сохранены.");
                    return Result.Cancelled;
                }
                finally
                {
                    if (!progress.IsDisposed) { progress.Close(); progress.Dispose(); }
                }

                ShowSummary(shafts.Count, analysis, rendered);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                try { CrashLog.Write(ex, Title); } catch { }
                TaskDialog.Show(Title + " — ошибка", ex.Message + "\n\nПодробности записаны в журнал WFAS_Tools.");
                return Result.Failed;
            }
        }

        static string ChooseShaftLot(IntPtr owner,Element shaft,IList<GwsShaftLot> lots)
        {
            var dialog=new FluentDialog(owner,"Выбор лота шахты",620,430,480,300);
            var panel=new System.Windows.Controls.StackPanel();
            panel.Children.Add(dialog.Text("Шахта примыкает к нескольким лотам текущего этажа. Выберите один обслуживаемый лот. Отмена оставит эту шахту неопределённой.",12,dialog.Muted));
            panel.Children.Add(dialog.Text(shaft.Name+" (ID "+shaft.Id.Value+")",12));
            var buttons=new List<System.Windows.Controls.RadioButton>();
            foreach(var lot in lots)
            {
                var radio=new System.Windows.Controls.RadioButton{
                    Content=dialog.Text(lot.Room.LotName+" №"+lot.Room.LotNumber+" — "+lot.Room.Source.DisplayName,12),
                    GroupName="GwsShaftLot",Margin=new System.Windows.Thickness(4,8,4,8),
                    Foreground=dialog.Ink,IsChecked=false
                };
                buttons.Add(radio);
                panel.Children.Add(radio);
            }
            dialog.SetBody(dialog.Scroll(panel));
            int chosen=-1;
            dialog.SetActions("Выбрать лот",()=>
            {
                chosen=buttons.FindIndex(b=>b.IsChecked==true);
                return chosen>=0;
            });
            return dialog.ShowDialog()==true&&chosen>=0?lots[chosen].Room.LotKey:null;
        }

        static void ShowSummary(int selectedShafts, GwsAnalysisResult analysis, GwsRenderResult rendered)
        {
            int reachableShafts = analysis.Shafts.Count(x => x.Reachable.Count > 0);
            int matchingShafts = analysis.Shafts.Count(x => x.HasMatchingFixtures);
            string shaftDetails = analysis.Shafts.Count == 0 ? "" :
                "\n\nПо шахтам (доступные / приборов в лоте):\n" +
                string.Join("\n", analysis.Shafts.Take(8).Select(x => x.Shaft.DisplayName + ": " +
                    x.Reachable.Count + " / " + x.MatchingFixtureCount + "; назначено "+analysis.Assignments.Count(y=>y.Shaft.Element.Id==x.Shaft.Element.Id)+" (лот: "+x.Shaft.LotName+" №"+x.Shaft.LotNumber+")" +
                    (x.DisplayRoute != null ? " — " + (x.DisplayRoute.TotalMm / 1000.0).ToString("0.00", System.Globalization.CultureInfo.CurrentCulture) + " м" : "")));
            string assignments = analysis.Assignments.Count == 0 ? "" :
                "\n\nНазначение приборов (первые 8):\n" +
                string.Join("\n", analysis.Assignments.Take(8).Select(x => x.Fixture.FamilyName + " ID "+x.Fixture.ElementId+" → " +
                    x.Shaft.DisplayName + ": " + (x.TotalMm / 1000.0).ToString("0.00", System.Globalization.CultureInfo.CurrentCulture) + " м"));
            string unserved = analysis.Unserved.Count == 0 ? "" :
                "\n\nБез маршрута (первые 8):\n" +
                string.Join("\n", analysis.Unserved.Take(8).Select(x => x.FamilyName + " ID "+x.ElementId+" — лот " + x.LotName + " №" + x.LotNumber));
            string warnings = analysis.Warnings.Count == 0 ? "" :
                "\n\nЗамечания:\n" + string.Join("\n", analysis.Warnings.Take(10).Select(x => "• " + x)) +
                (analysis.Warnings.Count > 10 ? "\n… и ещё " + (analysis.Warnings.Count - 10) : "");
            string issues="\n\nНеопределённые шахты:\n"+string.Join("\n",analysis.ShaftIssues);
            string pairs="\n\nПроверки пар:\n"+string.Join("\n",analysis.Shafts.SelectMany(x=>x.PairDetails.Select(p=>x.Shaft.DisplayName+" → "+p)));
            string report=null;
            try
            {
                report=LogSender.SavePreview("WFAS GWS "+VersionInfo.Version+"\nУровень: "+analysis.LevelName+
                    "\nШахты: "+selectedShafts+"; приборы: "+analysis.FixtureCount+
                    "\nПолы АР: "+analysis.FloorCount+"; плиты КР: "+analysis.SlabCount+"; препятствия: "+analysis.ObstacleCount+" (шахт: "+analysis.ShaftObstacleCount+")"+shaftDetails+assignments+unserved+issues+pairs+
                    "\n\nШахты-препятствия по экземплярам связей (в диапазоне этажа):\n"+string.Join("\n",analysis.ShaftSources)+
                    "\n\nВсе приборы и решения:\n"+string.Join("\n",analysis.FixtureDecisions)+
                    "\n\nИсключённые приборы рядом с выбранными шахтами:\n"+string.Join("\n",analysis.FixtureExclusions)+
                    "\n\nВсе замечания:\n"+string.Join("\n",analysis.Warnings));
            }
            catch(Exception ex){warnings+="\nНе удалось сохранить подробный отчёт: "+ex.Message;}
            var dialog = new TaskDialog(Title)
            {
                MainInstruction = "Расчёт длины ГВС завершён",
                MainContent =
                    "Уровень: " + analysis.LevelName + " (" + (analysis.LevelMm/1000).ToString("0.000") + " м)\n" +
                    "Выбрано шахт: " + selectedShafts + "\n" +
                    "Шахт с определённым помещением и перекрытием: " + analysis.Shafts.Count + "\n" +
                    "Шахт, от которых найден хотя бы один маршрут: " + reachableShafts + "\n" +
                    "Шахт с приборами в том же лоте: " + matchingShafts + "\n" +
                    "Обнаружено сантехнических приборов: " + analysis.FixtureCount + "\n" +
                    "Шахт-препятствий в диапазоне этажа: "+analysis.ShaftObstacleCount+"\n"+
                    "Допустимых маршрутов (все пары): " + analysis.RouteCount + "\n" +
                    "Назначено приборов уникальным шахтам: "+analysis.Assignments.Count+"\n" +
                    "Показано расчётных/диагностических пар: "+rendered.DisplayedRoutes+"; отметок непроверенных шахт: "+rendered.UnknownShaftNotes+"; приборов без расчётной пары: "+rendered.UnpairedFixtureNotes+"\n" +
                    "Диагностических результатов (включая нижние границы): "+analysis.Shafts.Sum(x=>x.DiagnosticRoutes.Count)+"\n" +
                    "Зелёным: допустимые маршруты (если включено отображение).\n" +
                    "Приборов без допустимого маршрута: " + analysis.Unserved.Count + "\n" +
                    "Красным: подтверждённое превышение — " + rendered.FailedShafts + "\n" +
                    "Оранжевым: результат не определён — " + analysis.UnknownShaftIds.Count + "\n" +
                    "Построено сегментов трасс: " + rendered.Lines + "; прямые диагностические линии не строятся"+"; подписей: " + rendered.Notes + "\n" +
                    "Фильтр: " + rendered.FilterName +
                    shaftDetails + assignments + unserved + issues + warnings + (report==null?"":"\n\nПодробный расчёт: "+report)
            };
            if(report!=null)dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1,"Открыть подробный отчёт");
            if(dialog.Show()==TaskDialogResult.CommandLink1)
            {
                try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo{FileName=report,UseShellExecute=true});}
                catch(Exception ex){TaskDialog.Show(Title,"Отчёт сохранён: "+report+"\n"+ex.Message);}
            }
        }
    }

    internal sealed class GwsShaftSelectionFilter : ISelectionFilter
    {
        public bool AllowElement(Element element)
        {
            try
            {
                return element != null && element.Category != null &&
                    element.Category.Id.Value == (long)BuiltInCategory.OST_GenericModel &&
                    !(element is ElementType);
            }
            catch { return false; }
        }

        public bool AllowReference(Reference reference, XYZ position) => false;
    }
}
