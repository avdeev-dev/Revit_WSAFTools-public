using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using TaskDialogResult = Autodesk.Revit.UI.TaskDialogResult;
using TaskDialogCommonButtons = Autodesk.Revit.UI.TaskDialogCommonButtons;

namespace VKiPT.Utilities
{
    [Transaction(TransactionMode.Manual)]
    public class RiserNumberingCommand : IExternalCommand
    {
        static readonly string Title = "Нумерация стояков " + VersionInfo.Short;

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            UIDocument uidoc = data.Application.ActiveUIDocument;
            Document doc = uidoc?.Document;
            if (doc == null) return Result.Cancelled;
            if (doc.IsFamilyDocument) { TaskDialog.Show(Title, "Команда работает в проекте."); return Result.Cancelled; }

            var owner = new WindowWrapper(data.Application.MainWindowHandle);
            try
            {
                var s = RiserSettings.Load();
                HashSet<string> systems;
                List<double> levelZs;
                using (var form = new RiserForm(uidoc, s))
                {
                    if (form.ShowDialog(owner) != DialogResult.OK) return Result.Cancelled;
                    systems = form.SelectedSystems;
                    levelZs = form.LevelZs;
                }
                if(!doc.IsValidObject||!Equals(data.Application.ActiveUIDocument?.Document,doc))return Result.Cancelled;
                s.Save();

                var scope = (RiserScope)s.Scope;
                // The active view chooses whole risers, not a fresh floor sequence.
                // Explicit project-wide or selected renumbering remains available.
                var mode = scope==RiserScope.ActiveView?RiserMode.KeepExisting:(RiserMode)s.Mode;
                ICollection<ElementId> selection = uidoc.Selection.GetElementIds();
                if (scope == RiserScope.Selected && selection.Count == 0)
                { TaskDialog.Show(Title, "Нет выбранных элементов."); return Result.Cancelled; }

                // для выбранных элементов — спросить, как нумеровать
                if (scope == RiserScope.Selected || scope == RiserScope.RiserStart)
                {
                    var ask = new TaskDialog(Title)
                    {
                        MainInstruction = "Как нумеровать выбранные стояки?",
                        CommonButtons = TaskDialogCommonButtons.Cancel
                    };
                    ask.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Продолжить нумерацию с учётом текущих номеров",
                        "Стояки с номерами сохранят их, новые получат следующие свободные номера системы.");
                    ask.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Создать новую нумерацию для выбранных стояков",
                        "Номера с «Начать с №» для каждой системы (в окне — столбец таблицы систем).");
                    var r = ask.Show();
                    if (r == TaskDialogResult.CommandLink1) mode = RiserMode.KeepExisting;
                    else if (r == TaskDialogResult.CommandLink2) mode = RiserMode.StartFrom;
                    else return Result.Cancelled;
                }

                ElementId picked = null;
                if (scope == RiserScope.RiserStart)
                {
                    try
                    {
                        picked = uidoc.Selection.PickObject(ObjectType.Element, new VerticalPipeFilter(),
                            "Выберите отрезок трубы в самом низу стояка").ElementId;
                    }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
                }

                if(!doc.IsValidObject||!Equals(data.Application.ActiveUIDocument?.Document,doc))return Result.Cancelled;
                var viewId=doc.ActiveView.Id;
                var selectedIds=new HashSet<ElementId>(selection);
                bool modelChanged=false;
                void CheckContext(bool verifySelection=false)
                {
                    var active=data.Application.ActiveUIDocument;
                    if(modelChanged||!doc.IsValidObject||doc.IsReadOnly||active==null||!Equals(active.Document,doc)||doc.ActiveView.Id!=viewId||
                        (verifySelection&&scope==RiserScope.Selected&&!selectedIds.SetEquals(active.Selection.GetElementIds())))
                        throw new OperationCanceledException("Модель, вид или выбранные элементы изменились; повторите нумерацию.");
                }
                try{CheckContext(true);}catch(OperationCanceledException ex){TaskDialog.Show(Title,ex.Message);return Result.Cancelled;}
                var opts = new RiserModelOptions
                {
                    SystemParam = s.SystemParam,
                    MinRiserHeightMm = s.MinRiserHeightMm,
                    LevelZs = levelZs,
                    LevelRule = s.LevelRule,
                    KeepTrunkNumber = s.KeepTrunkNumber,
                    MaxOffsetMm = s.MaxOffsetMm
                };
                var nopt = new RiserNumberingOptions
                {
                    Mode = mode, NumberParam = s.NumberParam, Format = s.Format, ShortFormat = s.ShortFormat,
                    NumberShort = s.NumberShort, IncludeFittings = s.IncludeFittings, Order = s.Order,
                    BandMm = s.BandMm, Start = s.Start
                };
                if (doc.ActiveView is ViewPlan vp)
                {
                    nopt.Right = vp.RightDirection;
                    nopt.Up = vp.UpDirection;
                }

                RiserReport rep;
                RiserModel model;
                var notes = new List<string>();
                var progress = new ProgressForm();
                var guardedProgress=new GuardedRiserProgress(progress,()=>CheckContext());
                var application=data.Application.Application;
                EventHandler<Autodesk.Revit.DB.Events.DocumentChangedEventArgs> changed=(sender,e)=>modelChanged=true;
                application.DocumentChanged+=changed;
                bool watching=true;
                try
                {
                    progress.Show(owner);
                    CheckContext();
                    model = new RiserModel(doc, opts);
                    model.Build(guardedProgress);

                    // область: какие деревья стояков нумеруем
                    List<RiserUnit> roots, shorts;
                    if (scope == RiserScope.RiserStart)
                    {
                        var col = model.ColumnOf.TryGetValue(picked, out var c) ? c : null;
                        if (col == null) { progress.Close(); TaskDialog.Show(Title, "Выбранная труба не вертикальная."); return Result.Cancelled; }
                        if (col.IsShort)
                        {
                            roots = new List<RiserUnit>();
                            shorts = model.ShortUnits.Where(u => u.Nodes[0].Col == col).ToList();
                            if (!s.NumberShort) notes.Add("Выбранный отрезок — подъём/опуск, а их нумерация выключена.");
                        }
                        else
                        {
                            var priorRoot=model.Units.FirstOrDefault(u=>u.Elements.Any(e=>e.Id==picked))?.Root;
                            if(priorRoot!=null&&priorRoot.Subtree().Any(u=>u.Nodes.Any(nd=>model.AmbiguousParents.Contains(nd.Col))))
                            {
                                progress.Close();TaskDialog.Show(Title,"Выбранный стояк имеет неоднозначное соединение с несколькими родителями. Нумерация не выполнена.");return Result.Cancelled;
                            }
                            var unit = mode==RiserMode.KeepExisting
                                ? model.Units.FirstOrDefault(u=>u.Elements.Any(e=>e.Id==picked))?.Root
                                : model.DetachAt(picked);
                            roots = unit != null ? new List<RiserUnit> { unit } : new List<RiserUnit>();
                            shorts = new List<RiserUnit>();
                        }
                    }
                    else
                    {
                        HashSet<ElementId> seeds = null;
                        if (scope == RiserScope.ActiveView)
                            seeds = new HashSet<ElementId>(new FilteredElementCollector(doc, doc.ActiveView.Id)
                                .WherePasses(new ElementMulticategoryFilter(new[] { BuiltInCategory.OST_PipeCurves,
                                    BuiltInCategory.OST_PipeFitting, BuiltInCategory.OST_PipeAccessory }))
                                .ToElementIds());
                        else if (scope == RiserScope.Selected)
                            seeds = new HashSet<ElementId>(selection);

                        if (seeds == null)
                        {
                            roots = model.Units.Where(u => u.Parent == null).ToList();
                            shorts = model.ShortUnits.ToList();
                        }
                        else
                        {
                            var cols = new HashSet<RiserColumn>(seeds.Where(model.ColumnOf.ContainsKey).Select(id => model.ColumnOf[id]));
                            // весь стояк по высоте: берём корень дерева, в котором есть колонна из области
                            roots = model.Units.Where(u => u.Nodes.Any(nd => cols.Contains(nd.Col)))
                                .Select(u => u.Root).Distinct().ToList();
                            shorts = model.ShortUnits.Where(u => cols.Contains(u.Nodes[0].Col)).ToList();
                        }
                    }

                    roots = roots.Where(u => systems.Contains(u.System)).ToList();
                    shorts = shorts.Where(u => systems.Contains(u.System)).ToList();
                    if (roots.Count == 0 && (shorts.Count == 0 || !s.NumberShort))
                    {
                        progress.Close();
                        TaskDialog.Show(Title, "В выбранной области не найдено стояков отмеченных систем." +
                                               (notes.Count > 0 ? "\n\n" + string.Join("\n", notes) : ""));
                        return Result.Cancelled;
                    }

                    CheckContext(true);
                    application.DocumentChanged-=changed;watching=false;
                    var ids=roots.SelectMany(u=>u.Subtree()).Concat(s.NumberShort?shorts:Enumerable.Empty<RiserUnit>())
                        .SelectMany(u=>u.Elements).Select(e=>e.Id).Distinct().ToList();
                    var topology=ConnectorTopologySnapshot.Capture(doc,ids);
                    using(var group=new TransactionGroup(doc,"Безопасная нумерация стояков"))
                    {
                        if(group.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать группу нумерации.");
                        using(var t=new Transaction(doc,"Нумерация стояков"))
                        {
                            if(t.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать нумерацию.");
                            var guard=ModelEditSafety.Attach(t);
                            rep=RiserNumbering.Apply(doc,model,roots,shorts,nopt,guardedProgress);
                            CheckContext(true);
                            doc.Regenerate();
                            topology.Verify(doc);
                            RiserNumbering.VerifyWrites(doc,nopt.NumberParam,rep);
                            if(t.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил запись номеров стояков. "+guard.Reason);
                        }
                        topology.Verify(doc);RiserNumbering.VerifyWrites(doc,nopt.NumberParam,rep);
                        CheckContext(true);
                        if(group.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Изменения номеров не зафиксированы.");
                    }
                }
                catch (OperationCanceledException ex)
                {
                    TaskDialog.Show(Title, "Нумерация отменена. Изменения в модель не внесены.\n"+ex.Message);
                    return Result.Cancelled;
                }
                finally
                {
                    if(watching)application.DocumentChanged-=changed;
                    if (!progress.IsDisposed) { progress.Close(); progress.Dispose(); }
                }

                // итог
                notes.AddRange(rep.Notes.Take(20));
                if(rep.Notes.Count>20)notes.Add("Дополнительных замечаний: "+(rep.Notes.Count-20));
                string modeText = mode == RiserMode.Rewrite ? "перезапись" : mode == RiserMode.StartFrom ? "новая нумерация с заданных номеров" : "с учётом текущих номеров";
                var lines = rep.BySystem.OrderBy(k => k.Key, NaturalComparer.Instance)
                    .Select(k => $"{(k.Key.Length > 0 ? k.Key : "<без системы>")}: стояков {k.Value.risers}" +
                                 (k.Value.branches > 0 ? $", ответвлений {k.Value.branches}" : "") +
                                 (k.Value.shorts > 0 ? $", подъёмов/опусков {k.Value.shorts}" : ""));
                if (rep.NoParam > 0)
                    notes.Add($"Пропущено по параметру «{s.NumberParam}»: {rep.NoParam}; из них неоднозначных: {rep.AmbiguousParam}, только чтение: {rep.ReadOnly}, не текстовых: {rep.WrongStorage}.");
                if(rep.SkippedTrees>0)notes.Add("Пропущено целых стояков/подъёмов из-за неоднозначности: "+rep.SkippedTrees);

                var td = new TaskDialog(Title)
                {
                    MainInstruction = $"Пронумеровано стояков: {rep.Risers}" + (rep.Branches > 0 ? $" (+ ответвлений: {rep.Branches})" : "") +
                                      (rep.Shorts > 0 ? $", подъёмов/опусков: {rep.Shorts}" : ""),
                    MainContent = $"Режим: {modeText}. Параметр: «{s.NumberParam}».\n" +
                                  $"Элементов изменено: {rep.Changed}, без изменений: {rep.Same}.\n\n" +
                                  string.Join("\n", lines) +
                                  (notes.Count > 0 ? "\n\n" + string.Join("\n", notes) : ""),
                    CommonButtons = TaskDialogCommonButtons.Close
                };
                td.Show();
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show(Title + " — ошибка", ex.ToString());
                return Result.Failed;
            }
        }

        private sealed class GuardedRiserProgress:IProgressSink
        {
            private readonly IProgressSink _view;
            private readonly Action _check;
            internal GuardedRiserProgress(IProgressSink view,Action check){_view=view;_check=check;}
            public void Phase(string text,int total){_check();_view.Phase(text,total);_check();}
            public void Report(int current){_check();_view.Report(current);_check();}
        }

        class VerticalPipeFilter : ISelectionFilter
        {
            public bool AllowElement(Element e) => e is Pipe p && RiserModel.IsVertical(p, 5, out _);
            public bool AllowReference(Reference r, XYZ p) => false;
        }
    }
}
