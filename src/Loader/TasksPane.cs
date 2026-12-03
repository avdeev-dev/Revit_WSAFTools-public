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
                    try { data.EditorInteraction = new EditorInteraction(EditorInteractionType.KeepAlive); } catch { }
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
