using System;

namespace VKiPT.Utilities.Loader
{
    // Compatibility name for the existing update gate. No native panes are registered.
    internal static class TasksPane
    {
        internal static bool Busy => AppDomain.CurrentDomain.GetData("VKiPT.CommandStrip.Session") is IDisposable;
    }
}
