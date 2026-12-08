using System;

namespace WFAS.Update3
{
    // Revit-independent lifecycle bridge. A product adapter supplies the
    // synchronous Revit startup callback and keeps this object alive until
    // Revit OnShutdown has completed. This class never loads assemblies.
    public sealed class UnifiedLoaderHost
    {
        readonly object gate = new object();
        readonly UnifiedBootstrapCoordinator coordinator;
        UnifiedBootstrapSession session;
        bool started, shutdown;

        public UnifiedLoaderHost(UnifiedBootstrapCoordinator coordinator)
        {
            this.coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        }

        public bool Started { get { lock (gate) return started; } }
        public bool IsShutdown { get { lock (gate) return shutdown; } }
        public UnifiedReleaseDescriptor Selected { get { lock (gate) return session == null ? null : session.Selected; } }
        public StartupMode? Mode { get { lock (gate) return session == null ? (StartupMode?)null : session.Mode; } }
        public bool Confirmed { get { lock (gate) return session != null && session.Confirmed; } }
        public bool Failed { get { lock (gate) return session != null && session.Failed; } }

        // The callback must return only after the product Loader has completed
        // its synchronous startup initialization. Do not start a second Loader
        // if it throws: assemblies may already have been loaded into Revit.
        public UnifiedReleaseDescriptor Start(Action<string, UnifiedReleaseDescriptor> activate)
        {
            if (activate == null) throw new ArgumentNullException(nameof(activate));
            lock (gate)
            {
                if (shutdown) throw new ObjectDisposedException(nameof(UnifiedLoaderHost));
                if (started) throw new InvalidOperationException("Loader host already started");
                started = true;
                session = coordinator.Prepare();
                try
                {
                    activate(session.LoaderPath, session.Selected);
                    session.ConfirmInitialized(session.Selected);
                    return session.Selected;
                }
                catch
                {
                    // Retain the session and its file pin until OnShutdown.
                    // A later Revit process will recover an unconfirmed trial.
                    if (!session.Confirmed && !session.Failed)
                        session.ReportFailure();
                    throw;
                }
            }
        }

        // Call only from the product IExternalApplication.OnShutdown path,
        // after the host has stopped invoking product code.
        public void OnShutdown()
        {
            lock (gate)
            {
                if (shutdown) return;
                shutdown = true;
                if (session != null)
                {
                    session.Dispose();
                    session = null;
                }
            }
        }
    }
}
