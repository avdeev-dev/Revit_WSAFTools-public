using System;
using System.Linq;
using G=VKiPT.Utilities.Shared.PipeSpacingGeometry;
internal static class PipeSpacingTests
{
    static G.Segment S(long id,double x,double y,double bx,double by)=>new G.Segment(id,new G.Point(x,y),new G.Point(bx,by));
    internal static void Run(Action<bool,string> check)
    {
        bool rejected=false;
        var a=S(3000000001,10,0,10,100);var b=S(2,0,100,0,0);var c=S(3,30,0,30,100);
        var moves=G.Plan(new[]{c,a,b},20,out var n);
        check(moves[0].Id==2&&moves[0].Offset==0&&moves[1].Id==a.Id&&moves[1].Offset==10&&moves[2].Offset==10&&n.X==1,"left anchor and reversed direction");
        var horizontalAxes=new[]{S(1,0,0,100,0),S(2,100,50,0,50)};
        check(G.AutoAnchorId(horizontalAxes)==1,"automatic anchor is bottommost for horizontal axes");
        var horizontal=G.Plan(horizontalAxes,20,out n);
        check(horizontal[0].Id==2&&Math.Abs(horizontal[0].Offset-30)<1e-8&&
              horizontal[1].Id==1&&Math.Abs(horizontal[1].Offset)<1e-8&&n.Y==-1,
              "bottom anchor for horizontal axes");
        check(G.AutoAnchorId(new[]{c,a,b})==b.Id,"automatic anchor is leftmost for vertical axes");
        var middleAnchor=G.Plan(new[]{c,a,b},20,a.Id,out n);
        check(middleAnchor[0].Id==2&&Math.Abs(middleAnchor[0].Offset+10)<1e-8&&
              middleAnchor[1].Id==a.Id&&Math.Abs(middleAnchor[1].Offset)<1e-8&&
              Math.Abs(middleAnchor[2].Offset)<1e-8&&
              Math.Abs(middleAnchor[1].Target-middleAnchor[0].Target-20)<1e-8&&
              Math.Abs(middleAnchor[2].Target-middleAnchor[1].Target-20)<1e-8,
              "user-selected middle anchor stays fixed and both sides receive equal spacing");
        var rightAnchor=G.Plan(new[]{c,a,b},20,c.Id,out n);
        check(rightAnchor[2].Id==c.Id&&Math.Abs(rightAnchor[2].Offset)<1e-8,
              "user-selected rightmost anchor stays fixed");
        rejected=false;try{G.Plan(new[]{a,b},20,999,out _);}catch(ArgumentException){rejected=true;}
        check(rejected,"anchor must belong to selected pipes");
        var diagonal=G.Plan(new[]{S(1,0,0,100,100),S(2,10,-10,110,90)},20,1,out n);
        check(diagonal[0].Offset==0&&Math.Abs(diagonal[1].Target-diagonal[0].Target-20)<1e-8,"rotated plan with explicit fixed pipe");
        rejected=false;try{G.Plan(new[]{a,S(4,0,0,100,0)},20,out _);}catch(ArgumentException){rejected=true;}check(rejected,"nonparallel rejected");
        rejected=false;try{G.Plan(new[]{a,b},double.NaN,out _);}catch(ArgumentException){rejected=true;}check(rejected,"invalid spacing");
        var moving=b.Shift(new G.Point(8,0));
        check(G.Nearest(moving,new[]{a,c,S(5,9,200,9,300),S(6,0,50,100,50)},new G.Point(8,50),25,out var m)&&m.Id==a.Id&&m.Distance==2&&m.A.X==8&&m.B.X==10,"nearest overlapping parallel");
        var drifting=S(20,0,10,1000,10.0005);
        check(G.Nearest(S(19,0,0,1000,0),new[]{drifting},new G.Point(900,0),20,out var local)&&
              Math.Abs(local.Distance-10.00045)<1e-7&&Math.Abs(local.B.Y-10.00045)<1e-7,
              "nearest distance measured at cursor station, not segment midpoint");
        var reversedDrift=S(21,1000,10.0005,0,10);
        check(G.Nearest(S(19,0,0,1000,0),new[]{reversedDrift},new G.Point(900,0),20,out var reversed)&&
              Math.Abs(reversed.Distance-10.00045)<1e-7&&Math.Abs(reversed.B.X-900)<1e-7,
              "nearest cursor station supports reversed pipe axis");
        var slopedPlan=G.Plan(new[]{S(22,0,0,100,50),S(23,10,20,110,70)},25,out var slopedNormal);
        check(slopedPlan.Count==2&&Math.Abs(slopedPlan[1].Target-slopedPlan[0].Target-25)<1e-8,
              "parallel sloped pipe projections keep plan spacing");
        check(!G.Nearest(moving,new[]{a,c},new G.Point(8,50),1,out _),"range limit");
        check(G.DistanceToSegment(new G.Point(3,50),b,out var f)==3&&f==0.5,"cursor hit");
        var plan=new VKiPT.Utilities.PipeSpacingMovePlan(0.01);
        plan.Add(1,0);plan.Add(2,20);plan.Add(2,20);plan.Add(3,20);plan.Add(4,-10);
        var batches=plan.Batches().ToList();
        check(batches.Count==2&&batches[0].Item1==-10&&batches[1].Item2.SequenceEqual(new long[]{2,3}),"move units deduplicated and batched");
        rejected=false;try{plan.Add(1,20);}catch(InvalidOperationException){rejected=true;}check(rejected,"group anchor conflict");
        rejected=false;try{plan.Add(2,21);}catch(InvalidOperationException){rejected=true;}check(rejected,"group incompatible offsets");
        plan.Add(5,0.001);check(plan.Batches().Sum(x=>x.Item2.Count)==3,"zero shift not moved");
        var before=new System.Collections.Generic.Dictionary<(long,int),double>{{(3000000001,1),0},{(2,3),0.01}};
        var after=new System.Collections.Generic.Dictionary<(long,int),double>(before);
        check(VKiPT.Utilities.PipeSpacingMovePlan.SamePeers(before,after,0.001),"same physical peers");
        after[(2,3)]=0.012;check(!VKiPT.Utilities.PipeSpacingMovePlan.SamePeers(before,after,0.001),"separation rejected");
        after.Remove((2,3));after.Add((2,4),0.01);
        check(!VKiPT.Utilities.PipeSpacingMovePlan.SamePeers(before,after,0.001),"connector replacement rejected");
        check(VKiPT.Utilities.Shared.PipeSpacingDocumentIdentity.SameDocument(41234,41234),
              "same open Revit document identity across wrappers");
        check(!VKiPT.Utilities.Shared.PipeSpacingDocumentIdentity.SameDocument(41234,56789),
              "different Revit document identity is not a local connector edge");
    }
}
