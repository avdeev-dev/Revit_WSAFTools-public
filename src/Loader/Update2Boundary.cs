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
                case "VKiPT.Utilities.RollbackCommand":
                case "VKiPT.Utilities.UpdateSettingsCommand":
                case "VKiPT.Utilities.GitHubSettingsCommand":
                    var show=AppDomain.CurrentDomain.GetData("VKiPT.Update2.Check") as Action;
                    if(show==null){TaskDialog.Show(App.TabName,"Update 2.0 пока не готов.");return true;}
                    show();result=Result.Succeeded;return true;
                default:return false;
            }
        }
    }
}
