using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    internal enum AutoInsStatus { NoRule, Created, Updated, Same, Protected, Conflict, Invalid, Error }
    internal sealed class AutoInsApplication
    {
        internal readonly AutoInsStatus Status;
        internal readonly string Reason;
        internal readonly ElementId Id, Type;
        internal readonly double ThicknessMm;
        internal AutoInsApplication(AutoInsStatus status, string reason = "", ElementId id = null, ElementId type = null, double thicknessMm = 0)
        { Status = status; Reason = reason; Id = id; Type = type; ThicknessMm = thicknessMm; }
    }
    internal sealed class AutoInsRollbackException : Exception
    {
        internal AutoInsRollbackException(string message, Exception inner) : base(message, inner) { }
    }
    internal sealed class AutoInsReport
    {
        readonly int[] _counts = new int[Enum.GetValues(typeof(AutoInsStatus)).Length];
        internal readonly List<string> Details = new List<string>();
        internal void Add(ElementId id, AutoInsApplication outcome)
        {
            _counts[(int)outcome.Status]++;
            if (Details.Count < 20 && (outcome.Status == AutoInsStatus.Conflict || outcome.Status == AutoInsStatus.Invalid || outcome.Status == AutoInsStatus.Error))
                Details.Add(id.Value + ": " + outcome.Reason);
        }
        int Count(AutoInsStatus status) => _counts[(int)status];
        internal string Summary => $"Добавлено {Count(AutoInsStatus.Created)}, обновлено {Count(AutoInsStatus.Updated)}, совпадает {Count(AutoInsStatus.Same)}, " +
            $"сохранено существующих {Count(AutoInsStatus.Protected)}, без правила {Count(AutoInsStatus.NoRule)}, " +
            $"конфликтов {Count(AutoInsStatus.Conflict)}, неверных данных {Count(AutoInsStatus.Invalid)}, ошибок {Count(AutoInsStatus.Error)}.";
    }
}
