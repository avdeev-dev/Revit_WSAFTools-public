using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities
{
    /// <summary>Пункт списка «Мои задачи» на ленте: открыть карточку этой задачи (без полного окна задач).</summary>
    public abstract class TaskSlotCommand : IExternalCommand
    {
        protected abstract int Index { get; }

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            try
            {
                TkApp.Ensure(data.Application).OpenSlot(Index);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                CrashLog.Write(ex, "задачи: список на ленте");
                message = ex.Message;
                return Result.Failed;
            }
        }
    }

    [Transaction(TransactionMode.ReadOnly)] public class TaskSlot1Command : TaskSlotCommand { protected override int Index => 0; }
    [Transaction(TransactionMode.ReadOnly)] public class TaskSlot2Command : TaskSlotCommand { protected override int Index => 1; }
    [Transaction(TransactionMode.ReadOnly)] public class TaskSlot3Command : TaskSlotCommand { protected override int Index => 2; }
    [Transaction(TransactionMode.ReadOnly)] public class TaskSlot4Command : TaskSlotCommand { protected override int Index => 3; }
    [Transaction(TransactionMode.ReadOnly)] public class TaskSlot5Command : TaskSlotCommand { protected override int Index => 4; }
    [Transaction(TransactionMode.ReadOnly)] public class TaskSlot6Command : TaskSlotCommand { protected override int Index => 5; }
    [Transaction(TransactionMode.ReadOnly)] public class TaskSlot7Command : TaskSlotCommand { protected override int Index => 6; }
    [Transaction(TransactionMode.ReadOnly)] public class TaskSlot8Command : TaskSlotCommand { protected override int Index => 7; }
    [Transaction(TransactionMode.ReadOnly)] public class TaskSlot9Command : TaskSlotCommand { protected override int Index => 8; }
    [Transaction(TransactionMode.ReadOnly)] public class TaskSlot10Command : TaskSlotCommand { protected override int Index => 9; }
}
