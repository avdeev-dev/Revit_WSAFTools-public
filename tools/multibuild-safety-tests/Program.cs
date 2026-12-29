using System;
using System.Collections.Generic;
using System.Linq;
using VKiPT.Utilities;
using P=VKiPT.Utilities.MultiBuildGeometry.Point;
using E=VKiPT.Utilities.MultiBuildIntegrity.PortLink;
internal static class Program
{
    static void Check(bool success,string label){if(!success)throw new Exception("FAIL: "+label);Console.WriteLine("PASS: "+label);}
    static P At(double x,double y,double z=0)=>new P(x,y,z);
    static E[] Chain(params E[] half)=>half.Concat(half.Select(x=>x.Reverse)).ToArray();
    static void Main()
    {
        long a=3000000001L,b=3000000002L,c=3000000003L,d=3000000004L;
        var straight=Chain(new E(a,1,b,0));
        Check(MultiBuildIntegrity.IsSimplePath(new[]{a,b},a,b,straight),"direct physical continuation uses 64-bit IDs");
        var bend=Chain(new E(a,1,c,0),new E(c,1,b,0));
        Check(MultiBuildIntegrity.IsSimplePath(new[]{a,b,c},a,b,bend),"one fitting joins exactly both pipe ends");
        var vertical=Chain(new E(a,1,c,0),new E(c,1,d,0),new E(d,1,b,0));
        Check(MultiBuildIntegrity.IsSimplePath(new[]{a,b,c,d},a,b,vertical),"vertical with two intermediate connections uses one chain");
        Check(!MultiBuildIntegrity.IsSimplePath(new[]{a,b,c},a,b,bend.Concat(Chain(new E(c,2,d,0)))),"unexpected external branch cannot pass graph verification");
        Check(!MultiBuildIntegrity.IsSimplePath(new[]{a,b,c},a,b,bend.Concat(Chain(new E(a,2,b,2)))),"extra cross connection rejected despite existing path");
        Check(!MultiBuildIntegrity.IsSimplePath(new[]{a,b,c},a,b,Chain(new E(a,1,c,0),new E(c,0,b,0))),"internal node cannot reuse one connector port twice");
        Check(!MultiBuildIntegrity.IsSimplePath(new[]{a,b,c},a,b,new[]{new E(a,1,c,0),new E(c,1,b,0),new E(c,0,a,1),new E(b,1,c,1)}),"missing exact reciprocal connector IDs rejected");
        Check(!MultiBuildIntegrity.IsSimplePath(new[]{a,b,c,d,5L},a,b,Chain(new E(a,1,b,0),new E(c,1,d,0),new E(d,1,5,0),new E(5,1,c,0))),"disconnected cycle with correct counts rejected");
        var geometry=MultiBuildGeometry.Calculate(At(0,0,1000),At(1000,0,1000),At(1100,100,1000),At(1100,1600,1000),
            At(0,200,1000),At(750,200,1075),true,30,2000,true);
        var s=geometry.Start;var e=geometry.End;var direction=e-s;
        Check(MultiBuildIntegrity.MatchesIndividualSlope(s,e,direction,.1),"uphill follower independent of level leading pipe");
        Check(MultiBuildIntegrity.MatchesIndividualSlope(e,s,direction,.1),"connector endpoint order does not change sign of slope");
        Check(!MultiBuildIntegrity.MatchesIndividualSlope(s,e,direction,-.1),"downhill and uphill direction cannot be exchanged");
        Check(!MultiBuildIntegrity.MatchesIndividualSlope(At(0,0,0),At(30,0,.8),At(1,0),0),"sub-millimetre short-spool drift still fails independent slope check");
        Check(!MultiBuildIntegrity.MatchesIndividualSlope(At(0,0),At(0,0,20),At(1,0),0),"vertical is not a horizontal follower");
        Check(!MultiBuildIntegrity.MatchesIndividualSlope(At(0,0),At(100,0),At(0,100),0),"perpendicular axis cannot masquerade as zero slope");
        Check(MultiBuildIntegrity.MatchesOffset(s,e,At(1100,100),At(1100,1600),geometry.Offset,1),"left-bend signed spacing retained");
        Check(!MultiBuildIntegrity.MatchesOffset(s+At(1.1,0),e,At(1100,100),At(1100,1600),geometry.Offset,1),"spacing drift at either endpoint rejected");
        Check(!MultiBuildIntegrity.MatchesOffset(s,e,At(1100,100),At(1100,1600),-geometry.Offset,1),"opposite side of leader rejected");
        Check(MultiBuildIntegrity.SameUnorientedSegment(At(200,0),At(0,0),At(0,0),At(200,0),1),"same ID geometry snapshot allows reversed endpoint order");
        Check(!MultiBuildIntegrity.SameUnorientedSegment(At(0,0),At(200,0),At(0,0),At(300,0),1),"same ID shortened to old axis is distinct from tentative extension");
        Check(!MultiBuildIntegrity.SameUnorientedSegment(At(0,0),At(200,0),At(2,0),At(202,0),1),"parallel shifted source is not an unchanged snapshot");
    }
}
