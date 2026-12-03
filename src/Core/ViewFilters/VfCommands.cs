using System;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

namespace VKiPT.Utilities
{
    [Transaction(TransactionMode.Manual)]
    public class VfCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            if (data.Application.ActiveUIDocument?.Document == null) return Result.Cancelled;
            if (data.Application.ActiveUIDocument.Document.IsFamilyDocument) { TaskDialog.Show("Фильтры видов", "Команда работает в проекте."); return Result.Cancelled; }
            try
            {
                using (var f = new VfForm(data.Application))
                    f.ShowDialog(new WindowWrapper(data.Application.MainWindowHandle));
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show("Фильтры видов — ошибка", ex.ToString());
                return Result.Failed;
            }
        }
    }

    /// <summary>Быстрая кнопка: применить сохранённые настройки к активному виду без окон; ненастроенная — открыть настройку.</summary>
    public abstract class VfPresetCommand : IExternalCommand
    {
        protected abstract int Index { get; }

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var uidoc = data.Application.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null || doc.IsFamilyDocument) return Result.Cancelled;
            try
            {
                var presets = VfStore.Load();
                var p = presets[Index];
                if (p.Empty)
                {
                    using (var f = new VfForm(data.Application, Index))
                        f.ShowDialog(new WindowWrapper(data.Application.MainWindowHandle));
                    return Result.Succeeded;
                }
                var log = VfService.Apply(doc, doc.ActiveView, p.Links, p.Cats, LinkSettings.Load());
                // окно — только если что-то пошло не так
                if (log.Count > 1)
                    TaskDialog.Show($"«{p.Name}»", string.Join("\n", log));
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show("Фильтры видов — ошибка", ex.ToString());
                return Result.Failed;
            }
        }
    }

    [Transaction(TransactionMode.Manual)] public class VfPreset1Command : VfPresetCommand { protected override int Index => 0; }
    [Transaction(TransactionMode.Manual)] public class VfPreset2Command : VfPresetCommand { protected override int Index => 1; }
    [Transaction(TransactionMode.Manual)] public class VfPreset3Command : VfPresetCommand { protected override int Index => 2; }
    [Transaction(TransactionMode.Manual)] public class VfPreset4Command : VfPresetCommand { protected override int Index => 3; }
    [Transaction(TransactionMode.Manual)] public class VfPreset5Command : VfPresetCommand { protected override int Index => 4; }
    [Transaction(TransactionMode.Manual)] public class VfPreset6Command : VfPresetCommand { protected override int Index => 5; }
    [Transaction(TransactionMode.Manual)] public class VfPreset7Command : VfPresetCommand { protected override int Index => 6; }
    [Transaction(TransactionMode.Manual)] public class VfPreset8Command : VfPresetCommand { protected override int Index => 7; }
    [Transaction(TransactionMode.Manual)] public class VfPreset9Command : VfPresetCommand { protected override int Index => 8; }
    [Transaction(TransactionMode.Manual)] public class VfPreset10Command : VfPresetCommand { protected override int Index => 9; }
}
