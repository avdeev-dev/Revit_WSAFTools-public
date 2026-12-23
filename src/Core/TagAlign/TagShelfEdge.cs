using System;

namespace VKiPT.Utilities
{
    // Projected coordinates along the text axis (view right, or view up for vertical tags).
    // TagHeadPosition is a placement origin, not a reliable center or edge of the label.
    internal static class TagShelfEdge
    {
        internal static bool Right(double left,double right,double tolerance,params double?[] cues)
        {
            if(!Finite(left)||!Finite(right)||right<left||!Finite(tolerance)||tolerance<0)
                throw new ArgumentException("Invalid shelf geometry.");
            // The first unambiguous exterior point (elbow, free end, then element)
            // tells which endpoint the leader approaches; the label origin is irrelevant.
            foreach(var cue in cues)
            {
                if(!cue.HasValue||!Finite(cue.Value))continue;
                if(cue.Value<left-tolerance)return false;
                if(cue.Value>right+tolerance)return true;
            }
            // When the leader ends inside the projected interval, prefer the nearer
            // endpoint using the highest-priority available cue. A tie keeps the
            // previous conventional left side, without estimating from TagHeadPosition.
            foreach(var cue in cues)
            {
                if(!cue.HasValue||!Finite(cue.Value))continue;
                return right-cue.Value<cue.Value-left-tolerance;
            }
            return false;
        }

        internal static double Anchor(double left,double right,bool rightSide)=>rightSide?right:left;
        internal static double Translation(double target,double left,double right,bool rightSide)=>
            target-Anchor(left,right,rightSide);
        private static bool Finite(double x)=>!double.IsNaN(x)&&!double.IsInfinity(x);
    }
}
