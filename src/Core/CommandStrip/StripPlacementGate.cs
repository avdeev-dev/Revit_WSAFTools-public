using System;

namespace VKiPT.Utilities
{
    // Detached screen-pixel data only. No Revit API or WPF object retained across ticks.
    internal readonly struct StripScreenRect
    {
        internal readonly int Left,Top,Right,Bottom;
        internal StripScreenRect(int left,int top,int right,int bottom)
        {Left=left;Top=top;Right=right;Bottom=bottom;}
        internal long Width=>(long)Right-Left;
        internal long Height=>(long)Bottom-Top;
        internal bool Valid=>Width>0&&Height>0;
        public override string ToString()=>Left+","+Top+","+Right+","+Bottom;
    }

    internal sealed class StripPlacementGate
    {
        private string previous;
        // First valid sample after start, change or suspension is never sufficient.
        internal bool Observe(string sample)
        {
            if(string.IsNullOrEmpty(sample)){Reset();return false;}
            bool stable=String.Equals(previous,sample,StringComparison.Ordinal);
            previous=sample;
            return stable;
        }
        internal void Reset(){previous=null;}

        internal static bool TryFit(StripScreenRect main,StripScreenRect drawing,StripScreenRect view,
            uint dpi,int reserved,out StripScreenRect result)
        {
            result=default(StripScreenRect);
            if(!main.Valid||!drawing.Valid||!view.Valid||reserved<0)return false;
            result=new StripScreenRect(
                Math.Max(main.Left,Math.Max(drawing.Left,view.Left)),
                Math.Max(main.Top,Math.Max(drawing.Top,view.Top)),
                Math.Min(main.Right,Math.Min(drawing.Right,view.Right)),
                Math.Min(main.Bottom,Math.Min(drawing.Bottom,view.Bottom)));
            double scale=(dpi==0?96:dpi)/96.0;
            return result.Valid&&result.Width<=int.MaxValue&&result.Height<=int.MaxValue
                && result.Width>=Math.Max(280,Math.Ceiling(280*scale))
                && result.Height>=Math.Max(160,Math.Ceiling(Math.Max(160,reserved+64.0)*scale));
        }
    }
}
