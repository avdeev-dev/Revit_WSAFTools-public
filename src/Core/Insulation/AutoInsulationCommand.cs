using System;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DialogResult = System.Windows.Forms.DialogResult;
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
                    ? $"Сейчас работает. За сеанс изолировано элементов: {AutoInsulation.Added}."
                    : "Сейчас выключена.";
                AutoInsulationForm f;
                using (f = new AutoInsulationForm(doc, AutoInsulation.Enabled, status))
                    if (f.ShowDialog(new WindowWrapper(app.MainWindowHandle)) != DialogResult.OK) return Result.Cancelled;

                try
                {
                    using (var t = new Transaction(doc, "Правила автоизоляции"))
                    {
                        t.Start();
                        f.Result.Save(doc);
                        t.Commit();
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
                    int n = AutoInsulation.ApplyToAll(doc, f.Result);
                    msg += $"\nИзоляция добавлена к уже проложенным элементам: {n}.";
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
