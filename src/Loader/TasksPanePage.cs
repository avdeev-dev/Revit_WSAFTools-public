using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VKiPT.Utilities.Loader
{
    // A root is created for each Revit host construction request. The page owns
    // only its local child view; the registry never shares a visual across roots.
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

        internal bool HasContent =>
            content != null &&
            host.Children.Contains(content) &&
            ReferenceEquals(content.Parent, host) &&
            ReferenceEquals(VisualTreeHelper.GetParent(content), host);

        internal void ResetContent()
        {
            Dispatcher.VerifyAccess();
            if (content != null && host.Children.Contains(content))
                host.Children.Remove(content);
            content = null;
            notice.Text = "Загрузка…";
            if (!host.Children.Contains(notice))
                host.Children.Add(notice);
        }

        internal bool TryPopulate()
        {
            Dispatcher.VerifyAccess();
            if (HasContent) return true;

            // Do not trust a cached reference after Revit has rebuilt the visual tree.
            // Never steal a live element from another WPF parent.
            if (content != null)
            {
                if (host.Children.Contains(content))
                    host.Children.Remove(content);
                content = null;
            }

            if (!host.Children.Contains(notice))
                host.Children.Add(notice);

            try
            {
                var factory = getFactory();
                if (factory == null) return false;

                var next = factory();
                if (next == null || next.Parent != null || VisualTreeHelper.GetParent(next) != null)
                    throw new InvalidOperationException("Фабрика вернула отсутствующее или уже присоединённое содержимое.");

                host.Children.Add(next);
                host.Children.Remove(notice);
                content = next;
                return true;
            }
            catch (Exception ex)
            {
                notice.Text = "Не удалось загрузить панель. Повторите открытие.";
                if (!host.Children.Contains(notice))
                    host.Children.Add(notice);
                try { log?.Invoke(ex); } catch { }
                return false;
            }
        }
    }
}
