using VKiPT.Utilities;
using VKiPT.Utilities.Network;

void Pass(bool ok,string text){if(!ok)throw new InvalidOperationException(text);Console.WriteLine("PASS: "+text);}
RiserParentPolicy.Candidate<long> P(long id,double distance,double z)=>new(id,z,distance);
var unique=RiserParentPolicy.Best(new[]{P(1,1,6),P(2,2,1)});
Pass(unique.Count==1&&unique[0].Parent==1,"unique shortest parent preserved");
var lower=RiserParentPolicy.Best(new[]{P(1,2,6),P(2,2,1)});
Pass(lower.Count==1&&lower[0].Parent==2,"equal paths retain lower-connection rank");
var ambiguous=RiserParentPolicy.Best(new[]{P(1,2,1),P(2,2,1)});
Pass(ambiguous.Count==2&&RiserParentPolicy.Best(new[]{P(2,2,1),P(1,2,1)}).Count==2,"distinct equally ranked parents never acquire arbitrary owner");
Pass(RiserParentPolicy.Best(new[]{P(1,2,1),P(1,2,1)}).Count==1,"duplicate physical observations from same parent are not ambiguity");
Pass(RiserParentPolicy.Best(new[]{P(1,double.NaN,1),P(2,2,double.PositiveInfinity)}).Count==0,"invalid candidate geometry cannot establish parent");
var near=RiserParentPolicy.Best(new[]{P(1,1,6),P(2,1+0.0000005,1)});
Pass(near.Count==1&&near[0].Parent==2,"existing near-equal path tolerance preserves lower connection preference");
Pass(RiserContinuityPolicy.LowestAnchor(new[]{new RiserNumberAnchor(1,0,""),new RiserNumberAnchor(2,3,"4"),new RiserNumberAnchor(3,9,"8")}).Id==2,"existing lower numbered anchor preserved across levels");
Pass(RiserContinuityPolicy.UniqueContinuations(new[]{Tuple.Create(1L,2L),Tuple.Create(1L,3L)}).Count==0,"ambiguous same-axis split cannot imply continuity");
Pass(RiserContinuityPolicy.UniqueContinuations(new[]{Tuple.Create(1L,3L),Tuple.Create(2L,3L)}).Count==0,"ambiguous same-axis merge cannot imply continuity");
Pass(RiserContinuityPolicy.AssignNumbers(new[]{new RiserNumberRequest(1,null,0)},new[]{4,8},1,true)[1]==9,"all reserved ambiguous old numbers remain unavailable to new risers");
NetworkNode N(long id,params long[] links){var n=new NetworkNode{Id=id,Ports=2};foreach(var peer in links)n.Links.Add(peer);return n;}
var snapshot=new NetworkSnapshot();var a=N(1,2);var b=N(2,3);var c=N(3,2);snapshot.Nodes.AddRange(new[]{a,b,c});
NetworkGraph.Assign(snapshot);
Pass(snapshot.Groups==1&&snapshot.Edges==2&&!snapshot.Incomplete&&snapshot.Provisional,"one-sided connections keep historical grouping but are explicitly provisional");
Pass(snapshot.OneSidedPairs.SequenceEqual(new[]{Tuple.Create(1L,2L)})&&a.OneSided==1&&b.OneSided==1&&a.Observation&&b.Observation,"directed evidence and both endpoint observations retained");
NetworkGraph.Assign(snapshot);Pass(snapshot.OneSidedPairs.Count==1&&a.OneSided==1&&b.OneSided==1,"repeat graph analysis clears prior one-sided evidence");
b.Links.Add(1);NetworkGraph.Assign(snapshot);Pass(!snapshot.Provisional&&snapshot.OneSidedPairs.Count==0&&a.OneSided==0&&b.OneSided==0,"reciprocal confirmation clears provisional status");
a.Boundary=1;a.Open=1;NetworkGraph.Assign(snapshot);Pass(!snapshot.Provisional&&a.Observation,"boundary and open ends remain observations, not proof of failure");
