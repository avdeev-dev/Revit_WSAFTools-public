using System;
using System.Collections.Generic;
using System.Linq;
using VKiPT.Utilities;

internal static class VisibilityOperationIndexTests
{
    static void CheckShared(Action<bool,string> check)
    {
        var r=new[]{new[]{10,20,20},new[]{30},new[]{40,50},new[]{10,50}};
        var ids=new[]{10,20,30,40,50,60};
        int old=0,newReads=0;
        var previous=new HashSet<int>(ids.Where(id=>r.Any(list=>{old++;return list.Contains(id);})));
        var indexed=VisibilityOperationIndex.SharedReferences(ids,r.Select(list=>(Func<IEnumerable<int>>)(()=>{newReads++;return list;})));
        check(indexed.SetEquals(previous)&&newReads==r.Length&&newReads<old,"visibility shared filter scan equivalent, each other view read once");
        var unreadable=VisibilityOperationIndex.SharedReferences(ids,new Func<IEnumerable<int>>[]{()=>new[]{10},()=>throw new InvalidOperationException("view unreadable")});
        check(unreadable.SetEquals(ids),"visibility unreadable reference list fails closed for all definitions");
        IEnumerable<Func<IEnumerable<int>>> BrokenViews()
        {
            yield return ()=>new[]{10};
            throw new InvalidOperationException("view enumeration failed");
        }
        check(VisibilityOperationIndex.SharedReferences(ids,BrokenViews()).SetEquals(ids),"visibility failed lazy view enumeration retains all definitions");
        check(VisibilityOperationIndex.ExactDeletion(new[]{10,20},new[]{20,10}),"visibility only exact deletion set accepted");
        check(!VisibilityOperationIndex.ExactDeletion(new[]{10,20},new[]{10,20,30}),"visibility cascade deletion rejected");
        check(!VisibilityOperationIndex.ExactDeletion(new[]{10,20},new[]{10}),"visibility missing deletion rejected");
        newReads=0;
        var all=VisibilityOperationIndex.SharedReferences(new[]{10,20},r.Select(list=>(Func<IEnumerable<int>>)(()=>{newReads++;return list;})));
        check(all.SetEquals(new[]{10,20})&&newReads==1,"visibility shared filter scan stops when all found");
        var none=VisibilityOperationIndex.SharedReferences(Array.Empty<int>(),new Func<IEnumerable<int>>[]{()=>throw new Exception("must not read")});
        check(none.Count==0,"visibility no owned filters skips reference scan");
    }

    static void CheckMemo(Action<bool,string> check)
    {
        var source=new VisibilityOperationMemo<int,string[]>();
        var systems=new VisibilityOperationMemo<int,string[]>();
        var types=new VisibilityOperationMemo<int,string[]>();
        int sourceReads=0,systemReads=0,typeReads=0;
        int[] hosts=Enumerable.Range(0,6000).Select(x=>x%1000).ToArray();
        string[] Source(int h)=>source.Get(h,()=>{
            sourceReads++;
            return systems.Get(h%24,()=>{
                systemReads++;
                return types.Get(h%4,()=>{typeReads++;return new[]{"Система-"+(h%4)};});
            });
        });
        var names=hosts.SelectMany(Source).ToArray();
        check(names.SequenceEqual(hosts.Select(h=>"Система-"+(h%4)))&&sourceReads==1000&&systemReads==24&&typeReads==4,
            "visibility simulated 6000 host/insulation memberships preserve labels; reads bounded by distinct host/system/type IDs");
        var next=new VisibilityOperationMemo<int,string[]>();
        check(next.Get(3,()=>new[]{"Новая"})[0]=="Новая","visibility new API scan does not reuse changed model facts");
        var result=new VisibilityOperationMemo<int,string>();int calls=0;
        for(int i=0;i<5;i++)result.Get(2,()=>{calls++;return null;});
        check(calls==1,"visibility successful absent linked view lookup is memoized within operation");
        try{result.Get(3,()=>throw new InvalidOperationException());}catch(InvalidOperationException){}
        check(result.Get(3,()=>"fresh")=="fresh","visibility failed read is never retained");
        var docs=new VisibilityOperationMemo<(object doc,int id),string>();var doc1=new object();var doc2=new object();
        check(docs.Get((doc1,10),()=>"A")!=docs.Get((doc2,10),()=>"B"),"visibility identical linked IDs in distinct documents never alias");
    }

    static void CheckLinkedView(Action<bool,string> check)
    {
        string[] items={"no level","closest upper","closest lower","duplicate exact first","duplicate exact second"};
        var levels=new Dictionary<string,VisibilityLinkedLevel>{
            [items[1]]=new VisibilityLinkedLevel{Name="upper",Elevation=15},[items[2]]=new VisibilityLinkedLevel{Name="lower",Elevation=5},
            [items[3]]=new VisibilityLinkedLevel{Name="target",Elevation=100},[items[4]]=new VisibilityLinkedLevel{Name="target",Elevation=10}};
        VisibilityLinkedLevel Level(string s)=>levels.TryGetValue(s,out var l)?l:null;
        check(VisibilityOperationIndex.ChooseLinkedView(items,"target",10,Level)==items[3],"linked view exact name overrides closeness; first exact duplicate wins");
        check(VisibilityOperationIndex.ChooseLinkedView(items.Take(3).ToArray(),"absent",10,Level)==items[1],"linked view nearest elevation preserves first tie");
        check(VisibilityOperationIndex.ChooseLinkedView(items,null,null,_=>throw new Exception())==items[0],"linked view without host level keeps first candidate without level calls");
        check(VisibilityOperationIndex.ChooseLinkedView(items,"absent",10,_=>null)==items[0],"linked view no valid candidate levels keeps first candidate");
        check(VisibilityOperationIndex.ChooseLinkedView(Array.Empty<string>(),"target",10,Level)==null,"linked view empty candidate set returns null");
        var rng=new Random(396);bool equal=true;
        for(int n=0;n<200;n++)
        {
            var candidates=Enumerable.Range(0,35).Select(i=>i.ToString()).ToArray();
            var facts=candidates.ToDictionary(k=>k,k=>rng.Next(3)==0?null:new VisibilityLinkedLevel{Name="L"+rng.Next(9),Elevation=rng.Next(80)});
            string host="L"+rng.Next(10);double z=rng.Next(80);
            var expected=candidates.FirstOrDefault(c=>facts[c]!=null&&facts[c].Name==host)??candidates.Where(c=>facts[c]!=null).OrderBy(c=>Math.Abs(facts[c].Elevation-z)).FirstOrDefault()??candidates[0];
            equal &= VisibilityOperationIndex.ChooseLinkedView(candidates,host,z,c=>facts[c])==expected;
        }
        check(equal,"linked view choice matches original LINQ preference on 200 randomized fixtures");
        var instances=Enumerable.Range(0,1200).ToArray();var kinds=Enumerable.Range(0,400).ToArray();int old=0,reads=0;
        var prior=kinds.ToDictionary(k=>k,k=>instances.Where(i=>{old++;return i%400==k;}).ToArray());
        var grouped=instances.ToLookup(i=>{reads++;return i%400;});
        check(kinds.All(k=>prior[k].SequenceEqual(grouped[k]))&&reads==1200&&old==480000,"linked type/instance index preserves order and reduces simulated GetTypeId calls 480000 to 1200");
    }
    internal static void Run(Action<bool,string> check){CheckShared(check);CheckMemo(check);CheckLinkedView(check);}
}
