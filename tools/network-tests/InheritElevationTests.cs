using System;
using VKiPT.Utilities.Shared;

internal static class InheritElevationTests
{
    internal static void Run(Action<bool, string> check)
    {
        var gate = new InheritElevationActivationGate();
        const string first = "pipe-tab|inherit-elevation";

        check(gate.ShouldInvoke(first, false, true, true),
            "inherit elevation first visible context requests one activation");
        gate.MarkInvoked(first);
        check(!gate.ShouldInvoke(first, false, true, true),
            "inherit elevation does not re-execute when AdWindows leaves IsChecked false");
        check(!gate.ShouldInvoke(first, true, true, true),
            "inherit elevation checked native toggle does not execute again");
        check(!gate.ShouldInvoke(first, false, true, true),
            "inherit elevation reasserts visual checked state without toggling command");

        const string second = "pipe-tab-next|inherit-elevation";
        check(gate.ShouldInvoke(second, false, true, true),
            "inherit elevation new contextual session may activate once");

        check(!gate.ShouldInvoke(second, false, false, true),
            "inherit elevation disabled target resets activation gate");
        check(gate.ShouldInvoke(second, false, true, true),
            "inherit elevation re-enabled target may activate again");

        check(!gate.ShouldInvoke(second, false, true, false),
            "inherit elevation hidden target resets activation gate");
        check(gate.ShouldInvoke(second, false, true, true),
            "inherit elevation visible target after hidden state activates once");

        check(!gate.ShouldInvoke("", false, true, true),
            "inherit elevation missing contextual identity resets gate");
        check(gate.ShouldInvoke(first, false, true, true),
            "inherit elevation can activate after context disappears");
        gate.Reset();
        check(gate.ShouldInvoke(first, false, true, true),
            "inherit elevation explicit off/on reset permits a fresh activation");
    }
}
