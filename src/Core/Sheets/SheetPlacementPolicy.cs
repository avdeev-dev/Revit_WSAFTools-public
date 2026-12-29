using System;
using System.Collections.Generic;
using System.Linq;

namespace VKiPT.Utilities
{
    internal static class SheetPlacementPolicy
    {
        internal static bool CanPlace(bool alreadyPlaced,bool multiPlace,bool explicitRepeat)
            => !alreadyPlaced||multiPlace&&explicitRepeat;

        internal static bool Complete(int requested,int placed,int skipped)
            => requested>=0&&placed>=0&&skipped>=0&&(long)placed+skipped==requested;

        internal static bool ExactInstances(IEnumerable<long> expected,IEnumerable<long> actual)
        {
            var first=expected.ToArray();
            var second=actual.ToArray();
            return first.Length==second.Length&&first.Distinct().Count()==first.Length&&
                second.Distinct().Count()==second.Length&&new HashSet<long>(first).SetEquals(second);
        }

        // Revit represents an unset text parameter as null; an explicitly empty field is equivalent.
        internal static bool SameText(string actual,string expected)
            => string.Equals(actual??"",expected??"",StringComparison.Ordinal);

        internal static bool SameScope(IEnumerable<(string id,string name)> before,IEnumerable<(string id,string name)> now)
        {
            var first=before.ToArray();
            var second=now.ToArray();
            return first.Length==second.Length&&first.Select(x=>x.id).Distinct().Count()==first.Length&&
                second.Select(x=>x.id).Distinct().Count()==second.Length&&
                new HashSet<(string,string)>(first).SetEquals(second);
        }
    }
}
