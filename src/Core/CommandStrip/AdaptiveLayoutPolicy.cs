using System;
using System.Collections.Generic;

namespace VKiPT.Utilities
{
    // Geometry only; independent of Revit/WPF. Rectangles are screen pixels.
    internal static class AdaptiveLayoutPolicy
    {
        internal static bool Supported(string version,string build) =>
            version=="2024" && (build=="20241105_1515(x64)" || build=="24.3.10.22");

        internal static bool ValidLayout(IReadOnlyList<StripScreenRect> panes)
        {
            if(panes==null||panes.Count<1||panes.Count>6)return false;
            for(int i=0;i<panes.Count;i++)
            {
                if(!panes[i].Valid)return false;
                for(int j=0;j<i;j++)if(Overlap(panes[i],panes[j])>0)return false;
            }
            return true;
        }

        internal static bool TryActive(StripScreenRect active,IReadOnlyList<StripScreenRect> panes,out int index)
        {
            index=-1;
            if(!active.Valid||!ValidLayout(panes))return false;
            for(int i=0;i<panes.Count;i++)
            {
                double area=Overlap(active,panes[i]);
                if(area<Area(active)*0.80 || area<Area(panes[i])*0.80)continue;
                if(index>=0){index=-1;return false;}
                index=i;
            }
            return index>=0;
        }

        internal static bool Compact(int paneCount,double width) => paneCount>1 || width<620;
        private static double Area(StripScreenRect r)=>(double)r.Width*r.Height;
        private static double Overlap(StripScreenRect a,StripScreenRect b)=>
            (double)Math.Max(0L,(long)Math.Min(a.Right,b.Right)-Math.Max(a.Left,b.Left))*
            Math.Max(0L,(long)Math.Min(a.Bottom,b.Bottom)-Math.Max(a.Top,b.Top));
    }

    internal sealed class AdaptiveAttachGate
    {
        private string previous;
        private long since,notBefore;
        internal void Suspend(long now){previous=null;notBefore=now+1000;}
        internal bool Observe(string sample,long now)
        {
            if(string.IsNullOrEmpty(sample)){Suspend(now);return false;}
            if(now<notBefore)return false;
            if(!string.Equals(sample,previous,StringComparison.Ordinal))
            {previous=sample;since=now;return false;}
            return now-since>=1000;
        }
    }
}
