using System;
using Autodesk.Revit.UI;
namespace VKiPT.Utilities.Loader
{
    internal static class Update2Boundary
    {
        internal static bool Active=>AppDomain.CurrentDomain.GetData("VKiPT.Update2.Versioned") is bool value&&value;
        internal static bool Intercept(string target,out Result result)
        {
            result=Result.Cancelled;if(!Active)return false;
            switch(target){
                case "VKiPT.Utilities.UpdateCheckCommand":
                    var check=AppDomain.CurrentDomain.GetData("VKiPT.Update2.Check") as Func<string>;
                    TaskDialog.Show(App.TabName,check==null?"Update 2.0 пока не готов.":check());
                    result=Result.Succeeded;return true;
                case "VKiPT.Utilities.RollbackCommand":
                case "VKiPT.Utilities.UpdateSettingsCommand":
                case "VKiPT.Utilities.GitHubSettingsCommand":
                    TaskDialog.Show(App.TabName,"Тестовый маршрут Update 2.0: полное обновление Alpha. Старый установщик отключён.");
                    return true;
                default:return false;
            }
        }
    }
}
