using System;
using System.Linq;
using VKiPT.Utilities;

internal static class SheetNamingTests
{
    internal static void Run(Action<string,bool> check)
    {
        char z=SheetNamingRules.Invisible;
        var f=new SheetNameFacts{Id="a",Name="План_квартир",Number="01"+z,Kit="ВК",Revision="2",KitError="",RevisionError=""};
        string name=SheetNamingRules.Name(f,"[Комплект]_[Изм]_[Номер листа]_[Имя листа]","07"+z,out var err);
        check("sheet mask uses actual kit, revision, visible proposed number and old name",name=="ВК_2_07_План_квартир"&&err=="");
        check("default sheet mask retains exact existing name",SheetNamingRules.Name(f,SheetNamingRules.DefaultMask,"09",out err)==f.Name&&err=="");
        f.Revision="";check("unspecified revision optional, no doubled underscores",SheetNamingRules.Name(f,"[Комплект]_[Изм]_[Номер листа]","07",out err)=="ВК_07"&&err=="");
        f.KitError="Комплект неоднозначен";SheetNamingRules.Name(f,"[Комплект]_[Имя листа]","07",out err);check("ambiguous kit blocks required mask",err==f.KitError);
        check("unused missing kit does not block rename",SheetNamingRules.Name(f,"[Имя листа]","07",out err)==f.Name&&err=="");
        SheetNamingRules.Name(f,"[Неизвестно]","07",out err);check("unknown sheet token blocks apply",err.Length>0);
        check("insert Russian sheet token at caret",SheetNamingRules.Insert("А_Х_Б",2,1,"Номер листа",out int caret)=="А_[Номер листа]_Б"&&caret=="А_[Номер листа]".Length);
        check("sequential prefix, start, step, digits",SheetNamingRules.Sequence("ВК-",7,2,3,3).SequenceEqual(new[]{"ВК-007","ВК-009","ВК-011"}));
        try{SheetNamingRules.Sequence("",int.MaxValue,2,1,2);check("sequence overflow rejected",false);}catch(ArgumentException){check("sequence overflow rejected",true);}
        var all=new[]{("a","01"),("b","02"),("c","03"),("d","03"+z),("e","04")};
        SheetNumberRequest Req(string id,string source,string want)=>new SheetNumberRequest{Id=id,Original=source,Wanted=want};
        var swap=SheetNamingRules.PlanNumbers(new[]{Req("a","01","02"),Req("b","02","01")},all);
        check("swap exact numbers without invisible characters",swap["a"].Exact=="02"&&swap["b"].Exact=="01");
        var plans=SheetNamingRules.PlanNumbers(new[]{Req("a","01","03"),Req("b","02","03")},all);
        check("existing base and suffix reserved, deterministic further suffix",plans["a"].Exact=="03"+new string(z,2)&&plans["b"].Exact=="03"+new string(z,3)&&plans["a"].Error==""&&plans["b"].Error=="");
        check("same visible values still unique exact strings",plans["a"].Exact!=plans["b"].Exact&&SheetNamingRules.Visible(plans["a"].Exact)=="03"&&SheetNamingRules.Visible(plans["b"].Exact)=="03");
        var unchanged=SheetNamingRules.PlanNumbers(new[]{Req("d","03"+z,"03"),Req("a","01","03")},all);
        check("name-only preserves exact old suffix and reserves unselected sheets",unchanged["d"].Exact=="03"+z&&unchanged["a"].Suffix==2);
        var moving=SheetNamingRules.PlanNumbers(new[]{Req("c","03","04"),Req("a","01","03")},all);
        check("released base reused and unselected number preserved",moving["c"].Suffix==1&&moving["a"].Exact=="03");
        var duplicate=SheetNamingRules.PlanNumbers(new[]{Req("a","01","N"),Req("b","02","n")},all);
        check("case-insensitive competing visible bases treated conservatively",duplicate["a"].Exact=="N"&&duplicate["b"].Exact=="n"+z);
        var invalid=SheetNamingRules.PlanNumbers(new[]{Req("a","01",""),Req("b","02","01")},all);
        check("invalid number blocks batch without releasing its source",invalid["a"].Error.Length>0&&invalid["b"].Suffix==1);
        check("typed invisible format characters and prohibited symbols denied",SheetNamingRules.NumberError("01"+z).Length>0&&SheetNamingRules.NumberError("01?").Length>0&&SheetNamingRules.NumberError("01\u2060").Length>0);
        var dense=Enumerable.Range(0,SheetNamingRules.MaxSuffix+1).Select(i=>("r"+i,"A"+new string(z,i))).Append(("a","01"));
        check("bounded suffix exhaustion refuses number",SheetNamingRules.PlanNumbers(new[]{Req("a","01","A")},dense)["a"].Error.Length>0);
        var longBase=new string('A',SheetNamingRules.MaxLength);
        check("no invisible suffix beyond name limit",SheetNamingRules.PlanNumbers(new[]{Req("a","01",longBase)},new[]{("a","01"),("x",longBase)})["a"].Error.Length>0);
        try{SheetNamingRules.PlanNumbers(new[]{Req("a","old","03")},all);check("stale source rejected",false);}catch(InvalidOperationException){check("stale source rejected",true);}
        try{SheetNamingRules.PlanNumbers(new[]{Req("a","01","03"),Req("a","01","04")},all);check("duplicated request identity rejected",false);}catch(InvalidOperationException){check("duplicated request identity rejected",true);}
        var g=new SheetNameFacts{Id=f.Id,Name=f.Name,Number=f.Number,Kit=f.Kit,Revision=f.Revision,KitError=f.KitError,RevisionError=f.RevisionError};
        check("exact sheet scope unchanged",SheetNamingRules.SameScope(new[]{f},new[]{g}));g.Number="01";
        check("hidden suffix removal considered stale scope",!SheetNamingRules.SameScope(new[]{f},new[]{g}));g.Number=f.Number;g.Revision="3";
        check("changed sheet revision considered stale scope",!SheetNamingRules.SameScope(new[]{f},new[]{g}));
    }
}
