using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace VKiPT.Utilities.Loader
{
    // One Page and one host per Revit session. Revit owns docking and parenting.
    // The factory creates content, not a new native dockable pane.
    internal sealed class TasksPanePage : Page
    {
        readonly Grid host = new Grid();
        readonly TextBlock notice = new TextBlock { Text = "Загрузка задач…", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12) };
        readonly Func<Func<FrameworkElement>> getFactory;
        readonly Action<Exception> log;
        Func<FrameworkElement> installedFactory;
        FrameworkElement content;
        bool pending;

        internal TasksPanePage(Func<Func<FrameworkElement>> getFactory, Action<Exception> log)
        {
            this.getFactory = getFactory ?? throw new ArgumentNullException(nameof(getFactory));
            this.log = log;
            host.Children.Add(notice);
            Content = host;
            Loaded += (s,e) => Refresh();
            IsVisibleChanged += (s,e) => { if (IsVisible) Refresh(); };
        }

        internal void Refresh()
        {
            if (pending || Dispatcher.HasShutdownStarted) return;
            pending = true;
            try {
                Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => {
                    pending = false;
                    if (IsLoaded && IsVisible) TryPopulate();
                }));
            } catch (Exception ex) { pending = false; Report(ex); }
        }

        // Must run on UI thread, not in native docking or an Unloaded handler.
        // Can be exercised without creating a native Revit pane.
        internal bool TryPopulate()
        {
            Dispatcher.VerifyAccess();
            try {
                var factory = getFactory();
                if (factory == null) return false;
                if (ReferenceEquals(installedFactory, factory) && content != null && host.Children.Contains(content)) return true;
                var next = factory();
                if (next == null || next.Parent != null || System.Windows.Media.VisualTreeHelper.GetParent(next) != null)
                    throw new InvalidOperationException("Фабрика задач вернула отсутствующее или уже присоединённое содержимое.");
                host.Children.Add(next);
                if (content != null) host.Children.Remove(content);
                host.Children.Remove(notice);
                content = next;
                installedFactory = factory;
                return true;
            } catch (Exception ex) {
                if (content == null) notice.Text = "Не удалось создать список задач. Повторно откройте панель.";
                Report(ex);
                return false;
            }
        }

        void Report(Exception ex)
        {
            System.Diagnostics.Trace.WriteLine("WFAS Tasks: " + ex);
            try { log?.Invoke(ex); } catch { }
        }
    }
}
