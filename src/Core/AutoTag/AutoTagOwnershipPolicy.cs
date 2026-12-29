using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Security.Cryptography;

namespace VKiPT.Utilities
{
    // Pure persisted evidence. A copied view, recycled numeric id, changed instance,
    // type or incomplete annotation group must never qualify for deletion.
    internal static class AutoTagOwnershipPolicy
    {
        internal sealed class Entry
        {
            internal string UniqueId, TypeId, Fingerprint, Coverage;
            internal bool Valid => !string.IsNullOrEmpty(UniqueId) && !string.IsNullOrEmpty(TypeId) &&
                !string.IsNullOrEmpty(Fingerprint) && Coverage != null;
        }
        internal sealed class Group
        {
            internal string ViewId;
            internal bool Dimension;
            internal List<Entry> Entries = new List<Entry>();
            internal bool Valid => !string.IsNullOrEmpty(ViewId) && Entries.Count > 0 &&
                Entries.All(e => e != null && e.Valid) &&
                Entries.Select(e => e.UniqueId).Distinct(StringComparer.Ordinal).Count() == Entries.Count &&
                Entries.Any(e => e.Coverage.Length > 0) &&
                (!Dimension || Entries.Count == 1 && Entries[0].Coverage.Length > 0);
        }

        static string Encode(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s ?? ""));
        static string Decode(string s) => Encoding.UTF8.GetString(Convert.FromBase64String(s));

        internal static string Serialize(Group group)
        {
            if (!group.Valid) throw new InvalidOperationException("Invalid AutoTag ownership group.");
            var rows = group.Entries.Select(e =>
                string.Join(",", Encode(e.UniqueId), Encode(e.TypeId), Encode(e.Fingerprint), Encode(e.Coverage)));
            return string.Join(";", new[] { "v1", Encode(group.ViewId), group.Dimension ? "D" : "T" }.Concat(rows));
        }

        internal static Group Parse(string data)
        {
            try
            {
                var parts = (data ?? "").Split(';');
                if (parts.Length < 4 || parts[0] != "v1" || parts[2] != "D" && parts[2] != "T") return null;
                var group = new Group { ViewId = Decode(parts[1]), Dimension = parts[2] == "D" };
                foreach (var row in parts.Skip(3))
                {
                    var p = row.Split(',');
                    if (p.Length != 4) return null;
                    group.Entries.Add(new Entry { UniqueId = Decode(p[0]), TypeId = Decode(p[1]), Fingerprint = Decode(p[2]), Coverage = Decode(p[3]) });
                }
                return group.Valid ? group : null;
            }
            catch (FormatException) { return null; }
        }

        internal static bool Matches(Entry expected, Entry actual) => expected != null && actual != null &&
            expected.Valid && actual.Valid && expected.UniqueId == actual.UniqueId && expected.TypeId == actual.TypeId &&
            expected.Fingerprint == actual.Fingerprint && expected.Coverage == actual.Coverage;

        internal static bool GroupMatches(Group expected, Group actual)
        {
            if (expected == null || actual == null || !expected.Valid || !actual.Valid ||
                expected.ViewId != actual.ViewId || expected.Dimension != actual.Dimension ||
                expected.Entries.Count != actual.Entries.Count) return false;
            // Group.Valid already excludes duplicate identities. Exact entry comparison
            // remains unchanged, with one indexed lookup per expected entry.
            var entries = actual.Entries.ToDictionary(e => e.UniqueId, StringComparer.Ordinal);
            return expected.Entries.All(e => entries.TryGetValue(e.UniqueId, out var a) && Matches(e, a));
        }

        // Coverage multiset, not a count: a new mark on a different pipe or a dimension
        // in a different direction cannot replace an old one.
        internal static bool Covers(IEnumerable<string> oldCoverage, IEnumerable<string> newCoverage)
        {
            var available = newCoverage.Where(s => !string.IsNullOrEmpty(s))
                .GroupBy(s => s, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            foreach (var key in oldCoverage.Where(s => !string.IsNullOrEmpty(s)))
            {
                if (!available.TryGetValue(key, out int n) || n == 0) return false;
                available[key] = n - 1;
            }
            return true;
        }

        internal static bool ExactDelete<T>(IEnumerable<T> requested, IEnumerable<T> actual)
            => new HashSet<T>(requested).SetEquals(actual);

        internal static bool ExactIdentities<T>(IDictionary<T,string> expected, IDictionary<T,string> actual)
            => expected.Count == actual.Count && expected.All(p => actual.TryGetValue(p.Key, out var identity) &&
                string.Equals(p.Value, identity, StringComparison.Ordinal));

        internal static string Digest(IEnumerable<string> fields)
        {
            // Length delimiters avoid ambiguous concatenation; SHA256 is an identity
            // fingerprint of current visible state, not independent authentication.
            string data = string.Concat(fields.Select(s => (s ?? "").Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + (s ?? "")));
            using (var sha = SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(data)));
        }
    }
}
