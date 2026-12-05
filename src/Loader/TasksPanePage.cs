using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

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
        string diagnosticSnapshot;
        string lastSourceChange = "<none>";
        bool diagnosticCaptureQueued;

        [DllImport("user32.dll", ExactSpelling = true)]
        static extern bool IsWindow(IntPtr hwnd);

        [DllImport("user32.dll", ExactSpelling = true)]
        static extern IntPtr GetParent(IntPtr hwnd);

        [DllImport("user32.dll", ExactSpelling = true)]
        static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

        internal TasksPanePage(Func<Func<FrameworkElement>> getFactory, Action<Exception> log)
        {
            this.getFactory = getFactory ?? throw new ArgumentNullException(nameof(getFactory));
            this.log = log;
            host.Children.Add(notice);
            Content = host;

            Loaded += (s, e) => ScheduleDiagnosticCapture("Loaded");
            Unloaded += (s, e) => ScheduleDiagnosticCapture("Unloaded");
            IsVisibleChanged += (s, e) => ScheduleDiagnosticCapture("IsVisibleChanged");
            PresentationSource.AddSourceChangedHandler(this, OnSourceChanged);
            diagnosticSnapshot = CaptureDiagnostics("Created");
        }

        internal bool HasContent =>
            content != null &&
            host.Children.Contains(content) &&
            ReferenceEquals(content.Parent, host) &&
            ReferenceEquals(VisualTreeHelper.GetParent(content), host);

        internal string DiagnosticSnapshot => (diagnosticSnapshot ?? "PanePage diagnostics not captured.") + " CurrentSourceChange=" + lastSourceChange;

        void OnSourceChanged(object sender, SourceChangedEventArgs e)
        {
            try
            {
                lastSourceChange = "Old=" + DescribeSource(e.OldSource) +
                    "; New=" + DescribeSource(e.NewSource) +
                    "; Element=" + (e.Element?.GetType().FullName ?? "<null>") +
                    "; OldParent=" + (e.OldParent?.GetType().FullName ?? "<null>");
            }
            catch (Exception ex) { lastSourceChange = "SourceChangedError=" + ex.GetType().Name + ":" + ex.Message; }
            ScheduleDiagnosticCapture("PresentationSourceChanged");
        }

        static string DescribeSource(PresentationSource source)
        {
            if (source == null) return "<null>";
            if (source is HwndSource hwndSource)
                return source.GetType().FullName + "#0x" + hwndSource.Handle.ToInt64().ToString("X");
            return source.GetType().FullName;
        }

        internal void ScheduleDiagnosticCapture(string reason)
        {
            if (diagnosticCaptureQueued || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
            diagnosticCaptureQueued = true;
            try
            {
                Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
                {
                    diagnosticCaptureQueued = false;
                    try { diagnosticSnapshot = CaptureDiagnostics(reason); }
                    catch (Exception ex)
                    {
                        diagnosticSnapshot = "PanePage diagnostic capture failed: " + ex.GetType().FullName + ": " + ex.Message;
                        try { log?.Invoke(ex); } catch { }
                    }
                }));
            }
            catch (Exception ex)
            {
                diagnosticCaptureQueued = false;
                diagnosticSnapshot = "PanePage diagnostic scheduling failed: " + ex.GetType().FullName + ": " + ex.Message;
            }
        }

        string CaptureDiagnostics(string reason)
        {
            var sb = new StringBuilder();
            var thread = Thread.CurrentThread;
            sb.Append("Page#").Append(RuntimeHelpers.GetHashCode(this).ToString("X"))
              .Append(" Type=").Append(GetType().FullName)
              .Append(" Reason=").Append(reason)
              .Append(" Loaded=").Append(IsLoaded)
              .Append(" Visible=").Append(IsVisible)
              .Append(" Initialized=").Append(IsInitialized)
              .Append(" MeasureValid=").Append(IsMeasureValid)
              .Append(" ArrangeValid=").Append(IsArrangeValid)
              .Append(" Size=").Append(ActualWidth.ToString("0.##")).Append("x").Append(ActualHeight.ToString("0.##"))
              .Append(" LastSourceChange=").Append(lastSourceChange)
              .Append(" DispatcherThread=").Append(Dispatcher.Thread.ManagedThreadId)
              .Append(" DispatcherShutdown=").Append(Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
              .Append(" CurrentThread=").Append(thread.ManagedThreadId)
              .Append(" Apartment=").Append(thread.GetApartmentState());

            try
            {
                var source = PresentationSource.FromVisual(this);
                sb.Append(" PresentationSource=").Append(source?.GetType().FullName ?? "<null>");
                if (source is HwndSource hwndSource)
                    AppendWindow(sb, "PageHwnd", hwndSource.Handle);
            }
            catch (Exception ex) { sb.Append(" PresentationSourceError=").Append(ex.GetType().Name).Append(":").Append(ex.Message); }

            sb.Append(" Content=").Append(Content?.GetType().FullName ?? "<null>")
              .Append(" HostChildren=").Append(host.Children.Count)
              .Append(" ChildContent=").Append(content?.GetType().FullName ?? "<null>");

            var nativeHosts = new List<string>();
            int visualNodes = 0;
            CollectNativeHosts(this, nativeHosts, ref visualNodes, 0);
            sb.Append(" VisualNodes=").Append(visualNodes)
              .Append(" HwndHostCount=").Append(nativeHosts.Count);
            foreach (var item in nativeHosts) sb.Append(" [").Append(item).Append("]");
            return sb.ToString();
        }

        static void CollectNativeHosts(DependencyObject node, List<string> found, ref int visited, int depth)
        {
            if (node == null || depth > 64 || visited >= 2048) return;
            visited++;
            if (node is HwndHost nativeHost)
            {
                IntPtr handle = IntPtr.Zero;
                try { handle = nativeHost.Handle; } catch { }
                var item = new StringBuilder(nativeHost.GetType().FullName ?? nativeHost.GetType().Name);
                item.Append(" Handle=0x").Append(handle.ToInt64().ToString("X"));
                try { item.Append(" IsWindow=").Append(handle != IntPtr.Zero && IsWindow(handle)); } catch { }
                try { item.Append(" Parent=0x").Append(GetParent(handle).ToInt64().ToString("X")); } catch { }
                try
                {
                    uint processId;
                    uint threadId = GetWindowThreadProcessId(handle, out processId);
                    item.Append(" OwnerThread=").Append(threadId).Append(" OwnerProcess=").Append(processId);
                }
                catch { }
                found.Add(item.ToString());
            }

            int count;
            try { count = VisualTreeHelper.GetChildrenCount(node); }
            catch { return; }
            for (int i = 0; i < count; i++)
            {
                DependencyObject child;
                try { child = VisualTreeHelper.GetChild(node, i); }
                catch { continue; }
                CollectNativeHosts(child, found, ref visited, depth + 1);
            }
        }

        static void AppendWindow(StringBuilder sb, string label, IntPtr hwnd)
        {
            sb.Append(" ").Append(label).Append("=0x").Append(hwnd.ToInt64().ToString("X"));
            if (hwnd == IntPtr.Zero) { sb.Append(" IsWindow=False"); return; }
            try { sb.Append(" IsWindow=").Append(IsWindow(hwnd)); } catch { }
            try { sb.Append(" Parent=0x").Append(GetParent(hwnd).ToInt64().ToString("X")); } catch { }
            try
            {
                uint processId;
                uint threadId = GetWindowThreadProcessId(hwnd, out processId);
                sb.Append(" OwnerThread=").Append(threadId).Append(" OwnerProcess=").Append(processId);
            }
            catch { }
        }

        internal void ResetContent()
        {
            Dispatcher.VerifyAccess();
            if (content != null && host.Children.Contains(content))
                host.Children.Remove(content);
            content = null;
            notice.Text = "Загрузка…";
            if (!host.Children.Contains(notice))
                host.Children.Add(notice);
            ScheduleDiagnosticCapture("ContentReset");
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
                ScheduleDiagnosticCapture("ContentPopulated");
                return true;
            }
            catch (Exception ex)
            {
                notice.Text = "Не удалось загрузить панель. Повторите открытие.";
                if (!host.Children.Contains(notice))
                    host.Children.Add(notice);
                try { log?.Invoke(ex); } catch { }
                ScheduleDiagnosticCapture("PopulateFailed");
                return false;
            }
        }
    }
}
