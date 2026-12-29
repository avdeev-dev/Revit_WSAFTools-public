using System;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities
{
    /// <summary>
    /// Переключатель «Автоизоляция» (как «Наследовать отметку»): включено — обработчик Revit всегда добавляет изоляцию на новые трубы
    /// по правилам модели, кнопка подсвечена. Перед включением — предупреждение «Проверьте правильность настройки автоизоляции»
    /// со сводкой текущих правил.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class AutoInsulationToggleCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "Автоизоляция";
            var app = data.Application;
            try
            {
                // выключение — сразу
                if (AutoInsulation.Enabled && AutoInsulation.IsRegistered(app))
                {
                    AutoInsulation.Unregister(app);
                    AutoInsulation.Enabled = false;
                    AutoInsulation.UpdateButton();
                    return Result.Succeeded;
                }

                // включение — после предупреждения
                var doc = app.ActiveUIDocument?.Document;
                var rules = doc != null && !doc.IsFamilyDocument ? AutoInsRules.Load(doc) : new AutoInsRules();
                string summary;
                if (rules.Rules.Count == 0)
                    summary = "В этой модели правил автоизоляции нет — изоляция добавляться не будет. Задайте правила в настройках.";
                else
                {
                    var lines = rules.Rules.Take(10).Select(r =>
                        $"• {(string.IsNullOrWhiteSpace(r.System) ? "любая система" : r.System)}; {(string.IsNullOrWhiteSpace(r.PipeType) ? "любой тип" : r.PipeType)}; " +
                        $"Ø {r.DMin:0.#}–{(r.DMax >= 10000 ? "∞" : r.DMax.ToString("0.#"))} → {(r.None ? "без изоляции" : $"{r.Insulation}, {r.ThickMm:0.#} мм")}");
                    summary = $"Правил: {rules.Rules.Count} (срабатывает первое подходящее сверху):\n" + string.Join("\n", lines) +
                              (rules.Rules.Count > 10 ? $"\n… и ещё {rules.Rules.Count - 10}" : "") +
                              $"\n\nФитинги и арматура: {(rules.Fittings ? "да" : "нет")}; пересчёт при смене диаметра, типа, системы: {(rules.Update ? "да" : "нет")}.";
                }
                var overlaps = InsulationPolicy.Overlaps(rules.Rules);
                if (overlaps.Count > 0)
                    summary += "\nПересечения разных правил (первая строка имеет приоритет): " +
                        string.Join(", ", overlaps.Select(p => p.first + " → " + p.later)) + (overlaps.Count == 20 ? " (до 20)" : "");
                if (!rules.Valid) summary += "\nОбнаружены неверные сохранённые правила. Сначала исправьте настройки.";
                var td = new TaskDialog(title)
                {
                    MainIcon = TaskDialogIcon.TaskDialogIconWarning,
                    MainInstruction = "Проверьте правильность настройки автоизоляции",
                    MainContent = summary + "\n\nИзоляция создаётся по согласованному правилу; ручная или изменённая изоляция и неоднозначные элементы сохраняются.",
                    CommonButtons = TaskDialogCommonButtons.Cancel
                };
                if (rules.Rules.Count > 0 && rules.Valid)
                    td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Включить автоизоляцию", "Правила проверены — работать по ним.");
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Открыть настройки…", "Посмотреть и поправить правила.");
                var res = td.Show();

                if (res == TaskDialogResult.CommandLink1)
                {
                    AutoInsulation.Enabled = true;
                    AutoInsulation.Register(app);
                    AutoInsulation.UpdateButton();
                }
                else if (res == TaskDialogResult.CommandLink2)
                {
                    new AutoInsulationCommand().Execute(data, ref message, elements);   // окно правил; там же можно включить
                    AutoInsulation.UpdateButton();
                }
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                TaskDialog.Show(title + " — ошибка", ex.ToString());
                return Result.Failed;
            }
        }
    }
}
