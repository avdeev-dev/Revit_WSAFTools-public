using System;

namespace VKiPT.Utilities.Loader
{
    internal enum PaneDecision { Wait, Show, Ready, Failed }

    // Wait for Revit's native pane, then show it. A timeout is a visible failure,
    // never an automatic switch to a non-dockable WPF window.
    internal sealed class DeferredPaneOpen
    {
        internal const double TimeoutSeconds = 60;
        internal bool Pending { get; private set; }
        bool showIssued;
        double started;

        internal void Request(double now)
        {
            if (Pending) return;
            Pending = true;
            started = now;
            showIssued = false;
        }

        internal PaneDecision Step(double now, bool registered, bool exists, bool shown, bool ready)
        {
            if (!Pending) return PaneDecision.Wait;
            if (!registered) return PaneDecision.Failed;
            if (exists && shown && ready) return PaneDecision.Ready;
            if (now - started >= TimeoutSeconds) return PaneDecision.Failed;
            if (!exists) return PaneDecision.Wait;
            if (!shown && !showIssued)
            {
                showIssued = true;
                return PaneDecision.Show;
            }
            return PaneDecision.Wait;
        }

        internal void Complete()
        {
            Pending = false;
            showIssued = false;
        }
    }
}
