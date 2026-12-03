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

namespace VKiPT.Utilities
{
    [Transaction(TransactionMode.Manual)]
    public class CopyInsertCommand : IExternalCommand
    {
        const string Title = "Копировать с присоединением";

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            UIDocument uidoc = data.Application.ActiveUIDocument;
            Document doc = uidoc?.Document;
            if (doc == null) return Result.Cancelled;
            var owner = new WindowWrapper(data.Application.MainWindowHandle);
            try
            {
                // 1. Узел: выделенные заранее элементы или выбор
                var ids = uidoc.Selection.GetElementIds().Where(id => new NodeFilter().AllowElement(doc.GetElement(id))).ToList();
                if (ids.Count == 0)
                {
                    try
                    {
                        ids = uidoc.Selection.PickObjects(ObjectType.Element, new NodeFilter(),
                            "Выберите копируемые элементы (тройник, заглушку, арматуру…) и нажмите «Готово»").Select(r => r.ElementId).ToList();
                    }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
                }
                var g = CopyInsertService.Analyze(doc, ids, out string err);
                if (g == null) { TaskDialog.Show(Title, err); return Result.Cancelled; }

                bool levelsMode;
                List<CiLevel> selectedLevels, allLevels;
                CiOptions options;
                using (var f = new CopyInsertForm(doc, g))
                {
                    if (f.ShowDialog(owner) != DialogResult.OK) return Result.Cancelled;
                    // Capture the result before WinForms disposes the controls.
                    levelsMode = f.LevelsMode;
                    selectedLevels = f.SelectedLevels;
                    allLevels = f.AllLevels;
                    options = f.Options;
                }

                var log = new List<string>();
                using (var tg = new TransactionGroup(doc, Title))
                {
                    if (tg.Start() != TransactionStatus.Started)
                        throw new InvalidOperationException("Не удалось начать группу копирования.");
                    if (levelsMode)
                    {
                        var progress = new ProgressForm();
                        try { progress.Show(owner); log.AddRange(CopyInsertService.CopyToLevels(doc, g, selectedLevels, allLevels, options, progress)); }
                        catch (OperationCanceledException)
                        {
                            if (tg.GetStatus() == TransactionStatus.Started && tg.RollBack() != TransactionStatus.RolledBack)
                                throw new InvalidOperationException("Не удалось откатить группу копирования.");
                            return Result.Cancelled;
                        }
                        finally { if (!progress.IsDisposed) { progress.Close(); progress.Dispose(); } }
                    }
                    else
                    {
                        int n = 0;
                        while (true)
                        {
                            Reference r;
                            try { r = uidoc.Selection.PickObject(ObjectType.PointOnElement, new PipeFilter(), "Укажите место врезки на трубе (Esc — завершить)"); }
                            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { break; }
                            var pipe = doc.GetElement(r.ElementId) as Pipe;
                            if (pipe == null) continue;
                            string res = CopyInsertService.InsertAt(doc, g, pipe, r.GlobalPoint, options);
                            n++;
                            log.Add($"Место {n} (труба ID {pipe.Id.Value}): {(res.StartsWith("OK") ? "врезано" + res.Substring(2) : res)}.");
                        }
                    }
                    if (tg.Assimilate() != TransactionStatus.Committed)
                        throw new InvalidOperationException("Группа копирования не подтверждена.");
                }

                int ok = log.Count(l => l.Contains("врезано"));
                if (log.Count > 0)
                    TaskDialog.Show(Title, $"Врезано узлов: {ok}.\n\n" + string.Join("\n", log));
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show(Title + " — ошибка", ex.ToString());
                return Result.Failed;
            }
        }

        class NodeFilter : ISelectionFilter
        {
            public bool AllowElement(Element e) =>
                e is FamilyInstance fi && fi.MEPModel?.ConnectorManager != null || e is Pipe;
            public bool AllowReference(Reference r, XYZ p) => false;
        }

        class PipeFilter : ISelectionFilter
        {
            public bool AllowElement(Element e) => e is Pipe;
            public bool AllowReference(Reference r, XYZ p) => true;
        }
    }
}
