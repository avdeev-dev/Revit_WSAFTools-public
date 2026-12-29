using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

namespace VKiPT.Utilities
{
    /// <summary>«Автоизоляция»: правила (в модели) и включение на этом компьютере; применение к уже проложенным трубам.</summary>
    [Transaction(TransactionMode.Manual)]
    public class AutoInsulationCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "Автоизоляция труб";
            var app = data.Application;
            var doc = app.ActiveUIDocument?.Document;
            if (doc == null || doc.IsFamilyDocument) return Result.Cancelled;
            try
            {
                string status = AutoInsulation.IsRegistered(app)
                    ? "Сейчас работает. Действия обработчика за сеанс (до фиксации операций Revit): " + AutoInsulation.Session.Summary
                    : "Сейчас выключена.";
                var f=new AutoInsulationForm(doc,AutoInsulation.Enabled,status,app.MainWindowHandle);
                if(!f.ShowDialog())return Result.Cancelled;

                try
                {
                    using (var t = new Transaction(doc, "Правила автоизоляции"))
                    {
                        if (t.Start() != TransactionStatus.Started)
                            throw new InvalidOperationException("Не удалось начать запись правил.");
                        var guard = ModelEditSafety.Attach(t);
                        f.Result.Save(doc);
                        if (t.Commit() != TransactionStatus.Committed)
                            throw new InvalidOperationException("Revit не сохранил правила. " + guard.Reason);
                    }
                }
                catch (Exception ex)
                {
                    TaskDialog.Show(title, "Не удалось сохранить правила в модели (возможно, их сейчас редактирует другой пользователь):\n" + ex.Message);
                    return Result.Failed;
                }

                AutoInsulation.Enabled = f.EnabledResult;
                if (f.EnabledResult) AutoInsulation.Register(app); else AutoInsulation.Unregister(app);
                AutoInsulation.UpdateButton();                 // кнопка-переключатель на ленте — в то же состояние

                string msg = $"Правил: {f.Result.Rules.Count}. Автоизоляция {(f.EnabledResult ? "включена" : "выключена")} на этом компьютере.";
                if (f.ApplyExistingRequested)
                {
                    var report = AutoInsulation.ApplyToAll(doc, f.Result);
                    msg += "\n" + report.Summary;
                    if (report.Details.Count > 0) msg += "\nПервые причины пропуска/ошибок:\n" + string.Join("\n", report.Details);
                }
                TaskDialog.Show(title, msg);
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
