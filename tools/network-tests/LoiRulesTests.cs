using System;
using System.Linq;
using VKiPT.Utilities;

internal static class LoiRulesTests
{
    internal static void Run(Action<bool,string> check)
    {
        check(LoiRules.LowerEndIndex(-4,8)==0&&LoiRules.LowerEndIndex(8,-4)==1&&LoiRules.LowerEndIndex(0,0)==0,
            "floor uses lower endpoint, including reversed curve and negative elevation");
        check(LoiRules.FloorName("АР_1 и 2_+19,450_Этаж 6")=="Этаж 6","LOI floor strips marks and model prefix");
        check(LoiRules.FloorName("АР_+3,900_Этаж 1 (Антресоль)")=="Этаж 1 (Антресоль)"&&
              LoiRules.FloorName("АР_-6,000_Этаж П2 (Техпространство)")=="Этаж П2 (Техпространство)"&&
              LoiRules.FloorName("-3.000 Этаж П1")=="Этаж П1","LOI floors preserve basement and special level suffix");
        check(LoiRules.FloorName("АР_+23,400_Кровля")=="Кровля"&&LoiRules.FloorName("Низ перекрытия +10.2")==null,
            "LOI roof recognized; non-floor auxiliary levels excluded");
        var floors=new[]{(-12.0,"Этаж П1"),(0.0,"Этаж 1"),(8.0,"Этаж 1 (Антресоль)"),(12.0,"Этаж 2"),(24.0,"Кровля")};
        check(LoiRules.FloorAt(10,floors,.001)=="Этаж 1 (Антресоль)"&&LoiRules.FloorAt(-2,floors,.001)=="Этаж П1"&&
            LoiRules.FloorAt(11.9999,floors,.001)=="Этаж 2"&&LoiRules.FloorAt(25,floors,.001)=="Кровля"&&LoiRules.FloorAt(-13,floors,.001)==null,
            "LOI floor based on actual Z and lower recognized level");
        check(LoiRules.FloorAt(10,new[]{(0.0,"Этаж 1"),(0.0,"Этаж П1")},.001)==null,
            "LOI ambiguous coincident floor not guessed");
        var systems=LoiRules.SystemChoices("В1, Т3; Т4, В1");
        check(systems.SequenceEqual(new[]{"В1","Т3","Т4"}),"LOI multi-system choices split and deduplicate");
        check(LoiRules.Remembered("В1, Т3","В1, Т3","Т3",systems)&&
            !LoiRules.Remembered("В1, Т4","В1, Т3","Т3",systems)&&
            !LoiRules.Remembered("В1, Т3","В1, Т3","К1",systems),"LOI system choice invalidated by changed source");
        check(LoiRules.Connections(new double?[]{25,0,null})==1&&LoiRules.Connections(new double?[]{32,50,0})==2&&
            LoiRules.Connections(new double?[]{20,25,32})==3,"LOI XML last positive diameter determines connection count");
        check(LoiRules.FittingDiameter(new double?[]{25,null,0})==25&&LoiRules.FittingDiameter(new double?[]{25,50,0})==50&&
            LoiRules.FittingDiameter(new double?[]{32,100,50})==100&&LoiRules.FittingDiameter(new double?[]{0,0,null})==null,
            "LOI maximum fitting diameter and empty source");
        check(LoiRules.FittingSize("SMNX_PF_т_тройник","32x32x25",new double?[]{32,32,25})=="32x32x25"&&
            LoiRules.FittingSize("Переход","другой",new double?[]{50,25,0})=="50-25"&&
            LoiRules.FittingSize("Седелка",null,new double?[]{32,25,20})=="32-25-20"&&
            LoiRules.FittingSize("Заглушка",null,new double?[]{25,0,0})=="25"&&
            LoiRules.FittingSize("Без размера",null,new double?[]{null,null,null})==null,"LOI size XML exception, format and preserve empty");
        check(LoiRules.TryNumber("25,5 мм",out double mm)&&Math.Abs(mm-25.5)<1e-8&&!LoiRules.TryNumber("0",out _)&&!LoiRules.TryNumber("abc",out _),
            "LOI diameter text units and validation");
        check(LoiRules.ChooseForm(new[]{("1","А",0.0,true),("ПЧ","Б",0.0,true)},.001)==("ПЧ","Б"),
            "LOI overlap prefers PЧ form");
        check(LoiRules.ChooseForm(new[]{("1","А",2.0,false),("2","Б",.5,false)},.001)==("2","Б"),
            "LOI nearest true geometric distance");
        check(LoiRules.ChooseForm(new[]{("1","А",0.0,true),("2","Б",0.0,true)},.001)==null&&
            LoiRules.ChooseForm(new[]{("1","А",.5,false),("2","Б",.5001,false)},.001)==null,
            "LOI ambiguous overlap or equidistance does not guess");
    }
}
