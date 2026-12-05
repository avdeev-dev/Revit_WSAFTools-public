using System;

namespace VKiPT.Utilities.Loader
{
    internal enum PaneDecision { Wait, Show, Ready, Failed }

    // Revit creates the native pane window asynchronously after registration.
    // Wait for PaneExists before calling GetDockablePane. Count timeout only
    // while a document is open and cap each Idling gap to one second.
    internal sealed class DeferredPaneOpen
    {
        internal const double TimeoutSeconds = 60;
        internal bool Pending { get; private set; }
        double elapsed;
        double lastTick;
        bool showIssued;

        internal void Request(double now)
        {
            if (Pending) return;
            Pending = true;
            elapsed = 0;
            lastTick = now;
            showIssued = false;
        }

        internal PaneDecision Step(double now, bool registered, bool exists, bool shown, bool ready, bool documentOpen)
        {
            if (!Pending) return PaneDecision.Wait;
            if (!registered) return PaneDecision.Failed;
            if (exists && shown && ready) return PaneDecision.Ready;

            double delta = Math.Max(0, now - lastTick);
            lastTick = now;
            if (documentOpen) elapsed += Math.Min(delta, 1.0);
            if (documentOpen && elapsed >= TimeoutSeconds) return PaneDecision.Failed;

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
            elapsed = 0;
            lastTick = 0;
            showIssued = false;
        }
    }
}
