using System;

namespace VKiPT.Utilities
{
    // Session-local mode, not a permission or release channel. Fail closed without the new loader.
    internal static class ExperimentalMode
    {
        internal static bool Enabled => AppDomain.CurrentDomain.GetData("VKiPT.Ribbon.ExperimentalReady") is bool ready && ready;
    }
}
