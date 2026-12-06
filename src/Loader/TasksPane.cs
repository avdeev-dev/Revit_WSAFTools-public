using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Windows;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

namespace VKiPT.Utilities.Loader
{
    // Revit owns the dockable HWND. Each time it rebuilds the native pane host,
    // it receives a fresh WPF root through IFrameworkElementCreator.
    // No root or child visual is reused across native host rebuilds.
    public static class TasksPane
    {
        public static readonly Guid PaneGuid = new Guid("6C3F2A91-4B7E-4D58-9E1A-3F0B7C2D8E45");
        public const string HostKey = "VKiPT.TasksPaneHost";
        public static readonly Guid VisPaneGuid = new Guid("9A4E1C62-3D7B-4F25-8B90-5E2C7A1D4F36");
        public const string VisHostKey = "VKiPT.VisPaneHost";

        static readonly List<PaneSession> Sessions = new List<PaneSession>(2);
        static UIControlledApplication application;

        public static void Register(UIControlledApplication app) => RegisterPane(app, PaneGuid, "Задачи ВКиПТ", HostKey);
        public static void RegisterVisibility(UIControlledApplication app) => RegisterPane(app, VisPaneGuid, "Фильтры и видимость", VisHostKey);

        internal static bool Busy
        {
            get
            {
                if(AppDomain.CurrentDomain.GetData("VKiPT.CommandStrip.Session") is IDisposable)return true;
                foreach (var pane in Sessions)
                    if (pane.Busy) return true;
                return false;
            }
        }

        static void RegisterPane(UIControlledApplication app, Guid guid, string title, string key)
        {
            foreach (var existing in Sessions)
                if (existing.Id.Guid == guid) return;

            if (application == null)
            {
                application = app;
                app.Idling += OnIdle;
                app.DockableFrameVisibilityChanged += OnVisibility;
            }

            var session = new PaneSession(guid, title, key);
            Sessions.Add(session);
            session.Register(app);
        }

        static void OnVisibility(object sender, DockableFrameVisibilityChangedEventArgs e)
        {
            // Revit may be moving a native window right now. Only mark it dirty.
            foreach (var pane in Sessions)
                if (pane.Id.Guid == e.PaneId.Guid) pane.MarkDirty();
        }

        static void OnIdle(object sender, IdlingEventArgs e)
        {
            if (!(sender is UIApplication ui)) return;
            foreach (var pane in Sessions) pane.Tick(ui);
        }

        internal static void Shutdown()
        {
            if (application != null)
            {
                application.Idling -= OnIdle;
                application.DockableFrameVisibilityChanged -= OnVisibility;
                application = null;
            }

            foreach (var pane in Sessions) pane.Dispose();
            Sessions.Clear();
        }

        sealed class PaneSession : IDockablePaneProvider, IFrameworkElementCreator, IDisposable
        {
            internal DockablePaneId Id { get; }
            readonly string key, title;
            readonly TasksPanePageRegistry pages;
            readonly DeferredPaneOpen request = new DeferredPaneOpen();
            bool registered, dirty = true, disposed, ticking;
            bool lastExists, lastShown, lastReady, lastDocumentOpen;
            string lastAction = "constructed";
            DateTime lastStateAt = DateTime.Now;
            double next;

            static double Now => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;

            internal bool Busy => request.Pending || ticking || pages.IsBusy;

            internal PaneSession(Guid guid, string title, string key)
            {
                Id = new DockablePaneId(guid);
                this.title = title;
                this.key = key;
                pages = new TasksPanePageRegistry(Factory, Log, MarkDirty);
            }

            Func<FrameworkElement> Factory() =>
                AppDomain.CurrentDomain.GetData(key + ".Factory") as Func<FrameworkElement>;

            void RefreshView() =>
                (AppDomain.CurrentDomain.GetData(key + ".RefreshView") as Action)?.Invoke();

            void Log(Exception ex)
            {
                Trace.WriteLine(title + ": " + ex);
                try { (AppDomain.CurrentDomain.GetData(key + ".Log") as Action<Exception>)?.Invoke(ex); }
                catch { }
            }

            string GetDiagnosticsSnapshot()
            {
                var sb = new StringBuilder();
                sb.Append(title).Append(" GUID=").Append(Id.Guid)
                  .Append(" Registered=").Append(registered)
                  .Append(" LastExists=").Append(lastExists)
                  .Append(" LastShown=").Append(lastShown)
                  .Append(" LastReady=").Append(lastReady)
                  .Append(" LastDocumentOpen=").Append(lastDocumentOpen)
                  .Append(" LastAction=").Append(lastAction)
                  .Append(" LastStateAt=").Append(lastStateAt.ToString("O"))
                  .Append(" RequestPending=").Append(request.Pending)
                  .Append(" Dirty=").Append(dirty)
                  .Append(" Ticking=").Append(ticking);
                sb.AppendLine();
                sb.Append(pages.GetDiagnosticsSnapshot());
                return sb.ToString();
            }

            void RecordState(string action)
            {
                lastAction = action;
                lastStateAt = DateTime.Now;
            }

            internal void Register(UIControlledApplication app)
            {
                try
                {
                    if (DockablePane.PaneIsRegistered(Id))
                        throw new InvalidOperationException("GUID панели уже зарегистрирован.");

                    app.RegisterDockablePane(Id, title, this);
                    registered = true;
                }
                catch (Exception ex) { Log(ex); }

                AppDomain.CurrentDomain.SetData(key + ".Registered", registered);
                AppDomain.CurrentDomain.SetData(key + ".Show", (Action)Request);
                AppDomain.CurrentDomain.SetData(key + ".Refresh", (Action)MarkDirty);
                AppDomain.CurrentDomain.SetData(key + ".ResetContent", (Action)pages.ResetContent);
                AppDomain.CurrentDomain.SetData(key + ".Diagnostics", (Func<string>)GetDiagnosticsSnapshot);
                RecordState("Registered");
            }

            public void SetupDockablePane(DockablePaneProviderData data)
            {
                data.FrameworkElement = null;
                data.FrameworkElementCreator = this;
                data.InitialState = new DockablePaneState { DockPosition = DockPosition.Right };
                data.VisibleByDefault = false;
            }

            public FrameworkElement CreateFrameworkElement()
            {
                if (disposed) throw new ObjectDisposedException(nameof(PaneSession));
                try
                {
                    var created = pages.Create();
                    RecordState("CreateFrameworkElement#" + pages.CreatedCount);
                    Trace.WriteLine(title + ": Revit requested fresh pane root #" + pages.CreatedCount);
                    return created;
                }
                catch (Exception ex)
                {
                    Log(ex);
                    throw;
                }
            }

            internal void MarkDirty()
            {
                if (!disposed)
                {
                    dirty = true;
                    RecordState("MarkDirty");
                }
            }

            void Request()
            {
                if (disposed) return;
                request.Request(Now);
                dirty = true;
                next = 0;
                RecordState("ShowRequested");
            }

            internal void Tick(UIApplication ui)
            {
                if (disposed || ticking || (!dirty && !request.Pending) || Now < next) return;

                next = Now + 0.2;
                ticking = true;
                try
                {
                    bool exists = registered && DockablePane.PaneExists(Id);
                    bool shown = exists && ui.GetDockablePane(Id).IsShown();
                    bool ready = shown && pages.IsReady;
                    bool documentOpen = ui.ActiveUIDocument != null;
                    lastExists = exists;
                    lastShown = shown;
                    lastReady = ready;
                    lastDocumentOpen = documentOpen;
                    RecordState("IdlingTick");

                    if (request.Pending)
                    {
                        switch (request.Step(Now, registered, exists, shown, ready, documentOpen))
                        {
                            case PaneDecision.Show:
                                RecordState("DockablePane.Show");
                                ui.GetDockablePane(Id).Show();
                                return;

                            case PaneDecision.Ready:
                                if (pages.TryPopulateCurrent())
                                {
                                    request.Complete();
                                    dirty = false;
                                    RefreshView();
                                }
                                else
                                {
                                    ReportFailure(new InvalidOperationException("Не удалось создать содержимое закрепляемой панели."));
                                }
                                return;

                            case PaneDecision.Failed:
                                string reason = !registered
                                    ? "Панель не зарегистрирована в Revit."
                                    : !exists
                                        ? "Revit не создал DockablePane за отведённое время."
                                        : !shown
                                            ? "Revit не подтвердил показ DockablePane."
                                            : "WPF-содержимое панели не перешло в готовое состояние.";
                                ReportFailure(new TimeoutException(reason));
                                return;

                            default:
                                return;
                        }
                    }

                    // Restored visibility or service initialization. No implicit Show.
                    dirty = false;
                    if (ready && pages.TryPopulateCurrent())
                        RefreshView();
                }
                catch (Exception ex)
                {
                    RecordState("TickException:" + ex.GetType().Name);
                    if (request.Pending) ReportFailure(ex);
                    else
                    {
                        Log(ex);
                        dirty = false;
                    }
                }
                finally
                {
                    ticking = false;
                }
            }

            void ReportFailure(Exception ex)
            {
                request.Complete();
                dirty = false;
                RecordState("ReportFailure:" + ex.GetType().Name);
                Log(ex);
                try
                {
                    TaskDialog.Show(
                        title,
                        "Не удалось открыть закрепляемую панель Revit. Отдельное окно не будет открыто. " +
                        "Повторите команду после восстановления интерфейса.\n\n" + ex.Message);
                }
                catch (Exception dialogError) { Log(dialogError); }
            }

            public void Dispose()
            {
                disposed = true;
                request.Complete();
                foreach (var suffix in new[] { ".Show", ".Refresh", ".Registered", ".Factory", ".RefreshView", ".ResetContent", ".Log", ".Diagnostics" })
                    AppDomain.CurrentDomain.SetData(key + suffix, null);
            }
        }
    }
}
