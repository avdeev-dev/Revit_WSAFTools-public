using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using View = Autodesk.Revit.DB.View;

namespace VKiPT.Utilities
{
    [Transaction(TransactionMode.Manual)]
    public class SectionCommand : IExternalCommand
    {
        const string Title = "Построение разреза";

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            UIDocument uidoc = data.Application.ActiveUIDocument;
            Document doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument) return Result.Cancelled;
            if (!(doc.ActiveView is ViewPlan plan) || plan.IsTemplate)
            {
                TaskDialog.Show(Title, "Откройте план (этажа, потолка или несущих конструкций) и запустите команду снова.");
                return Result.Cancelled;
            }

            try
            {
                SectionOptions o;
                using (var f = new SectionForm(doc))
                {
                    if (f.ShowDialog(new WindowWrapper(data.Application.MainWindowHandle)) != DialogResult.OK) return Result.Cancelled;
                    o = f.Options;
                }

                var selected=uidoc.Selection.GetElementIds();
                bool auto=false,transverse=false;
                if(selected.Count>0)
                {
                    var ask=new TaskDialog(Title){MainInstruction="Способ построения разреза",
                        MainContent="По выделенным элементам: автоматические габариты с запасом 300 мм. Ручные низ, верх и глубина не используются.",
                        CommonButtons=TaskDialogCommonButtons.Cancel};
                    ask.AddCommandLink(TaskDialogCommandLinkId.CommandLink1,"По двум точкам (прежний режим)");
                    ask.AddCommandLink(TaskDialogCommandLinkId.CommandLink2,"По выделенным — вдоль горизонтали плана");
                    ask.AddCommandLink(TaskDialogCommandLinkId.CommandLink3,"По выделенным — вдоль вертикали плана");
                    var choice=ask.Show();
                    if(choice!=TaskDialogResult.CommandLink1&&choice!=TaskDialogResult.CommandLink2&&choice!=TaskDialogResult.CommandLink3)return Result.Cancelled;
                    auto=choice!=TaskDialogResult.CommandLink1;transverse=choice==TaskDialogResult.CommandLink3;
                }
                SectionResult r;
                if(auto)
                {
                    var proposal=SelectionSectionBuilder.Build(doc,plan,selected,transverse,o.Flip,300);
                    var b=proposal.Box;
                    string info=$"Элементов: {proposal.Included}; пропущено: {proposal.Skipped}.\n"+
                        $"Ширина: {U.ToMm(b.Max.X-b.Min.X):0} мм; высота: {U.ToMm(b.Max.Y-b.Min.Y):0} мм; глубина: {U.ToMm(b.Max.Z-b.Min.Z):0} мм.\n"+
                        "Запас 300 мм. Шаблон может изменить видимость и границы.";
                    if(proposal.Similar.Count>0)info+="\nПохожие разрезы (проверьте перед созданием): "+string.Join(", ",proposal.Similar);
                    if(proposal.SimilarCheckLimited)info+="\nПоиск похожих видов ограничен или часть данных недоступна.";
                    var preview=new TaskDialog(Title){MainInstruction="Подтвердите создание разреза",MainContent=info,
                        CommonButtons=TaskDialogCommonButtons.Cancel};
                    preview.AddCommandLink(TaskDialogCommandLinkId.CommandLink1,"Создать новый разрез");
                    if(preview.Show()!=TaskDialogResult.CommandLink1)return Result.Cancelled;
                    r=SectionService.CreateBox(uidoc,plan,b,o);
                    r.Log.Add($"По выделенным элементам: {proposal.Included}; пропущено: {proposal.Skipped}.");
                }
                else
                {
                    var snaps=ObjectSnapTypes.Endpoints|ObjectSnapTypes.Midpoints|ObjectSnapTypes.Nearest|
                        ObjectSnapTypes.Intersections|ObjectSnapTypes.Perpendicular|ObjectSnapTypes.Centers;
                    XYZ p1=uidoc.Selection.PickPoint(snaps,"Разрез: укажите первую точку");
                    XYZ p2=uidoc.Selection.PickPoint(snaps,"Разрез: укажите вторую точку");
                    r=SectionService.Create(uidoc,plan,p1,p2,o);
                }

                // 3. Открыть разрез; оси и уровни в связях — через команду Revit «Скрыть элементы» на активном виде
                bool post = false;
                try
                {
                if (o.Open || r.GridLinks.Count > 0)
                {
                    uidoc.ActiveView = r.View;
                    if (r.GridLinks.Count > 0)
                    {
                        var cats = new List<LinkCategory>
                        {
                            new LinkCategory { Id = new ElementId(BuiltInCategory.OST_Grids), Name = Category.GetCategory(doc, BuiltInCategory.OST_Grids)?.Name ?? "Оси" },
                            new LinkCategory { Id = new ElementId(BuiltInCategory.OST_Levels), Name = Category.GetCategory(doc, BuiltInCategory.OST_Levels)?.Name ?? "Уровни" }
                        };
                        var log = new List<string>();
                        var found = LinkElements.Collect(doc, r.View, r.GridLinks, cats, log);
                        if (found.Count > 0)
                        {
                            using (var t = new Transaction(doc, "Запомнить скрываемые оси и уровни связей"))
                            {
                                if(t.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать запись скрываемых элементов.");
                                LinkHiddenStore.Save(r.View, LinkHiddenStore.Load(r.View).Concat(found.Select(x => x.rec)));
                                if(t.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Не удалось сохранить список скрываемых элементов.");
                            }
                            uidoc.Selection.SetReferences(found.Select(x => x.r).ToList());
                            post = true;
                            r.Log.Add($"Оси и уровни связей: подготовлено к скрытию {found.Count} элементов.");
                        }
                        else r.Log.Add("Оси и уровни в связях на разрезе не найдены.");
                    }
                }

                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                catch (Exception ex) { post=false; CrashLog.Write(ex,"разрез: постобработка"); r.Log.Add("Разрез создан; постобработка не завершена: "+ex.Message); }
                if(post)
                {
                    try
                    {
                        var command=RevitCommandId.LookupPostableCommandId(PostableCommand.HideElements);
                        if(data.Application.CanPostCommand(command))
                        {
                            data.Application.PostCommand(command);
                            r.Log.Add("Команда скрытия поставлена в очередь Revit; результат проверьте на разрезе.");
                        }
                        else r.Log.Add("Команда скрытия сейчас недоступна; скройте выбранные элементы вручную.");
                    }
                    catch(Exception ex){CrashLog.Write(ex,"разрез: скрытие");r.Log.Add("Команда скрытия не запущена: "+ex.Message);}
                }
                TaskDialog.Show(Title,string.Join("\n",r.Log));
                return Result.Succeeded;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            catch (Exception ex)
            {
                CrashLog.Write(ex,"построение разреза");
                message = ex.Message;
                TaskDialog.Show(Title + " — ошибка", ex.ToString());
                return Result.Failed;
            }
        }
    }
}
