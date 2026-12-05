using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

namespace VKiPT.Utilities.Loader
{
    // Native Revit owns the docked HWND. A single controller owns both
    // providers; callbacks and views belong to the session core, not hot commands.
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
            get { foreach (var pane in Sessions) if (pane.Busy) return true; return false; }
        }

        static void RegisterPane(UIControlledApplication app, Guid guid, string title, string key)
        {
            foreach (var existing in Sessions) if (existing.Id.Guid == guid) return;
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
            // Revit may be moving a native window right now. Only set a flag.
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

        sealed class PaneSession : IDockablePaneProvider, IDisposable
        {
            internal DockablePaneId Id { get; }
            readonly string key, title;
            readonly TasksPanePage page;
            readonly DeferredPaneOpen request = new DeferredPaneOpen();
            Window floating;
            bool registered, dirty = true, disposed, ticking;
            double next;
            static double Now => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;
            internal bool Busy => request.Pending || ticking || (floating != null && floating.IsVisible) ||
                (!request.Floating && page.IsLoaded && page.IsVisible);
            internal PaneSession(Guid guid, string title, string key)
            {
                Id = new DockablePaneId(guid);
                this.title = title; this.key = key;
                page = new TasksPanePage(Factory, Log);
                page.Loaded += (s,e) => MarkDirty();
                page.IsVisibleChanged += (s,e) => MarkDirty();
            }
            Func<FrameworkElement> Factory() => AppDomain.CurrentDomain.GetData(key + ".Factory") as Func<FrameworkElement>;
            void RefreshView() => (AppDomain.CurrentDomain.GetData(key + ".RefreshView") as Action)?.Invoke();
            void Log(Exception ex)
            {
                Trace.WriteLine(title + ": " + ex);
                try { (AppDomain.CurrentDomain.GetData(key + ".Log") as Action<Exception>)?.Invoke(ex); } catch { }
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
                AppDomain.CurrentDomain.SetData(key + ".Show", (Action<bool>)Request);
                AppDomain.CurrentDomain.SetData(key + ".Refresh", (Action)MarkDirty);
            }
            public void SetupDockablePane(DockablePaneProviderData data)
            {
                data.FrameworkElement = page;
                data.InitialState = new DockablePaneState { DockPosition = DockPosition.Right };
                data.VisibleByDefault = false;
            }
            internal void MarkDirty() { if (!disposed) dirty = true; }
            void Request(bool useFloating)
            {
                if (disposed) return;
                request.Request(Now, useFloating);
                dirty = true;
                next = 0;
            }
            internal void Tick(UIApplication ui)
            {
                if (disposed || ticking || (!dirty && !request.Pending) || Now < next) return;
                next = Now + 0.2;
                ticking = true;
                try
                {
                    if (request.Floating)
                    {
                        dirty = false;
                        if (request.Pending) OpenFloating(ui);
                        return;
                    }
                    bool exists = registered && DockablePane.PaneExists(Id);
                    bool shown = exists && ui.GetDockablePane(Id).IsShown();
                    bool ready = shown && page.IsLoaded && page.IsVisible && (page.HasContent || Factory() != null);
                    if (request.Pending)
                    {
                        switch (request.Step(Now, registered, exists, shown, ready))
                        {
                            case PaneDecision.Show:
                                ui.GetDockablePane(Id).Show();
                                return; // initialize on a later Revit idle
                            case PaneDecision.Floating:
                                request.UseFloating();
                                OpenFloating(ui);
                                return;
                            case PaneDecision.Ready:
                                if (page.TryPopulate()) { request.Complete(); dirty = false; RefreshView(); }
                                else if (Factory() != null) { request.UseFloating(); OpenFloating(ui); }
                                return;
                            default:
                                return;
                        }
                    }
                    // Restored visibility from Revit or service initialization.
                    // No automatic Show or fallback without a user request.
                    dirty = false;
                    if (ready && page.TryPopulate()) RefreshView();
                }
                catch (Exception ex)
                {
                    Log(ex);
                    dirty = false;
                    if (request.Pending)
                    {
                        request.UseFloating();
                        try { OpenFloating(ui); }
                        catch (Exception fallbackError) { ReportFailure(fallbackError); }
                    }
                }
                finally { ticking = false; }
            }

            void OpenFloating(UIApplication ui)
            {
                // Session-sticky fallback. Never move the docked visual into the new window.
                // Explicit Shift-click avoids native Show entirely.
                request.UseFloating();
                request.Complete();
                dirty = false;
                try
                {
                    if (floating == null)
                    {
                        var factory = Factory() ?? throw new InvalidOperationException("Служба панели ещё не запущена.");
                        // If native pane is still intact, hide it through supported API only.
                        try { if (registered && DockablePane.PaneExists(Id)) { var p=ui.GetDockablePane(Id); if(p.IsShown()) p.Hide(); } }
                        catch (Exception ex) { Log(ex); }
                        var view = factory();
                        if (view == null || view.Parent != null || System.Windows.Media.VisualTreeHelper.GetParent(view) != null)
                            throw new InvalidOperationException("Не удалось создать независимое WPF-содержимое.");
                        var window = new Window
                        {
                            Title = title + " — отдельное окно",
                            Content = view,
                            Width = 460, Height = 650, MinWidth = 300, MinHeight = 220,
                            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner
                        };
                        new WindowInteropHelper(window).Owner = ui.MainWindowHandle;
                        window.Closing += HideOnClose;
                        window.Closed += (s,e) => { if (ReferenceEquals(floating, window)) floating = null; };
                        floating = window;
                    }
                    if (!floating.IsVisible) floating.Show();
                    if (floating.WindowState == WindowState.Minimized) floating.WindowState = WindowState.Normal;
                    floating.Activate();
                    RefreshView();
                }
                catch (Exception ex) { ReportFailure(ex); }
            }
            void HideOnClose(object sender, CancelEventArgs e)
            {
                if (disposed) return;
                e.Cancel = true;
                ((Window)sender).Hide();
            }
            void ReportFailure(Exception ex)
            {
                request.Complete(); dirty = false; Log(ex);
                try { TaskDialog.Show(title, "Не удалось открыть интерфейс: " + ex.Message); } catch (Exception dialogError) { Log(dialogError); }
            }
            public void Dispose()
            {
                disposed = true;
                request.Complete();
                if (floating != null)
                {
                    try { floating.Closing -= HideOnClose; floating.Close(); } catch (Exception ex) { Log(ex); }
                    floating = null;
                }
                foreach (var suffix in new[] { ".Show", ".Refresh", ".Registered", ".Factory", ".RefreshView", ".Log" })
                    AppDomain.CurrentDomain.SetData(key + suffix, null);
            }
        }
    }
}
