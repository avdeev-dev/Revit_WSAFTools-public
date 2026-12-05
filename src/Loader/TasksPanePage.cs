using System;
using System.Windows;
using System.Windows.Controls;

namespace VKiPT.Utilities.Loader
{
    // The root and first successfully installed content are session-owned.
    // No native reparenting and no tree mutation from Loaded/Unloaded.
    internal sealed class TasksPanePage : Page
    {
        readonly Grid host = new Grid();
        readonly TextBlock notice = new TextBlock { Text = "Загрузка…", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12) };
        readonly Func<Func<FrameworkElement>> getFactory;
        readonly Action<Exception> log;
        FrameworkElement content;

        internal TasksPanePage(Func<Func<FrameworkElement>> getFactory, Action<Exception> log)
        {
            this.getFactory = getFactory ?? throw new ArgumentNullException(nameof(getFactory));
            this.log = log;
            host.Children.Add(notice);
            Content = host;
        }

        internal bool HasContent => content != null;

        internal bool TryPopulate()
        {
            Dispatcher.VerifyAccess();
            if (content != null) return true;
            try
            {
                var factory = getFactory();
                if (factory == null) return false;
                var next = factory();
                if (next == null || next.Parent != null || System.Windows.Media.VisualTreeHelper.GetParent(next) != null)
                    throw new InvalidOperationException("Фабрика вернула отсутствующее или присоединённое содержимое.");
                host.Children.Add(next);
                host.Children.Remove(notice);
                content = next;
                return true;
            }
            catch (Exception ex)
            {
                notice.Text = "Не удалось загрузить панель. Повторите открытие.";
                try { log?.Invoke(ex); } catch { }
                return false;
            }
        }
    }
}
