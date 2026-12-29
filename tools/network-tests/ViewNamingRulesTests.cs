using System;
using System.Linq;
using VKiPT.Utilities;

internal static class ViewNamingRulesTests
{
    internal static void Run(Action<bool,string> check)
    {
        ViewNameFacts F(string name,string level="",string elevation="")=>new ViewNameFacts{Id="1",Name=name,Type="План",ModelLevel=level,Elevation=elevation};
        ViewNameProposal Work(ViewNameFacts v)=>ViewNamingRules.Propose(v,0,ViewNamingRules.Defaults[0],"","","",1);
        ViewNameProposal Assignment(ViewNameFacts v)=>ViewNamingRules.Propose(v,1,ViewNamingRules.Defaults[1],"","","",1);
        check(Work(F("1_Авдеев_4_-0,700_Этаж П1","АР_4_-0,700_Этаж П1","-0,700")).Name=="1_Авдеев_План_Этаж П1_-0,700","rename Word example 1");
        check(Work(F("1_Авдеев_0_-4,150_Этаж П1 С4","АР_0_-4,150_Этаж П1","-4,150")).Name=="1_Авдеев_План_Этаж П1_-4,150 С4","rename Word example 2");
        check(Work(F("1_Авдеев_6 и 7_-0,550_Этаж П1 (Подвал)")).Name=="1_Авдеев_План_Этаж П1 (Подвал)_-0,550","preserve qualifier");
        check(Work(F("1_ВК-КР_4_-0,700_Этаж П1 копия 1")).Name=="1_ВК-КР_План_Этаж П1_-0,700 копия 1","preserve prefix and copy detail");
        check(Work(F("1_Авдеев_План_Этаж П1_-4,150 С4")).Name=="1_Авдеев_План_Этаж П1_-4,150 С4","normalized name idempotence");
        check(Work(F("1_Авдеев_Этаж 1","АР_Этаж 10","+25,000")).Note.Contains("отличается"),"distinct floor mismatch");
        check(ViewNamingRules.FloorName("АР_3_-0,700_Этаж П1 (Техпространство)(1)")=="Этаж П1 (Техпространство)","normalize level name");
        check(ViewNamingRules.FloorName("АР_Этаж 1 (Антресоль)")=="Этаж 1 (Антресоль)"&&ViewNamingRules.FloorName("АР_Кровля")=="Кровля","mezzanine and roof");
        check(Assignment(F("2_ВК-АР/АИ_Штробы_План_Этаж 2")).Name=="2_ВК-АР/АИ_Штробы_План_Этаж 2","assignment group with slash");
        var fact=F("2_ВК-КР_Этаж 1");fact.AssignmentEvidence="Отверстия в стенах";
        check(Assignment(fact).Name=="2_ВК-КР_Отверстия в стенах_План_Этаж 1","single evidence");
        fact.ContentLimited=true;
        check(ViewNamingRules.NameError(Assignment(fact).Name).Length>0,"partial evidence never silently chosen");
        fact.ContentLimited=false;fact.AssignmentEvidence="Шахты|Ниши";
        check(ViewNamingRules.NameError(Assignment(fact).Name).Length>0,"ambiguous evidence unresolved");
        check(ViewNamingRules.NameError(Assignment(F("Этаж П1")).Name).Length>0,"missing recipient unresolved");
        var example=F("1_Авдеев_Этаж П1", "АР_Этаж П1", "-0,700");
        check(Work(example).Name==ViewNamingRules.Propose(example,0,"1_{owner}_{type}_{floor}_{detail}","","","",1).Name,
            "Russian formula equals legacy formula");
        var inserted=ViewNamingRules.InsertToken("1_OLD_план",2,3,"Этаж",out int caret);
        check(inserted=="1_[Этаж]_план"&&caret==8,"insert Russian field at selection and retain caret");
        check(ViewNamingRules.Propose(example,2,"[Тип] ([Этаж])_[Лист]","","","",1).Name=="План (Этаж П1)",
            "ordinary parentheses preserved; missing optional field removed");
        check(ViewNamingRules.NameError(ViewNamingRules.Propose(F("A"),0,"[Владелец]","","","",1).Name).Length>0,
            "unresolved Russian field blocks rename");
        var d=new ViewNameDraft{Source="A",Manual="ручное"};
        check(d.Result("авто 1")=="ручное"&&d.Result("авто 2")=="ручное","manual edit retained across formula changes");
        d.Manual=null;check(d.Result("авто 3")=="авто 3","explicit reset regenerates");
        var names=new[]{("1","A"),("2","B"),("3","C")};
        check(ViewNamingRules.Validate(new[]{("1","B"),("2","A")},names).Count==0,"swap names allowed");
        check(ViewNamingRules.Validate(new[]{("1","B")},names).Count==1,"unselected view owns name");
        check(ViewNamingRules.Validate(new[]{("1","X"),("2","x")},names).Count==2,"case insensitive duplicate");
        check(ViewNamingRules.Validate(new[]{("1","{floor}")},names).Count==1,"unresolved placeholder blocked");
        check(ViewNamingRules.NameError("2_ВК-АР/АИ_Штробы")=="","slash in assignment name allowed");
        check(ViewNamingRules.NameError(" ")!=""&&ViewNamingRules.NameError("A:B")!="","invalid names blocked");
        check(ViewNamingRules.Propose(F("A"),2,"","","","",1).Name=="A","undefined standard keeps name");
    }
}
