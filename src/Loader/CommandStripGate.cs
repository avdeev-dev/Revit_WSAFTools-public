using System;
namespace VKiPT.Utilities.Loader
{
    internal static class CommandStripGate
    {
        internal static bool Busy => AppDomain.CurrentDomain.GetData("VKiPT.CommandStrip.Session") is IDisposable;
    }
}
