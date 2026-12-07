using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using IWin32Window=System.Windows.Forms.IWin32Window;

namespace VKiPT.Utilities
{
    internal static class TkSettingsDialog
    {
        public static void Show(TkApp app,IWin32Window owner)
        {
            var s=app.Settings;
            var d=new FluentDialog((owner??app.Owner).Handle,"Задачи — настройки",650,470,440,360,FluentPaletteFactory.Make(TkSkin.Dark));
            var body=new StackPanel();
            body.Children.Add(d.Text("Общая папка бюро для общих задач",14));
            var path=new DockPanel();var browse=d.MakeButton("Обзор…");DockPanel.SetDock(browse,Dock.Right);path.Children.Add(browse);
            var tbF=d.Edit(s.SharedFolder,int.MaxValue);path.Children.Add(tbF);body.Children.Add(path);
            browse.Click+=(o,e)=>{
                try{using(var f=new System.Windows.Forms.FolderBrowserDialog{SelectedPath=tbF.Text})
                    if(f.ShowDialog(new WindowWrapper(new WindowInteropHelper(d).Handle))==System.Windows.Forms.DialogResult.OK)tbF.Text=f.SelectedPath;}
                catch(Exception ex){CrashLog.Write(ex,"задачи: выбор папки");}
            };
            string model=string.IsNullOrEmpty(app.Ctx.DocTitle)?"(нет открытой модели)":"«"+app.Ctx.DocTitle+"»";
            body.Children.Add(d.Text("Имя проекта для активной модели "+model,13));
            var tbP=d.Edit(app.ProjectName(),int.MaxValue);body.Children.Add(tbP);
            body.Children.Add(d.Text("Все модели с одинаковым именем проекта видят одни и те же общие задачи.",12,d.Muted));
            var cbAuto=d.Check("Напоминания работают, пока открыт Revit",s.Autostart);body.Children.Add(cbAuto);
            var cbQat=d.Check("Кнопка задач на панели быстрого доступа Revit",s.StatusBar);body.Children.Add(cbQat);
            d.SetBody(d.Panel(d.Scroll(body)));d.SetActions("Сохранить",()=>true);
            if(d.ShowDialog()!=true)return;
            s.SharedFolder=tbF.Text.Trim();s.Autostart=cbAuto.IsChecked==true;
            if((cbQat.IsChecked==true)!=s.StatusBar)app.SetStatusBar(cbQat.IsChecked==true);
            if(!string.IsNullOrEmpty(app.Ctx.DocTitle))s.Projects[app.Ctx.DocTitle]=tbP.Text.Trim();else s.LastProject=tbP.Text.Trim();
            s.Save();app.TasksChanged();
        }
    }
}
