using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using VKiPT.Utilities;

internal static partial class Program
{
    private static void CheckSheetNamingPane(bool dark)
    {
        var d=new FluentDialog(IntPtr.Zero,"Переименование видов/листов",1100,720,680,550,FluentPaletteFactory.Make(dark));
        var submitted=false;var pane=new SheetNamingPane(d,()=>{},()=>{},(scope,plan)=>submitted=true);
        var a=new SheetNameFacts{Id="a",Number="01",Name="План первого этажа",Kit="ВК",Revision="2",KitError="",RevisionError="",Placeholder=false};
        var b=new SheetNameFacts{Id="b",Number="02",Name="Очень длинное название листа — аксонометрическая схема систем водоснабжения и канализации",Kit="ВК",Revision="",KitError="",RevisionError="",Placeholder=false};
        var original=new ViewNameFacts{Id="v",Name="1_ВК_Этаж 1",Type="План",ModelLevel="Этаж 1",Elevation="+0,000",Sheet="01",Scale="1-100",AssignmentEvidence="",ContentLimited=false};
        var originalDraft=new ViewNameDraft{Source=original.Name,Manual="Ручное имя"};
        Require(originalDraft.Source==original.Name&&originalDraft.Result(ViewNamingRules.Propose(original,0,ViewNamingRules.Defaults[0],"ВК","","",1).Name)=="Ручное имя","view naming drafts unaffected by sheet pane");
        try
        {
            d.SetBody(pane);pane.Snapshot(new[]{a,b},new[]{("a","01"),("b","02"),("unchosen","03")});pane.Enable(true,false);d.Show();Pump(d);
            var grid=Visuals<DataGrid>(pane).Single();var rows=grid.ItemsSource.Cast<SheetNamingPane.Row>().ToArray();
            Require(grid.ActualHeight>90&&grid.Columns.Count==7,"sheet grid has finite viewport and all columns");
            Require(rows.Length==2&&rows[0].AfterName==a.Name&&rows[0].AfterNumber==a.Number,"default sheet preview does not edit model");
            var edit=Visuals<TextBox>(pane).First(x=>x.Text==SheetNamingRules.DefaultMask);
            edit.Text="[Комплект]_[Изм]_[Номер листа]_[Имя листа]";
            rows[0].AfterNumber="03";rows[1].AfterNumber="03";Pump(d);
            Require(rows[0].AfterName=="ВК_2_03_План первого этажа"&&rows[0].Note.Contains("невидимый символ ×1")&&rows[1].Note.Contains("невидимый символ ×2"),"sheet preview updates names and discloses duplicate visible numbers");
            rows[1].Included=false;rows[0].AfterNumber="02";Pump(d);
            Require(rows[0].Note.Contains("невидимый символ ×1")&&rows[1].Note=="Пропущено","unchecked sheet reserves original number");
            rows[0].AfterNumber="";Pump(d);
            var apply=Visuals<Button>(pane).Single(x=>Equals(x.Content,"Применить к листам"));
            Require(!apply.IsEnabled,"invalid proposed number disables apply");
            rows[0].AfterNumber="04";Pump(d);Require(apply.IsEnabled,"valid preview enables apply");
            d.Width=680;d.Height=550;Pump(d);Require(grid.ActualHeight>55&&grid.ActualWidth>0,"narrow sheet grid remains visible");
            var bottom=Visuals<ScrollViewer>(pane).FirstOrDefault(s=>s.Content is Border);
            Require(bottom!=null&&bottom.ActualHeight>0&&bottom.ActualHeight<=pane.ActualHeight*0.54+2,"sheet controls retain bounded scroll viewport");
            Require(!submitted,"view-only smoke never mutates model");
            Console.WriteLine("PASS "+Theme(dark)+" — actual sheet pane, mask, editable numbers, duplicate preview, disabled invalid apply and narrow scroll");
        }
        finally{d.Close();}
    }
}
