using VKiPT.Utilities;
using VKiPT.Utilities.Documentation;
int failures=0,passed=0;
void Check(string name,bool ok)
{
    Console.WriteLine((ok?"PASS ":"FAIL ")+name);
    if(ok)passed++;else failures++;
}
foreach(bool multi in new[]{false,true})
foreach(bool repeat in new[]{false,true})
    Check($"fresh placement multi={multi}, repeat={repeat}",SheetPlacementPolicy.CanPlace(false,multi,repeat));
Check("existing schedule or legend skipped by default",!SheetPlacementPolicy.CanPlace(true,true,false));
Check("explicit repeat permits schedule or legend",SheetPlacementPolicy.CanPlace(true,true,true));
Check("existing ordinary view skipped by default",!SheetPlacementPolicy.CanPlace(true,false,false));
Check("explicit repeat never bypasses ordinary view restriction",!SheetPlacementPolicy.CanPlace(true,false,true));
Check("all rejected counted",SheetPlacementPolicy.Complete(4,0,4));
Check("mixed success, existing and rejected counted",SheetPlacementPolicy.Complete(4,1,3));
Check("tail missing rejected",!SheetPlacementPolicy.Complete(4,1,2));
Check("double count rejected",!SheetPlacementPolicy.Complete(4,4,1));
Check("negative count rejected",!SheetPlacementPolicy.Complete(4,5,-1));
Check("overflow rejected",!SheetPlacementPolicy.Complete(1,int.MaxValue,int.MaxValue-1));
Check("empty text equals unset",SheetPlacementPolicy.SameText(null,""));
Check("exact text readback",SheetPlacementPolicy.SameText("Группа А","Группа А"));
Check("case changes cannot pass readback",!SheetPlacementPolicy.SameText("Группа А","группа А"));
Check("truncation cannot pass readback",!SheetPlacementPolicy.SameText("Группа","Группа А"));
var selected=new[]{("a","A"),("b","B")};
Check("scope insensitive to selection ordering",SheetPlacementPolicy.SameScope(selected,selected.Reverse()));
Check("removed selected view rejected",!SheetPlacementPolicy.SameScope(selected,new[]{("a","A")}));
Check("added selected view rejected",!SheetPlacementPolicy.SameScope(selected,selected.Append(("c","C"))));
Check("same name but different view id rejected",!SheetPlacementPolicy.SameScope(selected,new[]{("a","A"),("c","B")}));
Check("renamed view rejected",!SheetPlacementPolicy.SameScope(selected,new[]{("a","a"),("b","B")}));
Check("duplicate input rejected",!SheetPlacementPolicy.SameScope(new[]{("a","A"),("a","A")},new[]{("a","A"),("a","A")}));
Check("valid rename swap preserved",ViewNamingRules.Validate(new[]{("a","B"),("b","A")},selected).Count==0);
Check("rename collision with unselected view blocked",ViewNamingRules.Validate(new[]{("a","B")},selected).Count==1);
Check("rename duplicate proposals blocked",ViewNamingRules.Validate(new[]{("a","C"),("b","C")},selected).Count==2);
var facts=new ViewNameFacts{Id="f",Name="Вид Этаж 2",Type="План",ModelLevel="Этаж 2",Elevation="+3.000",Sheet="A1",Scale="1-50",AssignmentEvidence="",ContentLimited=false};
Check("naming proposal remains based on existing fields",ViewNamingRules.Propose(facts,0,"{type}_{floor}_{sheet}","","","",1).Name=="План_Этаж 2_A1");
var draft=new ViewNameDraft{Source=facts.Name,Manual="Ручное имя"};
Check("manual rename remains exact",draft.Source==facts.Name&&draft.Result("Авто")=="Ручное имя");
Check("exact postcommit placement IDs insensitive to order",SheetPlacementPolicy.ExactInstances(new long[]{10,20},new long[]{20,10}));
Check("unexpected viewport rejected",!SheetPlacementPolicy.ExactInstances(new long[]{10},new long[]{10,20}));
Check("missing schedule rejected",!SheetPlacementPolicy.ExactInstances(new long[]{10,20},new long[]{10}));
Check("substituted instance rejected",!SheetPlacementPolicy.ExactInstances(new long[]{10,20},new long[]{10,30}));
Check("duplicate instances rejected",!SheetPlacementPolicy.ExactInstances(new long[]{10,10},new long[]{10,10}));
var originalArea=new SheetRect(0,0,100,100);
var actual=new SheetRect(10,10,90,90);
Check("valid postcommit bounds",new SheetPacking(originalArea,5,0.1).Accepts(actual));
Check("changed titleblock area rejected",!new SheetPacking(new SheetRect(0,0,80,100),5,0.1).Accepts(actual));
var postcommit=new SheetPacking(originalArea,5,0.1);
postcommit.Add(new SheetRect(0,0,30,30));
Check("postcommit changed gap rejected",!postcommit.Accepts(new SheetRect(34,0,64,30)));
Check("postcommit required gap accepted",postcommit.Accepts(new SheetRect(35,0,65,30)));
SheetNamingTests.Run(Check);
Console.WriteLine($"{passed} passed, {failures} failed.");
return failures==0?0:1;
