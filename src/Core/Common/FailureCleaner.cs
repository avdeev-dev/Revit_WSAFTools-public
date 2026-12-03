using System.Linq;
using Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    /// <summary>
    /// Обработка сообщений Revit при фиксации транзакции, в которой плагин создаёт графику
    /// (цветовые области, линии, тексты): предупреждения убираются, а элементы, которые Revit
    /// отклонил с ошибкой (например, «Не удалось нарисовать цветовую область»), удаляются —
    /// остальное сохраняется, и окно с ошибками не появляется.
    /// </summary>
    public class FailureCleaner : IFailuresPreprocessor
    {
        public int Deleted { get; private set; }

        public FailureProcessingResult PreprocessFailures(FailuresAccessor a)
        {
            bool fixedErrors = false;
            foreach (FailureMessageAccessor f in a.GetFailureMessages())
            {
                if (f.GetSeverity() == FailureSeverity.Warning) { a.DeleteWarning(f); continue; }
                var ids = f.GetFailingElementIds().Where(id => a.GetDocument().GetElement(id) != null).ToList();
                if (ids.Count == 0) continue;
                try
                {
                    a.DeleteElements(ids);
                    Deleted += ids.Count;
                    fixedErrors = true;
                }
                catch { }
            }
            // после удаления Revit повторит фиксацию с оставшимися элементами
            return fixedErrors ? FailureProcessingResult.ProceedWithCommit : FailureProcessingResult.Continue;
        }

        public static FailureCleaner Attach(Transaction t)
        {
            var c = new FailureCleaner();
            var o = t.GetFailureHandlingOptions();
            o.SetFailuresPreprocessor(c);
            o.SetClearAfterRollback(true);
            t.SetFailureHandlingOptions(o);
            return c;
        }
    }
}
