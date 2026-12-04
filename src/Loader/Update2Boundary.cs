using System;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
namespace VKiPT.Utilities.Loader
{
    internal static class Update2Boundary
    {
        internal static bool Active=>AppDomain.CurrentDomain.GetData("VKiPT.Update2.Versioned") is bool value&&value;
        static DateTime next;
        static bool polling;
        internal static void Register()
        {
            AppDomain.CurrentDomain.SetData("VKiPT.Update2.CanHot",(Func<byte[],string,string,bool,bool>)CoreLoader.VersionedCanHot);
            AppDomain.CurrentDomain.SetData("VKiPT.Update2.Activate",(Func<byte[],string,string,bool,Action,bool>)CoreLoader.VersionedActivate);
        }
        internal static void Unregister()
        {
            AppDomain.CurrentDomain.SetData("VKiPT.Update2.CanHot",null);
            AppDomain.CurrentDomain.SetData("VKiPT.Update2.Activate",null);
        }
        internal static void OnIdle(object sender,IdlingEventArgs e)
        {
            if(!(sender is UIApplication ui)||polling||DateTime.UtcNow<next)return;
            next=DateTime.UtcNow.AddSeconds(3);polling=true;
            try{
                if(HotUpdateQueue.SafeVersionedIdle(ui))
                    (AppDomain.CurrentDomain.GetData("VKiPT.Update2.Idle") as Action)?.Invoke();
            }catch(Exception ex){System.Diagnostics.Trace.WriteLine(ex);}
            finally{polling=false;}
        }
        internal static bool Intercept(string target,out Result result)
        {
            result=Result.Cancelled;if(!Active)return false;
            switch(target){
                case "VKiPT.Utilities.UpdateCheckCommand":
                    var check=AppDomain.CurrentDomain.GetData("VKiPT.Update2.Check") as Func<string>;
                    TaskDialog.Show(App.TabName,check==null?"Update 2.0 пока не готов.":check());
                    result=Result.Succeeded;return true;
                case "VKiPT.Utilities.RollbackCommand":
                    var rollback=AppDomain.CurrentDomain.GetData("VKiPT.Update2.Rollback") as Func<string>;
                    TaskDialog.Show(App.TabName,rollback==null?"Update 2.0 пока не готов.":rollback());
                    result=Result.Succeeded;return true;
                case "VKiPT.Utilities.UpdateSettingsCommand":
                case "VKiPT.Utilities.GitHubSettingsCommand":
                    TaskDialog.Show(App.TabName,"Тестовый маршрут Update 2.0: канал Alpha. Старый установщик отключён.");
                    return true;
                default:return false;
            }
        }
    }
}
