using System;

namespace VKiPT.Utilities.Loader
{
    internal enum PaneDecision { Wait, Show, Ready, Floating }
    // Pure bounded state machine; UI and Revit calls remain in PaneHost.
    internal sealed class DeferredPaneOpen
    {
        internal const double TimeoutSeconds = 10;
        internal bool Pending { get; private set; }
        internal bool Floating { get; private set; }
        bool showIssued;
        double started;

        internal void Request(double now, bool floating)
        {
            if (floating) Floating = true;
            if (Pending) return;
            Pending = true;
            started = now;
            showIssued = false;
        }

        internal PaneDecision Step(double now, bool registered, bool exists, bool shown, bool ready)
        {
            if (!Pending) return PaneDecision.Wait;
            if (Floating || !registered) return PaneDecision.Floating;
            if (exists && shown && ready) return PaneDecision.Ready;
            if (now - started >= TimeoutSeconds) return PaneDecision.Floating;
            if (!exists) { showIssued = false; return PaneDecision.Wait; }
            if (!shown && !showIssued) { showIssued = true; return PaneDecision.Show; }
            return PaneDecision.Wait;
        }

        internal void UseFloating() { Floating = true; }
        internal void Complete() { Pending = false; showIssued = false; }
    }
}
