using System;
using System.Collections.Generic;
using System.Linq;
using VKiPT.Utilities;

internal static class RiserContinuityTests
{
    internal static void Run(Action<bool,string> check)
    {
        var anchor=RiserContinuityPolicy.LowestAnchor(new[]{
            new RiserNumberAnchor(50,6000,"2"),new RiserNumberAnchor(51,9000,"2"),
            new RiserNumberAnchor(52,12000,"2"),new RiserNumberAnchor(10,0,"5")});
        check(anchor.Value=="5","RISER lower number prevails over upper majority");
        check(RiserContinuityPolicy.LowestAnchor(new[]{new RiserNumberAnchor(1,0," "),new RiserNumberAnchor(2,3000,"3")}).Value=="3","RISER lowest numbered segment when bottom blank");
        check(RiserContinuityPolicy.LowestAnchor(new[]{new RiserNumberAnchor(9,0,"9"),new RiserNumberAnchor(2,0,"2")}).Value=="2","RISER anchor tie deterministic");
        var upper=new[]{new RiserNumberRequest(0,1,0),new RiserNumberRequest(1,3,0),new RiserNumberRequest(2,5,0)};
        var numbers=RiserContinuityPolicy.AssignNumbers(upper,new[]{2,4},1,true);
        check(numbers[0]==1&&numbers[1]==3&&numbers[2]==5,"RISER upper floors retain gaps 1 3 5");
        var extended=upper.Concat(new[]{new RiserNumberRequest(3,null,double.PositiveInfinity)}).ToList();
        numbers=RiserContinuityPolicy.AssignNumbers(extended,new[]{2,4},1,true);
        check(numbers[3]==6&&numbers[2]==5,"RISER new riser does not fill stopped riser number");
        numbers=RiserContinuityPolicy.AssignNumbers(new[]{new RiserNumberRequest(0,null,0),new RiserNumberRequest(1,null,0)},new[]{1,3},1,false);
        check(numbers[0]==2&&numbers[1]==4,"RISER explicit partial rewrite reserves outside scope");
        numbers=RiserContinuityPolicy.AssignNumbers(new[]{new RiserNumberRequest(0,7,9000),new RiserNumberRequest(1,7,0)},new int[0],1,true);
        check(numbers[1]==7&&numbers[0]==8,"RISER duplicate number lower anchor wins");
        var edges=RiserContinuityPolicy.UniqueContinuations(new[]{Tuple.Create(1L,2L),Tuple.Create(2L,3L),Tuple.Create(2L,3L)});
        check(edges.Count==2,"RISER physical chain across three floors");
        check(RiserContinuityPolicy.UniqueContinuations(new[]{Tuple.Create(1L,2L),Tuple.Create(1L,3L)}).Count==0,"RISER ambiguous split never unioned");
        check(RiserContinuityPolicy.UniqueContinuations(new[]{Tuple.Create(1L,3L),Tuple.Create(2L,3L)}).Count==0,"RISER ambiguous merge never unioned");
        check(RiserContinuityPolicy.UniqueContinuations(new Tuple<long,long>[0]).Count==0,"RISER disconnected geometry cannot imply continuity");
    }
}
