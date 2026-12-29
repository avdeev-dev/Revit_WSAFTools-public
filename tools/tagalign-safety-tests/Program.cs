using System;
using VKiPT.Utilities;
using P=VKiPT.Utilities.TagAlignOwnershipPolicy;

internal static class Program
{
    static int n;
    static void Check(bool ok,string name)
    {
        if(!ok)throw new Exception(name);
        n++;
        Console.WriteLine("PASS "+name);
    }
    static string[] A(params string[] values)=>values;
    static void Main()
    {
        Check(P.ExactOrder(A("a","b"),A("a","b")),"exact original roster");
        Check(!P.ExactOrder(A("a","b"),A("b","a")),"swapped order");
        Check(!P.ExactOrder(A("a","b","c"),A("a","b")),"deleted final tag");
        Check(!P.ExactOrder(A("a","b"),A("a","c")),"foreign replacement");
        Check(!P.ExactOrder(A("a","b"),A("a","b","c")),"copied member");
        Check(!P.ExactOrder(A("a","a"),A("a","a")),"duplicate member");
        Check(!P.ExactOrder(A("a",""),A("a","")),"malformed member");
        Check(!P.ExactOrder(A("a"),A("a")),"single tag");
        Check(P.FullSelection(A("a","b"),A("a","b","c")),"whole group in larger selection");
        Check(!P.FullSelection(A("a","b"),A("a")),"partial group");
        Check(P.FullSelection(A("a","b"),A()),"no-selection mode");
        Check(P.Exact(A("1","2"),A("2","1"),1),"delete exact set unordered");
        Check(!P.Exact(A("1","2"),A("1","2","3"),1),"cascade deletion");
        Check(!P.Exact(A("1","2"),A("1"),1),"missing deletion");
        Check(!P.Exact(A("1","2"),A("1","1"),1),"duplicate delete");
        Check(P.Exact(A(),A(),0),"valid no-line mode");
        Check(P.OwnLine("doc/view","g","uid","shape","doc/view","g","uid","shape"),"exact line owned");
        Check(!P.OwnLine("doc/view","g","uid","shape","other/view","g","uid","shape"),"other model");
        Check(!P.OwnLine("doc/view","g","uid","shape","doc/other","g","uid","shape"),"other view");
        Check(!P.OwnLine("doc/view","g","uid","shape","doc/view","foreign","uid","shape"),"other group");
        Check(!P.OwnLine("doc/view","g","uid","shape","doc/view","g","replacement","shape"),"copied line");
        Check(!P.OwnLine("doc/view","g","uid","shape","doc/view","g","uid","modified"),"manual line edit");
        Check(!P.OwnLine("doc/view","g","uid","shape","","","",""),"legacy unproved");
        Check(P.CanAlignIndividually(true,true,true,false,2),"old group sample only");
        Check(P.CanAlignIndividually(false,false,true,false,2),"no requested modification");
        Check(P.CanAlignIndividually(false,true,false,false,0),"fresh independent tag");
        Check(!P.CanAlignIndividually(false,true,true,false,0),"legacy unknown lines blocked");
        Check(!P.CanAlignIndividually(false,true,true,true,1),"owned detail lines blocked");
        Check(P.CanAlignIndividually(false,true,true,true,0),"proven line-free group allowed");
        Console.WriteLine($"{n} TagAlign ownership tests passed");
    }
}
