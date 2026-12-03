using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;
using Autodesk.Revit.DB;
namespace VKiPT.Utilities
{
    // Old ribbon/QAT references fail safely. There is no user permission editor.
    [Transaction(TransactionMode.ReadOnly)]
    public class FeatureAccessCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            TaskDialog.Show("ВКиПТ Утилиты", "Набор функций определяется установленным релизом.");
            return Result.Cancelled;
        }
    }
}
