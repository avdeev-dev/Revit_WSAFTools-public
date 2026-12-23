using System;
using VKiPT.Utilities;

internal static class TagShelfEdgeTests
{
    internal static void Run(Action<bool,string> check)
    {
        const double tolerance=0.001;
        check(!TagShelfEdge.Right(10,18,tolerance,2,30),"left leader elbow wins over far right element");
        check(TagShelfEdge.Right(10,18,tolerance,22,0),"right leader elbow wins over far left element");
        check(TagShelfEdge.Right(10,18,tolerance,null,25,0),"free end determines right side");
        check(!TagShelfEdge.Right(-18,-10,tolerance,null,null,-25),"negative view coordinates left");
        check(TagShelfEdge.Right(-18,-10,tolerance,null,null,-3),"vertical/negative text-axis right");
        check(TagShelfEdge.Right(0,14,tolerance,13),"interior cue nearer right");
        check(!TagShelfEdge.Right(0,14,tolerance,7),"ambiguous midpoint deterministic left");
        check(!TagShelfEdge.Right(0,14,tolerance,null,null,null),"no evidence conventional left");
        double a=TagShelfEdge.Translation(40,10,18,false);
        double b=TagShelfEdge.Translation(40,-8,6,true);
        check(a==30&&b==34&&TagShelfEdge.Anchor(10+a,18+a,false)==40&&
            TagShelfEdge.Anchor(-8+b,6+b,true)==40,"different-width opposing edges align at shared shelf, not head or center");
        check(TagShelfEdge.Translation(40,40,48,false)==0&&TagShelfEdge.Translation(40,26,40,true)==0,
            "edge-aligned marks do not drift on repeat");
        check(TagShelfEdge.Anchor(-11,3,true)==3&&TagShelfEdge.Anchor(-11,3,false)==-11,
            "asymmetric family endpoints preserved");
    }
}
