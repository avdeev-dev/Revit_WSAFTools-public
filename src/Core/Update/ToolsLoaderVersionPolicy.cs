using System;

namespace WFAS.HotUpdate
{
    // Version shape only, never proof of binary or hot-contract compatibility.
    // Kept compatible with the native Developer Center C# 5 compiler.
    public static class ToolsLoaderVersionPolicy
    {
        public static bool Matches(Version actual, Version release, bool loader, bool independent)
        {
            if (actual == null || release == null || actual.Build < 0 || actual.Revision != 0 ||
                release.Build < 0 || release.Revision > 0) return false;
            var expected = new Version(release.Major,release.Minor,release.Build,0);
            if (actual <= new Version(0,0,0,0)) return false;
            if (actual == expected) return true;
            return loader && independent && actual >= new Version(4,5,12,0) && actual < expected;
        }
    }
}
