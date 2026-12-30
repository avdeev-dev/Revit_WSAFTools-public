using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities
{
    /// <summary>Выполнение действий с моделью из окон задач — через внешнее событие Revit (единственный корректный путь из немодального окна).</summary>
    public class TasksBridge : IExternalEventHandler, IDisposable
    {
        const int MaxPending = 32;
        readonly object _gate = new object();
        readonly Queue<Action<UIApplication>> _q = new Queue<Action<UIApplication>>();
        ExternalEvent _ev;
        bool _disposed, _executing;

        // Revit executes this queue only inside IExternalEventHandler.Execute.
        // A rejected request is never kept for a later unrelated event.

        public static TasksBridge Create()
        {
            var b = new TasksBridge();
            b._ev = ExternalEvent.Create(b);
            return b;
        }

        public bool TryRun(Action<UIApplication> a, out string error)
        {
            lock (_gate)
            {
                error = null;
                if (_disposed) { error = "Служба Revit уже остановлена."; return false; }
                if (a == null) { error = "Пустой запрос."; return false; }
                if (_executing || _q.Count >= MaxPending)
                {
                    error = "Выполняется другой запрос Revit. Повторите действие.";
                    return false;
                }
                // A non-empty queue already has an accepted/pending signal.
                if (_q.Count != 0) { _q.Enqueue(a); return true; }
                _q.Enqueue(a);
                try
                {
                    var status = _ev.Raise();
                    if (status == ExternalEventRequest.Accepted || status == ExternalEventRequest.Pending) return true;
                    error = "Revit не принял запрос (" + status + "). Повторите действие.";
                }
                catch (Exception ex)
                {
                    error = "Не удалось отправить запрос Revit: " + ex.Message;
                }
                _q.Clear();
                return false;
            }
        }

        public void Execute(UIApplication app)
        {
            lock (_gate)
            {
                if (_disposed || _executing) return;
                _executing = true;
            }
            try
            {
                while (true)
                {
                    Action<UIApplication> a;
                    lock (_gate)
                    {
                        if (_disposed || _q.Count == 0) break;
                        a = _q.Dequeue();
                    }
                    try { a(app); } catch (Exception ex) { CrashLog.Write(ex, "задачи: внешнее событие"); }
                }
            }
            finally
            {
                lock (_gate) { _executing = false; }
            }
        }

        // Called by the owning service in Revit's UI/API context, not by a worker.
        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                _q.Clear();
                if (_executing) return; // a reentrant shutdown must not dispose an executing handler
                try { _ev?.Dispose(); }
                finally { _ev = null; }
            }
        }

        public string GetName() => "ВКиПТ: задачи";
    }

    /// <summary>Сведения об активной модели для задач.</summary>
    public class TasksContext
    {
        public string User = Environment.UserName, DocTitle = "", DefaultProject = "";

        public static TasksContext From(UIApplication app)
        {
            var c = new TasksContext();
            try { if (!string.IsNullOrWhiteSpace(app.Application.Username)) c.User = app.Application.Username; } catch { }
            var doc = app.ActiveUIDocument?.Document;
            if (doc != null)
            {
                c.DocTitle = doc.Title;
                string pn = "";
                try { pn = doc.ProjectInformation?.Name?.Trim() ?? ""; } catch { }
                if (pn.Length == 0 || pn == "Название проекта" || pn == "Project Name")
                {
                    pn = doc.Title;
                    int u = pn.IndexOf('_');
                    if (u > 0) pn = pn.Substring(0, u);
                }
                c.DefaultProject = pn;
            }
            return c;
        }
    }

    /// <summary>
    /// «Задачи» — карточки Command Strip; полный список, создание и правка — в обычных отдельных окнах;
    /// файловая работа — в фоновом потоке; обращения к модели — только через внешнее событие.
    /// </summary>
    public static class TasksHost
    {
        /// <summary>Открыть окно задач (кнопка «Задачи»); служба напоминаний запускается, если ещё не работает.</summary>
        public static void Show(UIApplication app) => TkApp.Ensure(app).ShowFromCommand(app);

        /// <summary>Восстановить и обслуживать мультиленту из единственного Loader Idling callback.</summary>
        public static void RestoreCommandStrip(UIApplication app)
        {
            MultiBuild.ReportPendingFailure(app);
            SectionReturnService.RefreshRibbonForActiveDocument(app);
            CommandStripSession.OnIdling(app);
        }

        /// <summary>При старте Revit (событие простоя): запустить напоминания без окна, если это включено в настройках.</summary>
        public static void StopExperimental(UIApplication app)
        {
            AutoInsulation.Unregister(app);
            AutoInsulation.Enabled=false;
            AutoInsulation.UpdateButton();
            MultiBuild.Stop(app);
            if(AppDomain.CurrentDomain.GetData(MeasurementSession.StopSlot) is Action stopMeasure)stopMeasure();
        }

        public static void StartBackground(UIApplication app)
        {
            CrashLog.Install();
            UpdateAudit.Write("Запуск ядра " + VersionInfo.Version + "; Revit " + app.Application.VersionNumber);                                  // страховка от исключений интерфейса — с самого старта
#if !REVIT2024
            try { if (Permissions.Allowed("VisPane")) VisApp.Ensure(app); } catch (Exception ex) { CrashLog.Write(ex, "видимость: запуск"); }
#endif
            try { if (Permissions.Allowed("AutoInsulation") && ExperimentalMode.Enabled) AutoInsulation.Startup(app); else { AutoInsulation.Enabled=false; AutoInsulation.UpdateButton(); } } catch (Exception ex) { CrashLog.Write(ex, "автоизоляция: запуск"); }
            try { if (Permissions.Allowed("PipeAlignQuick")) PipeAlignQuick.Startup(app); } catch (Exception ex) { CrashLog.Write(ex, "выравнивание: запуск"); }
            try { ViewExportRibbon.Update(app); } catch (Exception ex) { CrashLog.Write(ex, "экспорт: список папок"); }
            try { SectionReturnService.UpdateRibbon(app); } catch (Exception ex) { CrashLog.Write(ex, "вернуть разрез: подписи"); }
            if (Permissions.Allowed("Tasks") && TasksSettings.Load().Autostart) TkApp.Ensure(app);
        }
    }
}
