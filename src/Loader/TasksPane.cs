using System;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities.Loader
{
    /// <summary>Tasks uses a persistent WPF Page; visibility retains its existing factory.</summary>
    public static class TasksPane
    {
        public static readonly Guid PaneGuid = new Guid("6C3F2A91-4B7E-4D58-9E1A-3F0B7C2D8E45");
        public const string HostKey = "VKiPT.TasksPaneHost";

        public static void Register(UIControlledApplication app) => RegisterPane(app, PaneGuid, "Задачи ВКиПТ", HostKey);

        /// <summary>Панель «Фильтры и видимость».</summary>
        public static readonly Guid VisPaneGuid = new Guid("9A4E1C62-3D7B-4F25-8B90-5E2C7A1D4F36");
        public const string VisHostKey = "VKiPT.VisPaneHost";
        public static void RegisterVisibility(UIControlledApplication app) => RegisterPane(app, VisPaneGuid, "Фильтры и видимость", VisHostKey);

        // Register once at startup. Never re-register or manually reparent a native host.
        static void RegisterPane(UIControlledApplication app, Guid id, string title, string hostKey)
        {
            try
            {
                app.RegisterDockablePane(new DockablePaneId(id), title, new Provider(hostKey));
                AppDomain.CurrentDomain.SetData(hostKey + ".Registered", true);
            }
            catch (Exception ex) { AppDomain.CurrentDomain.SetData(hostKey + ".Registered", false); System.Diagnostics.Trace.WriteLine(ex); }
        }

        sealed class Provider : IDockablePaneProvider
        {
            readonly string _hostKey;
            TasksPanePage tasksPage;
            public Provider(string hostKey) { _hostKey = hostKey; }

            public void SetupDockablePane(DockablePaneProviderData data)
            {
                try
                {
                    if (_hostKey == HostKey)
                    {
                        if (tasksPage == null)
                        {
                            tasksPage = new TasksPanePage(
                                () => AppDomain.CurrentDomain.GetData(HostKey + ".Factory") as Func<System.Windows.FrameworkElement>,
                                ex => (AppDomain.CurrentDomain.GetData(HostKey + ".Log") as Action<Exception>)?.Invoke(ex));
                            AppDomain.CurrentDomain.SetData(HostKey, tasksPage);
                            AppDomain.CurrentDomain.SetData(HostKey + ".Refresh", (Action)tasksPage.Refresh);
                        }
                        data.FrameworkElement = tasksPage;
                    }
                    else data.FrameworkElementCreator = new Creator(_hostKey);
                    data.InitialState = new DockablePaneState { DockPosition = DockPosition.Right };
                    data.VisibleByDefault = false;
                    if (_hostKey != HostKey) try { data.EditorInteraction = new EditorInteraction(EditorInteractionType.KeepAlive); } catch { }
                }
                catch (Exception ex) { System.Diagnostics.Trace.WriteLine(ex); throw; }
            }
        }

        /// <summary>Новое содержимое панели при каждом запросе Revit: свой контейнер + содержимое от ядра.</summary>
        sealed class Creator : IFrameworkElementCreator
        {
            readonly string _hostKey;
            public Creator(string hostKey) { _hostKey = hostKey; }

            public System.Windows.FrameworkElement CreateFrameworkElement()
            {
                var host = new System.Windows.Controls.Grid();
                try
                {
                    if (AppDomain.CurrentDomain.GetData(_hostKey + ".Factory") is Func<System.Windows.FrameworkElement> make)
                    {
                        var content = make();
                        if (content != null) host.Children.Add(content);
                    }
                }
                catch { }
                AppDomain.CurrentDomain.SetData(_hostKey, host);     // текущий контейнер — для ядра (обновление после перезагрузки ядра)
                return host;
            }
        }
    }
}
