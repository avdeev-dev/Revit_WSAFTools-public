using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using W=System.Windows;
using C=System.Windows.Controls;
using TaskDialog=Autodesk.Revit.UI.TaskDialog;

namespace VKiPT.Utilities
{
    [Transaction(TransactionMode.ReadOnly)]
    public class QatSettingsCommand:IExternalCommand
    {
        const string Tab = "ВКиПТ Утилиты";
        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "qat_functions.txt");

        /// <summary>Служебные пункты и кнопки-списки (сами по себе ничего не выполняют).</summary>
        static bool Skip(RibbonItem it) =>
            !Permissions.ButtonAllowed(it.Name) || it is PulldownButton || it is Autodesk.Revit.UI.ComboBox || it.Name.StartsWith("VKiPT_TaskSlot") || it.Name.StartsWith("VKiPT_ExpFolder");

        static string Caption(RibbonItem it)
        {
            string t = (it.ItemText ?? "").Replace("\r", "").Replace("\n", " ").Trim();
            return t.Length > 0 ? t : it.Name;
        }


        public Result Execute(ExternalCommandData data,ref string message,ElementSet elements)
        {
            try
            {
                var snapshot=new SettingsSnapshot(FilePath);
                var current=new HashSet<string>(snapshot.Lines(),StringComparer.OrdinalIgnoreCase);
                var d=new FluentDialog(data.Application.MainWindowHandle,"Панель быстрого доступа — "+VersionInfo.Full,620,690,440,420);
                var root=new C.DockPanel{LastChildFill=true};
                var top=new C.StackPanel();
                top.Children.Add(d.Text("Отмеченные функции появятся на панели быстрого доступа Revit со своими значками. Порядок соответствует списку.",13,d.Muted));
                var search=d.Edit("",200);search.ToolTip="Поиск по названию функции или раздела";
                top.Children.Add(d.Text("Поиск",12,d.Muted));top.Children.Add(search);
                var actions=new C.WrapPanel();var clear=d.MakeButton("Снять все");actions.Children.Add(clear);
                var count=d.Text("",12,d.Muted);actions.Children.Add(count);top.Children.Add(actions);
                var topScroll=d.ScrollSection(top,root,0.42);C.DockPanel.SetDock(topScroll,C.Dock.Top);root.Children.Add(topScroll);
                var panel=new C.StackPanel();root.Children.Add(d.Scroll(panel));
                var groups=new List<Group>();bool busy=false;
                void Count()=>count.Text="Выбрано: "+groups.Sum(g=>g.Rows.Count(r=>r.Box.IsChecked==true));
                void Sync(Group g){g.All.IsChecked=g.Rows.Count>0&&g.Rows.All(r=>r.Box.IsChecked==true);}
                foreach(var p in data.Application.GetRibbonPanels(Tab))
                {
                    var g=new Group{Name=p.Name,Body=new C.StackPanel()};
                    var card=new C.StackPanel();g.Card=d.Panel(card);
                    var head=new C.DockPanel();var toggle=d.MakeButton("Развернуть");
                    C.DockPanel.SetDock(toggle,C.Dock.Right);head.Children.Add(toggle);
                    g.All=d.Check("",false);g.All.Content=d.Text(g.Name,14);head.Children.Add(g.All);card.Children.Add(head);
                    foreach(var it in p.GetItems())
                    {
                        var kids=it is PulldownButton pd?pd.GetItems().Cast<RibbonItem>().ToList():new List<RibbonItem>{it};
                        foreach(var k in kids)
                        {
                            if(Skip(k))continue;
                            string caption=it is PulldownButton&&!(it is SplitButton)?Caption(it)+" → "+Caption(k):Caption(k);
                            var cb=d.Check("",current.Contains(k.Name));cb.Content=d.Text(caption);cb.ToolTip=caption;
                            cb.Margin=new W.Thickness(22,3,3,3);g.Body.Children.Add(cb);
                            g.Rows.Add(new Row{Id=k.Name,Caption=caption,Box=cb});
                            void Changed(){if(busy)return;busy=true;try{Sync(g);}finally{busy=false;}Count();}
                            cb.Checked+=(o,e)=>Changed();cb.Unchecked+=(o,e)=>Changed();
                        }
                    }
                    if(g.Rows.Count==0)continue;
                    busy=true;Sync(g);busy=false;
                    void SetGroup(bool on)
                    {
                        if(busy)return;busy=true;
                        try{foreach(var r in g.Rows)r.Box.IsChecked=on;}finally{busy=false;}Count();
                    }
                    g.All.Checked+=(o,e)=>SetGroup(true);g.All.Unchecked+=(o,e)=>SetGroup(false);
                    g.Body.Visibility=g.Rows.Any(r=>r.Box.IsChecked==true)?W.Visibility.Visible:W.Visibility.Collapsed;
                    toggle.Content=g.Body.Visibility==W.Visibility.Visible?"Свернуть":"Развернуть";
                    toggle.Click+=(o,e)=>{bool open=g.Body.Visibility!=W.Visibility.Visible;g.Body.Visibility=open?W.Visibility.Visible:W.Visibility.Collapsed;toggle.Content=open?"Свернуть":"Развернуть";};
                    g.Toggle=toggle;card.Children.Add(g.Body);groups.Add(g);panel.Children.Add(g.Card);
                }
                clear.Click+=(o,e)=>{
                    busy=true;try{foreach(var g in groups){foreach(var r in g.Rows)r.Box.IsChecked=false;Sync(g);}}finally{busy=false;}Count();
                };
                search.TextChanged+=(o,e)=>{
                    string value=search.Text.Trim();
                    foreach(var g in groups)
                    {
                        bool groupMatch=g.Name.IndexOf(value,StringComparison.CurrentCultureIgnoreCase)>=0;
                        foreach(var r in g.Rows)r.Box.Visibility=groupMatch||r.Caption.IndexOf(value,StringComparison.CurrentCultureIgnoreCase)>=0?W.Visibility.Visible:W.Visibility.Collapsed;
                        bool any=g.Rows.Any(r=>r.Box.Visibility==W.Visibility.Visible);
                        g.Card.Visibility=any?W.Visibility.Visible:W.Visibility.Collapsed;
                        if(value.Length>0&&any){g.Body.Visibility=W.Visibility.Visible;g.Toggle.Content="Свернуть";}
                    }
                };
                Count();d.SetBody(root);d.SetActions("Применить",()=>true);
                if(d.ShowDialog()!=true)return Result.Cancelled;
                var chosen=groups.SelectMany(g=>g.Rows).Where(r=>r.Box.IsChecked==true).Select(r=>r.Id).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                LocalSettingsFiles.Save(new[]{new SettingsWrite(snapshot,chosen)});
                try
                {
                    if(AppDomain.CurrentDomain.GetData("VKiPT.QatFunctions") is Action<string[]> apply)apply(chosen.ToArray());
                    else TaskDialog.Show("Панель быстрого доступа","Выбор сохранён — кнопки появятся после перезапуска Revit.");
                }
                catch(Exception ex){TaskDialog.Show("Панель быстрого доступа","Выбор сохранён, но применить его в текущем сеансе не удалось. "+ex.Message);}
                return Result.Succeeded;
            }
            catch(Exception ex){message=ex.Message;TaskDialog.Show("Панель быстрого доступа — ошибка",ex.ToString());return Result.Failed;}
        }
        sealed class Row{internal string Id,Caption;internal C.CheckBox Box;}
        sealed class Group
        {
            internal string Name;internal C.Border Card;internal C.StackPanel Body;
            internal C.CheckBox All;internal C.Button Toggle;
            internal List<Row> Rows=new List<Row>();
        }
    }
}
