using System;
using System.Collections.Generic;
using System.Linq;

namespace VKiPT.Utilities
{
    internal static class TagAlignOwnershipPolicy
    {
        // A lookup preserves encounter order of groups and of members within each group.
        // Build only within a read phase; never reuse an index across model writes.
        internal static ILookup<string,T> IndexGroups<T>(IEnumerable<T> rows, Func<T,string> group)
            => rows.ToLookup(group, StringComparer.Ordinal);

        internal static bool Exact(IEnumerable<string> expected, IEnumerable<string> actual, int minimum)
        {
            if (expected == null || actual == null) return false;
            var a = expected.ToArray();
            var b = actual.ToArray();
            return a.Length >= minimum && a.Length == b.Length &&
                a.All(x => !string.IsNullOrWhiteSpace(x)) && b.All(x => !string.IsNullOrWhiteSpace(x)) &&
                a.Distinct(StringComparer.Ordinal).Count() == a.Length &&
                b.Distinct(StringComparer.Ordinal).Count() == b.Length &&
                new HashSet<string>(a, StringComparer.Ordinal).SetEquals(b);
        }

        internal static bool ExactOrder(IEnumerable<string> expected, IEnumerable<string> actual)
        {
            return Exact(expected, actual, 2) && expected.SequenceEqual(actual, StringComparer.Ordinal);
        }

        internal static bool FullSelection(IEnumerable<string> members, IEnumerable<string> selected)
        {
            var set = selected as HashSet<string>;
            if(set==null || !Equals(set.Comparer,StringComparer.Ordinal)) set=new HashSet<string>(selected,StringComparer.Ordinal);
            return set.Count == 0 || members.All(set.Contains);
        }

        internal static bool CanAlignIndividually(bool isSample,bool changesRequested,bool hasGroup,bool proven,int lineCount)
        {
            return isSample || !changesRequested || !hasGroup || (proven && lineCount==0);
        }

        internal static bool OwnLine(string context, string group, string uid, string geometry,
            string actualContext, string actualGroup, string actualUid, string actualGeometry)
        {
            return !string.IsNullOrEmpty(context) && !string.IsNullOrEmpty(group) &&
                !string.IsNullOrEmpty(uid) && !string.IsNullOrEmpty(geometry) &&
                context == actualContext && group == actualGroup && uid == actualUid && geometry == actualGeometry;
        }
    }
}
