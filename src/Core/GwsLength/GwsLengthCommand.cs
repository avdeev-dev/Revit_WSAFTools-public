using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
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

                // Capture identity before progress starts pumping the UI.
                // Never apply calculated results to a different document/view.
                var viewId=view.Id;
                var levelId=view.GenLevel.Id;
                var owner = new WindowWrapper(commandData.Application.MainWindowHandle);
                var progress = new ProgressForm();
                string cancellationReason="Расчёт отменён.";
                GwsAnalysisResult analysis;
                GwsRenderResult rendered;
                var watchedSources=new List<Tuple<GwsModelSource,Transform>>();
                bool modelChanged=false;
                void ContextLost()
                {
                    cancellationReason="Активный документ, вид, уровень, выбранные шахты или связанные модели изменились. Запустите расчёт повторно.";
                    throw new OperationCanceledException(cancellationReason);
                }
                bool SourceValid(GwsModelSource source)
                    => source.Doc!=null&&source.Doc.IsValidObject&&source.Instance!=null&&source.Instance.IsValidObject&&
                       source.Instance.GetLinkDocument()==source.Doc;
                void VerifyContext()
                {
                    bool valid;
                    try
                    {
                        valid=!modelChanged&&doc.IsValidObject&&commandData.Application.ActiveUIDocument?.Document==doc&&
                            view.IsValidObject&&doc.ActiveView?.Id==viewId&&view.GenLevel?.Id==levelId&&
                            shafts.All(s=>s.IsValidObject)&&watchedSources.All(w=>SourceValid(w.Item1)&&
                                w.Item1.Instance.GetTotalTransform().AlmostEqual(w.Item2));
                    }
                    catch{valid=false;} // Unreadable/invalid Revit object means the input is no longer trustworthy.
                    if(!valid)ContextLost();
                }
                void WatchSource(GwsModelSource source,bool initial)
                {
                    if(source.Instance==null)return; // Host pseudo-source is already guarded.
                    bool valid;
                    Transform current=null;
                    try
                    {
                        valid=SourceValid(source);
                        if(valid)current=source.Instance.GetTotalTransform();
                        if(valid&&initial)valid=current.AlmostEqual(source.ToHost);
                    }
                    catch{valid=false;}
                    if(!valid)ContextLost();
                    if(!watchedSources.Any(w=>w.Item1.Key==source.Key))
                        watchedSources.Add(Tuple.Create(source,current));
                }
                // API runs on the originating command thread. Detect committed
                // changes from any re-entrant add-in while progress pumps WPF.
                var revitApplication=commandData.Application.Application;
                EventHandler<DocumentChangedEventArgs> onChanged=(sender,args)=>
                {
                    try
                    {
                        var changed=args.GetDocument();
                        if(changed==doc||watchedSources.Any(w=>w.Item1.Doc==changed))modelChanged=true;
                    }
                    catch{modelChanged=true;}
                };
                revitApplication.DocumentChanged+=onChanged;
                try
                {
                    foreach(var source in arSources.Concat(krSources))WatchSource(source,true);
                    VerifyContext();
                    progress.Show(owner);
                    VerifyContext();
                    var guardedProgress=new GuardedProgress(progress,VerifyContext);
                    analysis = new GwsLengthAnalyzer(settings).Run(doc, view, arSources, krSources, shafts,
                        guardedProgress, () => progress.CancelRequested,
                        (shaft,lots)=>
                        {
                            VerifyContext();
                            string chosen=ChooseShaftLot(commandData.Application.MainWindowHandle,shaft,lots);
                            VerifyContext();
                            return chosen;
                        },
                        source=>WatchSource(source,false));

                    if(progress.CancelRequested)throw new OperationCanceledException("Расчёт отменён.");
                    VerifyContext();
                    if(doc.IsReadOnly||doc.IsModifiable)
                    {
                        cancellationReason="Документ недоступен для начала новой транзакции.";
                        throw new OperationCanceledException(cancellationReason);
                    }

                    using (var group = new TransactionGroup(doc, "Расчёт длины ГВС от шахты"))
                    {
                        if(group.Start()!=TransactionStatus.Started)
                            throw new InvalidOperationException("Не удалось открыть группу транзакций расчёта ГВС.");
                        using (var transaction = new Transaction(doc, "Построение результатов расчёта ГВС"))
                        {
                            if(transaction.Start()!=TransactionStatus.Started)
                                throw new InvalidOperationException("Не удалось открыть транзакцию расчёта ГВС.");
                            rendered = GwsLengthRenderer.Apply(doc, view, analysis, settings, guardedProgress,
                                () => progress.CancelRequested);
                            if(progress.CancelRequested)throw new OperationCanceledException("Расчёт отменён.");
                            VerifyContext();
                            if (transaction.Commit() != TransactionStatus.Committed)
                                throw new InvalidOperationException("Revit не зафиксировал результаты расчёта ГВС.");
                        }
                        if (group.Assimilate() != TransactionStatus.Committed)
                            throw new InvalidOperationException("Группа транзакций расчёта ГВС не была зафиксирована.");
                    }
                }
                catch (OperationCanceledException)
                {
                    if(!progress.IsDisposed){progress.Close();progress.Dispose();}
                    TaskDialog.Show(Title, cancellationReason+"\nИзменения чертежа не сохранены.");
                    return Result.Cancelled;
                }
                finally
                {
                    revitApplication.DocumentChanged-=onChanged;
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

        // A dispatcher pump can process more than the progress window. Guard
        // both sides of each Phase/Report, so no geometry or model operation
        // resumes after a context change (including progress at final commit).
        sealed class GuardedProgress:IProgressSink
        {
            readonly IProgressSink progress;
            readonly Action verify;
            public GuardedProgress(IProgressSink progress,Action verify){this.progress=progress;this.verify=verify;}
            public void Phase(string text,int total){verify();progress.Phase(text,total);verify();}
            public void Report(int current){verify();progress.Report(current);verify();}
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
                    "Зелёным: допустимо по расчётной оценке (без полной 3D проверки диаметра, зазора и подвода).\n" +
                    "Приборов без допустимого маршрута: " + analysis.Unserved.Count + "\n" +
                    "Красным: подтверждённое превышение — " + rendered.FailedShafts + "\n" +
                    "Оранжевым: результат или вертикальная ось не подтверждены — " + analysis.UnknownShaftIds.Count + "\n" +
                    "Построено сегментов трасс: " + rendered.Lines + "; прямые диагностические линии не строятся"+"; подписей: " + rendered.Notes + "\n" +
                    "Фильтр: " + rendered.FilterName +
                    shaftDetails + assignments + unserved + issues + warnings + (report==null?"":"\n\nПодробный расчёт: "+report)
            };
            if(report!=null)
            {
                dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1,"Открыть подробный отчёт");
                dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink2,"Открыть папку с отчётом");
            }
            var action=dialog.Show();
            if(report!=null&&(action==TaskDialogResult.CommandLink1||action==TaskDialogResult.CommandLink2))
            {
                try
                {
                    string path=action==TaskDialogResult.CommandLink2?System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(report)):report;
                    if(action==TaskDialogResult.CommandLink2&&!System.IO.Directory.Exists(path))throw new System.IO.DirectoryNotFoundException(path);
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo{FileName=path,UseShellExecute=true});
                }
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
