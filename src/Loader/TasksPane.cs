using System;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities.Loader
{
    /// <summary>
    /// Закрепляемая панель «Задачи ВКиПТ». Регистрируется при запуске Revit (иначе Revit не позволяет); содержимое кладёт ядро
    /// в контейнер (Grid), который хранится в AppDomain, — так ядро можно обновлять без перезапуска Revit.
    /// Устойчивость: если Revit попросит содержимое повторно, контейнер аккуратно переносится в новую обёртку (а не вставляется
    /// второй раз — это ошибка WPF «элемент уже является дочерним»).
    /// </summary>
    public static class TasksPane
    {
        public static readonly Guid PaneGuid = new Guid("6C3F2A91-4B7E-4D58-9E1A-3F0B7C2D8E45");
        public const string HostKey = "VKiPT.TasksPaneHost";

        public static void Register(UIControlledApplication app) => RegisterPane(app, PaneGuid, "Задачи ВКиПТ", HostKey);

        /// <summary>Панель «Фильтры и видимость».</summary>
        public static readonly Guid VisPaneGuid = new Guid("9A4E1C62-3D7B-4F25-8B90-5E2C7A1D4F36");
        public const string VisHostKey = "VKiPT.VisPaneHost";
        public static void RegisterVisibility(UIControlledApplication app) => RegisterPane(app, VisPaneGuid, "Фильтры и видимость", VisHostKey);

        /// <summary>
        /// Зарегистрировать закрепляемую панель с ФАБРИКОЙ содержимого (FrameworkElementCreator): когда Revit перевстраивает панель
        /// (пристыковка вкладкой к «Диспетчеру проекта» и т. п. — «Hosted window destroyed when docking»), он просит новое содержимое,
        /// а не переносит старые элементы WPF между окнами (перенос ронял Revit исключением вне кода плагина).
        /// Содержимое создаёт ядро через делегат в AppDomain (hostKey + ".Factory"); пока ядро не запущено — пустая панель.
        /// </summary>
        static void RegisterPane(UIControlledApplication app, Guid id, string title, string hostKey)
        {
            try
            {
                app.RegisterDockablePane(new DockablePaneId(id), title, new Provider(hostKey));
                AppDomain.CurrentDomain.SetData(hostKey + ".Registered", true);
            }
            catch { AppDomain.CurrentDomain.SetData(hostKey + ".Registered", false); }
        }

        sealed class Provider : IDockablePaneProvider
        {
            readonly string _hostKey;
            public Provider(string hostKey) { _hostKey = hostKey; }

            public void SetupDockablePane(DockablePaneProviderData data)
            {
                try
                {
                    data.FrameworkElementCreator = new Creator(_hostKey);
                    data.InitialState = new DockablePaneState { DockPosition = DockPosition.Right };
                    data.VisibleByDefault = false;
                    if (_hostKey != HostKey) try { data.EditorInteraction = new EditorInteraction(EditorInteractionType.KeepAlive); } catch { }
                }
                catch { }
            }
        }

        /// <summary>Новое содержимое панели при каждом запросе Revit: свой контейнер + содержимое от ядра.</summary>
        sealed class Creator : IFrameworkElementCreator
        {
            readonly string _hostKey;
            public Creator(string hostKey) { _hostKey = hostKey; }

            public System.Windows.FrameworkElement CreateFrameworkElement()
            {
                if (_hostKey == HostKey) return CreateTasksHost();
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
            // Revit can request a new container before its visual tree is ready.
            // Build the task view on the dispatcher after docking; never move a
            // WPF element between host windows. Keep failure visible and retryable.
            System.Windows.FrameworkElement CreateTasksHost()
            {
                var host = new System.Windows.Controls.Grid();
                var notice = new System.Windows.Controls.TextBlock {
                    Text = "Загрузка задач…", TextWrapping = System.Windows.TextWrapping.Wrap,
                    Margin = new System.Windows.Thickness(12)
                };
                host.Children.Add(notice);
                bool pending = false, populated = false;
                Action refresh = null;
                refresh = () => {
                    if (pending || populated || host.Dispatcher.HasShutdownStarted) return;
                    pending = true;
                    try {
                        host.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() => {
                            pending = false;
                            if (populated || !host.IsLoaded || !ReferenceEquals(AppDomain.CurrentDomain.GetData(_hostKey),host)) return;
                            try {
                                var make = AppDomain.CurrentDomain.GetData(_hostKey + ".Factory") as Func<System.Windows.FrameworkElement>;
                                if (make == null) { notice.Text = "Откройте «Задачи», чтобы запустить службу."; return; }
                                var content = make();
                                if (content == null) throw new InvalidOperationException("Фабрика задач вернула пустое содержимое.");
                                host.Children.Add(content);
                                host.Children.Remove(notice);
                                populated = true;
                            } catch (Exception ex) {
                                notice.Text = "Не удалось создать панель задач. Закройте и снова откройте «Задачи».";
                                System.Diagnostics.Trace.WriteLine("WFAS Tasks docking: " + ex);
                                try {
                                    var log = AppDomain.CurrentDomain.GetData(_hostKey + ".Log") as Action<Exception>;
                                    log?.Invoke(ex);
                                } catch { }
                            }
                        }));
                    } catch (Exception ex) { pending = false; System.Diagnostics.Trace.WriteLine(ex); }
                };
                AppDomain.CurrentDomain.SetData(_hostKey, host);
                AppDomain.CurrentDomain.SetData(_hostKey + ".Refresh", refresh);
                host.Loaded += (s,e) => refresh();
                return host;
            }
        }
    }
}
