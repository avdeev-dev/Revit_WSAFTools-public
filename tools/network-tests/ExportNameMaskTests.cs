using System;
using VKiPT.Utilities;

internal static class ExportNameMaskTests
{
    internal static void Run(Action<bool,string> check)
    {
        const string old="{view}_{project}_{scale}_{date}_{time}";
        const string russian="{имя вида}_{модель}_{масштаб}_{дата}_{время}";
        var now=new DateTime(2026,12,30,10,12,37);
        string Render(string mask,string view="План",string project="ВК",int scale=100)=>ExportNameMask.Expand(mask,view,project,scale,now);
        check(ExportNameMask.Display(old)==russian,"export mask all old tokens display in Russian");
        check(ExportNameMask.Storage(russian)==old,"Russian export mask saves compatible English syntax for rollback");
        check(ExportNameMask.Display(ExportNameMask.Storage(russian))==russian,"localized export mask round trips");
        check(ExportNameMask.Display(null)=="{имя вида}"&&ExportNameMask.Display("  ")=="{имя вида}","blank export mask displays default view");
        check(Render(old)=="План_ВК_1-100_2026-12-30_10-12"&&Render(russian)==Render(old),"old/new export masks expand identically");
        check(Render("ВК_{имя вида}_{scale}_{дата}")=="ВК_План_1-100_2026-12-30","mixed mask with literal prefix works");
        check(Render("{view}_{имя вида}")=="План_План","repeated aliases work");
        check(Render("")=="План"&&Render(null)=="План","default export filename preserved");
        check(Render("{scale}",scale:0)=="","view without scale preserved");
        check(ExportNameMask.Display("view_{mine}_{view}")=="view_{mine}_{имя вида}"&&Render("view_{mine}_{view}")=="view_{mine}_План","unknown placeholders and literal text retained");
        check(Render("{view}_{project}","План {project}","Модель {date}")=="План {project}_Модель {date}","placeholders in actual view/model names not expanded recursively");
        check(ExportNameMask.Storage("Имя вида") == "Имя вида","ordinary Russian literal text is not mistaken for token");
    }
}
