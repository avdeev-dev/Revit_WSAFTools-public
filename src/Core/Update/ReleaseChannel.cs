using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace WFAS.HotUpdate
{
    public enum ReleaseChannel { Stable, Alpha }

    // Pure channel/metadata rules. Network provenance and package verification are separate gates.
    public static class ReleaseChannelPolicy
    {
        public static bool TryVersion(string tag, bool draft, bool prerelease, ReleaseChannel channel, out Version version)
        {
            version = null;
            if (draft || (channel != ReleaseChannel.Stable && channel != ReleaseChannel.Alpha)) return false;
            bool alpha = channel == ReleaseChannel.Alpha;
            if (prerelease != alpha || string.IsNullOrEmpty(tag) || tag.Length > 64) return false;
            var m = Regex.Match(tag, @"\Av(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-alpha)?\z", RegexOptions.CultureInvariant);
            if (!m.Success || m.Groups[4].Success != alpha) return false;
            int major, minor, patch;
            if (!int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out major) ||
                !int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out minor) ||
                !int.TryParse(m.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out patch)) return false;
            version = new Version(major, minor, patch);
            return true;
        }

        public static bool IsNewer(Version candidate, Version installed)
        {
            if (candidate == null || installed == null || candidate.Build < 0 || installed.Build < 0) return false;
            return new Version(candidate.Major, candidate.Minor, candidate.Build, Math.Max(0, candidate.Revision)) >
                new Version(installed.Major, installed.Minor, installed.Build, Math.Max(0, installed.Revision));
        }

        public static bool AssetMetadataMatches(string expectedName, string actualName, long bytes, long maxBytes, string digest)
        {
            return !string.IsNullOrEmpty(expectedName) &&
                expectedName.IndexOfAny(new[] { '/', '\\', ':', '\0' }) < 0 &&
                string.Equals(expectedName, actualName, StringComparison.Ordinal) &&
                bytes > 0 && maxBytes > 0 && bytes <= maxBytes &&
                Regex.IsMatch(digest ?? "", @"\Asha256:[0-9a-fA-F]{64}\z", RegexOptions.CultureInvariant);
        }
    }
}
