using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Windows;

namespace VKiPT.Utilities.Loader
{
    // Tracks the WPF roots created for one registered Revit pane. Revit may
    // discard a native host and request another FrameworkElement; every request
    // receives a new Page, while weak references let us reset all live roots
    // after a permitted Core hot activation without retaining old HWNDs.
    internal sealed class TasksPanePageRegistry
    {
        readonly Func<Func<FrameworkElement>> getFactory;
        readonly Action<Exception> log;
        readonly Action lifecycleChanged;
        readonly List<WeakReference<TasksPanePage>> pages = new List<WeakReference<TasksPanePage>>();
        TasksPanePage current;

        internal int CreatedCount { get; private set; }

        internal bool IsBusy
        {
            get
            {
                for (int i = pages.Count - 1; i >= 0; i--)
                {
                    if (!pages[i].TryGetTarget(out var page))
                    {
                        pages.RemoveAt(i);
                        continue;
                    }
                    if (page.IsLoaded && page.IsVisible) return true;
                }
                return false;
            }
        }

        internal bool IsReady
        {
            get
            {
                var page = current;
                return page != null && page.IsLoaded &&
                       (page.HasContent || getFactory() != null);
            }
        }

        internal TasksPanePageRegistry(Func<Func<FrameworkElement>> getFactory, Action<Exception> log, Action lifecycleChanged)
        {
            this.getFactory = getFactory ?? throw new ArgumentNullException(nameof(getFactory));
            this.log = log;
            this.lifecycleChanged = lifecycleChanged;
        }

        internal TasksPanePage Create()
        {
            if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
                throw new InvalidOperationException("Revit requested a dockable pane root outside the STA UI thread.");

            var page = new TasksPanePage(getFactory, log);
            page.Loaded += OnPageLoaded;
            page.Unloaded += OnPageUnloaded;
            page.IsVisibleChanged += OnPageVisibilityChanged;
            current = page;
            pages.Add(new WeakReference<TasksPanePage>(page));
            CreatedCount++;
            PruneDeadPages();
            NotifyLifecycleChanged();
            return page;
        }

        internal string GetDiagnosticsSnapshot()
        {
            var sb = new StringBuilder();
            sb.Append("PagesCreated=").Append(CreatedCount)
              .Append(" Tracked=").Append(pages.Count)
              .Append(" CurrentPage=").Append(current == null ? "<null>" : RuntimeHelpers.GetHashCode(current).ToString("X"));
            int alive = 0;
            for (int i = pages.Count - 1; i >= 0; i--)
            {
                if (!pages[i].TryGetTarget(out var page))
                {
                    pages.RemoveAt(i);
                    continue;
                }
                alive++;
                sb.AppendLine();
                sb.Append(page.DiagnosticSnapshot);
            }
            sb.Append(" Alive=").Append(alive);
            return sb.ToString();
        }

        internal bool TryPopulateCurrent()
        {
            var page = current;
            return page != null && page.TryPopulate();
        }

        internal void ResetContent()
        {
            for (int i = pages.Count - 1; i >= 0; i--)
            {
                if (!pages[i].TryGetTarget(out var page))
                {
                    pages.RemoveAt(i);
                    continue;
                }

                try
                {
                    var dispatcher = page.Dispatcher;
                    if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) continue;
                    if (dispatcher.CheckAccess())
                        page.ResetContent();
                    else
                        dispatcher.BeginInvoke(new Action(page.ResetContent));
                }
                catch (Exception ex)
                {
                    try { log?.Invoke(ex); } catch { }
                }
            }
            NotifyLifecycleChanged();
        }

        void OnPageLoaded(object sender, RoutedEventArgs e) => NotifyLifecycleChanged();
        void OnPageUnloaded(object sender, RoutedEventArgs e) => NotifyLifecycleChanged();
        void OnPageVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => NotifyLifecycleChanged();
        void NotifyLifecycleChanged(){try{lifecycleChanged?.Invoke();}catch{}}

        void PruneDeadPages()
        {
            for (int i = pages.Count - 1; i >= 0; i--)
                if (!pages[i].TryGetTarget(out _))
                    pages.RemoveAt(i);
        }
    }
}
