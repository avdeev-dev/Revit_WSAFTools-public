using System;
using System.Collections.Generic;
using System.Linq;

namespace VKiPT.Utilities.Network
{
    // One immutable report snapshot. Filtering in the WPF window switches
    // between two prebuilt ordered lists rather than sorting and allocating
    // every row for each flag transition. No Revit API or cross-session cache.
    internal sealed class NetworkReportRows<T>
    {
        internal readonly T[] All, Observations;
        internal NetworkReportRows(IEnumerable<NetworkNode> nodes,Func<NetworkNode,T> project)
        {
            var all=new List<T>();var observed=new List<T>();
            foreach(var node in nodes.OrderBy(n=>n.Group).ThenBy(n=>n.Id))
            {
                var row=project(node);all.Add(row);
                if(node.Observation)observed.Add(row);
            }
            All=all.ToArray();Observations=observed.ToArray();
        }
        internal T[] Visible(bool onlyObservations)=>onlyObservations?Observations:All;
    }
}
