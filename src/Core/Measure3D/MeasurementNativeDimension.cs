using System;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities
{
    // Native UI handoff: the modeless caller invokes this inside its ExternalEvent.
    // The aligned dimension command executes only after that API context returns.
    // Do not open transactions, create references, alter the selection, lock the
    // view or set its work plane on the user's behalf. Revit owns these operations.
    internal static class MeasurementNativeDimension
    {
        const string ViewGuidance = "При необходимости задайте рабочую плоскость, подходящую для выбранных граней/линий, и повторите команду.";

        internal static void Post(UIApplication ui, View3D view)
        {
            var active = ui?.ActiveUIDocument;
            if (active == null || view == null || !view.IsValidObject || view.IsTemplate ||
                active.Document.IsFamilyDocument || !active.Document.Equals(view.Document) ||
                active.ActiveView?.Id != view.Id)
                throw new InvalidOperationException("Откройте исходный пространственный вид проекта.");
            if (view.IsPerspective)
                throw new InvalidOperationException("Для параллельного размера переключите 3D-вид в ортогональную проекцию. " + ViewGuidance);
            if (active.Document.IsReadOnly || active.Document.IsModifiable)
                throw new InvalidOperationException("Сейчас нельзя изменить документ. Завершите текущую команду или откройте доступный для редактирования проект.");

            var command = RevitCommandId.LookupPostableCommandId(PostableCommand.AlignedDimension);
            if (command == null || !ui.CanPostCommand(command))
                throw new InvalidOperationException("Штатный параллельный размер недоступен в текущем виде. " + ViewGuidance);
            try
            {
                // No synthetic dimensions: Revit asks for actual references and
                // placement, uses the selected type and creates its own annotation.
                ui.PostCommand(command);
            }
            catch (Autodesk.Revit.Exceptions.ArgumentException ex)
            {
                throw new InvalidOperationException("Revit не принял команду параллельного размера. " + ViewGuidance, ex);
            }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
            {
                throw new InvalidOperationException("Revit уже ожидает другую команду. Завершите её и повторите измерение.", ex);
            }
        }
    }
}
