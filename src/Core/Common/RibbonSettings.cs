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
    public class RibbonSettingsCommand:IExternalCommand
    {
        const string Tab = "ВКиПТ Утилиты";
        const string SettingsPanel = "Настройки";
        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WFAS_Tools", "ribbon_hidden.txt");

        static string ItemsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WFAS_Tools", "ribbon_hidden_items.txt");

        static SettingsSnapshot ReadHidden(string path) => new SettingsSnapshot(path,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"VKiPT_Utilities",Path.GetFileName(path)));

        /// <summary>Служебные пункты, видимостью которых управляет сам плагин (списки задач и папок экспорта).</summary>
        static bool Skip(string name) => name=="VKiPT_ViewNamingV2" || !Permissions.ButtonAllowed(name) || name.StartsWith("VKiPT_TaskSlot") || name.StartsWith("VKiPT_ExpFolder") && name != "VKiPT_ExpFolders";

        static string Caption(RibbonItem it)
        {
            string t = (it.ItemText ?? "").Replace("\r", "").Replace("\n", " ").Trim();
            return t.Length > 0 ? t : it.Name;
        }


        public Result Execute(ExternalCommandData data,ref string message,ElementSet elements)
        {
            try { return Show(data); }
            catch(Exception ex)
            {
                message=ex.Message;
                TaskDialog.Show("Настройка ленты — ошибка",ex.Message);
                return Result.Failed;
            }
        }

        private Result Show(ExternalCommandData data)
        {
            List<Autodesk.Revit.UI.RibbonPanel> panels;
            try{panels=data.Application.GetRibbonPanels(Tab).Where(p=>p.Name!=SettingsPanel&&p.Name!="Виды").ToList();}
            catch(Exception ex){TaskDialog.Show("Настройка ленты","Вкладка плагина не найдена: "+ex.Message);return Result.Failed;}
            var panelSnapshot=ReadHidden(FilePath);var itemSnapshot=ReadHidden(ItemsPath);
            var tipsSnapshot=UiTips.Snapshot();
            var savedPanels=new HashSet<string>(panelSnapshot.Lines(),StringComparer.Ordinal);
            var savedItems=new HashSet<string>(itemSnapshot.Lines(),StringComparer.Ordinal);
            RibbonSettingsPolicy.Migrate(savedPanels,savedItems,panels.Any(p=>p.Name=="Листы и виды"));
            if(panels.Any(p=>p.Name=="Инструменты"&&p.GetItems().Any(it=>it.Name=="VKiPT_Measurement3D")))
                RibbonSettingsPolicy.MigrateMeasurement(savedPanels,savedItems);
            var d=new FluentDialog(data.Application.MainWindowHandle,"Настройка ленты — "+VersionInfo.Full,650,740,470,440);
            var root=new C.DockPanel{LastChildFill=true};
            var top=new C.StackPanel();
            top.Children.Add(d.Text("Отмеченные блоки и функции отображаются на вкладке плагина. Скрытие блока не сбрасывает выбор его отдельных функций. Переименование видов доступно в режиме «ВКиПТ» независимо от этих настроек, в том числе переименование листов.",13,d.Muted));
            bool compactSupported=AppDomain.CurrentDomain.GetData(RibbonCaptionPolicy.ApplySlot) is Func<UIApplication,bool,string>;
            var compact=d.Check("Компактная вкладка — 💧 вместо полного названия",RibbonSettingsPolicy.CompactTabEnabled(tipsSnapshot.Lines()));
            compact.IsEnabled=compactSupported;compact.ToolTip="Меняет только отображаемый заголовок. Если Revit не сохранит доступ к командам, будет восстановлено полное название.";
            top.Children.Add(compact);
            var buttons=new C.WrapPanel();
            var all=d.MakeButton("Все");var expand=d.MakeButton("Развернуть всё");var collapse=d.MakeButton("Свернуть всё");
            buttons.Children.Add(all);buttons.Children.Add(expand);buttons.Children.Add(collapse);top.Children.Add(buttons);
            var search=d.Edit("",200);search.ToolTip="Поиск по названию блока или функции";
            top.Children.Add(d.Text("Поиск",12,d.Muted));top.Children.Add(search);
            var count=d.Text("",12,d.Muted);top.Children.Add(count);
            var topScroll=d.ScrollSection(top,root,0.42);C.DockPanel.SetDock(topScroll,C.Dock.Top);root.Children.Add(topScroll);
            var tips=d.Check("",RibbonSettingsPolicy.TipsEnabled(tipsSnapshot.Lines()));tips.Content=d.Text("Показывать описания функций и блоков при наведении");
            C.DockPanel.SetDock(tips,C.Dock.Bottom);root.Children.Add(tips);
            var list=new C.StackPanel();root.Children.Add(d.Scroll(list));
            var groups=new List<Group>();var rows=new List<Row>();
            void UpdateCount()=>count.Text=$"Отмечено блоков: {groups.Count(g=>g.Box.IsChecked==true)} / {groups.Count}; функций: {rows.Count(r=>r.Box.IsChecked==true)} / {rows.Count}";
            void OnCheck(C.CheckBox box){box.Checked+=(o,e)=>UpdateCount();box.Unchecked+=(o,e)=>UpdateCount();}
            foreach(var p in panels)
            {
                if(!p.GetItems().Any(x=>!Skip(x.Name)))continue;
                var g=new Group{Panel=p,Body=new C.StackPanel()};var body=new C.StackPanel();g.Card=d.Panel(body);
                var header=new C.DockPanel();
                g.Toggle=d.MakeButton("Свернуть");C.DockPanel.SetDock(g.Toggle,C.Dock.Right);header.Children.Add(g.Toggle);
                g.Box=d.Check("",!savedPanels.Contains(p.Name));g.Box.Content=d.Text(p.Name,14);g.Box.ToolTip=p.Name=="Листы и виды"?"Показать или скрыть разрезы и условные обозначения. Переименование видов/листов остаётся доступным.":"Показать или скрыть блок целиком";
                header.Children.Add(g.Box);body.Children.Add(header);OnCheck(g.Box);
                foreach(var it in p.GetItems())
                {
                    if(Skip(it.Name))continue;
                    void Add(RibbonItem item,string caption,int indent)
                    {
                        var r=new Row{Item=item,Caption=caption,Box=d.Check("",!savedItems.Contains(item.Name))};
                        r.Box.Content=d.Text(caption);r.Box.ToolTip=caption;r.Box.Margin=new W.Thickness(indent,3,3,3);
                        g.Body.Children.Add(r.Box);g.Rows.Add(r);rows.Add(r);OnCheck(r.Box);
                    }
                    Add(it,Caption(it),20);
                    if(it is PulldownButton pd)
                        foreach(var child in pd.GetItems())if(!Skip(child.Name))Add(child,Caption(it)+" → "+Caption(child),42);
                }
                g.Toggle.Click+=(o,e)=>SetExpanded(g,g.Body.Visibility!=W.Visibility.Visible);
                body.Children.Add(g.Body);groups.Add(g);list.Children.Add(g.Card);
            }
            all.Click+=(o,e)=>{foreach(var g in groups)g.Box.IsChecked=true;foreach(var r in rows)r.Box.IsChecked=true;UpdateCount();};
            expand.Click+=(o,e)=>{foreach(var g in groups)SetExpanded(g,true);};
            collapse.Click+=(o,e)=>{foreach(var g in groups)SetExpanded(g,false);};
            search.TextChanged+=(o,e)=>{
                string v=search.Text.Trim();
                foreach(var g in groups)
                {
                    bool match=g.Panel.Name.IndexOf(v,StringComparison.CurrentCultureIgnoreCase)>=0;
                    foreach(var r in g.Rows)r.Box.Visibility=match||r.Caption.IndexOf(v,StringComparison.CurrentCultureIgnoreCase)>=0?W.Visibility.Visible:W.Visibility.Collapsed;
                    bool any=g.Rows.Any(r=>r.Box.Visibility==W.Visibility.Visible);
                    g.Card.Visibility=match||any?W.Visibility.Visible:W.Visibility.Collapsed;
                    if(v.Length>0&&(match||any))SetExpanded(g,true);
                }
            };
            UpdateCount();d.SetBody(root);d.SetActions("Применить",()=>true);
            if(d.ShowDialog()!=true)return Result.Cancelled;
            bool showTips=tips.IsChecked==true;bool compactTab=compact.IsChecked==true;
            var hiddenPanels=RibbonSettingsPolicy.Updated(savedPanels,groups.Select(g=>new KeyValuePair<string,bool>(g.Panel.Name,g.Box.IsChecked==true)));
            var hiddenItems=RibbonSettingsPolicy.Updated(savedItems,rows.Select(r=>new KeyValuePair<string,bool>(r.Item.Name,r.Box.IsChecked==true)));
            LocalSettingsFiles.Save(new[]{
                new SettingsWrite(panelSnapshot,hiddenPanels),
                new SettingsWrite(itemSnapshot,hiddenItems),
                new SettingsWrite(tipsSnapshot,compactSupported?RibbonSettingsPolicy.UpdateCompactTab(RibbonSettingsPolicy.UpdateTips(tipsSnapshot.Lines(),showTips),compactTab):RibbonSettingsPolicy.UpdateTips(tipsSnapshot.Lines(),showTips))
            });
            UiTips.ApplySaved(showTips,data.Application);
            // The pinned Loader owns ribbon mode/visibility. Don't bypass it in
            // a fallback and accidentally expose Test or retired commands.
            try
            {
                if(AppDomain.CurrentDomain.GetData("VKiPT.Ribbon.Refresh") is Action refresh)refresh();
                else TaskDialog.Show("Настройка ленты","Настройки сохранены. Изменения ленты вступят в силу при следующем запуске Revit.");
            }
            catch(Exception ex)
            {TaskDialog.Show("Настройка ленты","Настройки сохранены, но изменить текущую ленту не удалось. При следующем запуске Revit они будут применены. "+ex.Message);}
            if(compactSupported&&AppDomain.CurrentDomain.GetData(RibbonCaptionPolicy.ApplySlot) is Func<UIApplication,bool,string> applyCaption)
            {
                var outcome=applyCaption(data.Application,compactTab);
                if(!string.IsNullOrEmpty(outcome))TaskDialog.Show("Настройка вкладки",outcome);
            }
            return Result.Succeeded;
        }
        static void SetExpanded(Group group,bool open)
        {group.Body.Visibility=open?W.Visibility.Visible:W.Visibility.Collapsed;group.Toggle.Content=open?"Свернуть":"Развернуть";}
        sealed class Row{internal RibbonItem Item;internal string Caption;internal C.CheckBox Box;}
        sealed class Group
        {
            internal Autodesk.Revit.UI.RibbonPanel Panel;internal C.CheckBox Box;internal C.StackPanel Body;
            internal C.Border Card;internal C.Button Toggle;internal List<Row> Rows=new List<Row>();
        }
    }
}
