using System;
using System.Collections.Generic;

namespace VKiPT.Utilities
{
    // Created inside one API read/operation only. A failed factory is never cached;
    // no cache is retained across ExternalEvents, document changes, or view activation.
    internal sealed class VisibilityOperationMemo<TKey,TValue>
    {
        readonly Dictionary<TKey,TValue> values=new Dictionary<TKey,TValue>();
        internal TValue Get(TKey key,Func<TValue> read)
        {
            if(values.TryGetValue(key,out var value))return value;
            value=read();values.Add(key,value);return value;
        }
    }

    internal sealed class VisibilityLinkedLevel
    {
        internal string Name;
        internal double Elevation;
    }

    internal static class VisibilityOperationIndex
    {
        // Preserve the established linked-view selection: exact level name first,
        // then nearest elevation (collector order breaks ties), then first view.
        internal static T ChooseLinkedView<T>(IList<T> candidates,string hostLevel,double? hostElevation,Func<T,VisibilityLinkedLevel> level) where T:class
        {
            if(candidates.Count==0)return null;
            if(!hostElevation.HasValue)return candidates[0];
            T closest=null;double distance=0;
            foreach(var candidate in candidates)
            {
                var fact=level(candidate);
                if(fact==null)continue;
                if(fact.Name==hostLevel)return candidate;
                double d=Math.Abs(fact.Elevation-hostElevation.Value);
                if(closest==null||d.CompareTo(distance)<0){closest=candidate;distance=d;}
            }
            return closest??candidates[0];
        }

        // Scan each other view once for all candidate filters. If even one reference
        // list is unreadable, treat every not-yet-proven filter as shared (fail closed).
        internal static HashSet<T> SharedReferences<T>(IEnumerable<T> candidateIds,IEnumerable<Func<IEnumerable<T>>> referenceReaders)
        {
            var remaining=new HashSet<T>(candidateIds);
            var shared=new HashSet<T>();
            if(remaining.Count==0)return shared;
            try
            {
                foreach(var read in referenceReaders)
                {
                    foreach(var id in read())if(remaining.Remove(id))shared.Add(id);
                    if(remaining.Count==0)break;
                }
            }
            catch
            {
                // Both a reference reader and lazy view enumeration may fail.
                shared.UnionWith(remaining);
            }
            return shared;
        }

        internal static bool ExactDeletion<T>(IEnumerable<T> requested,IEnumerable<T> actual)
            =>actual!=null&&new HashSet<T>(requested).SetEquals(actual);

    }
}
