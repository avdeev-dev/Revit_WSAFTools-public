using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using IWin32Window=System.Windows.Forms.IWin32Window;

namespace VKiPT.Utilities
{
    /// <summary>Локальные настройки списка и отображаемых имён; модель не изменяется.</summary>
    internal sealed class VisSettings
    {
        public Dictionary<string,string> LinkAliases = new Dictionary<string,string>(StringComparer.Ordinal);
        public bool UseShortNames;
        public HashSet<string> HiddenLinks = new HashSet<string>(), HiddenModel = new HashSet<string>(), HiddenAnnot = new HashSet<string>();

        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "vis_pane.ini");

        public static VisSettings Load()
        {
            var o = new VisSettings();
            try
            {
                if (!File.Exists(FilePath)) return o;
                foreach (var l in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    if(VisLinkNames.Decode(l,out var name,out var alias)){o.LinkAliases[name]=alias;continue;}
                    var p = l.Split(new[] { '\t' }, 2);
                    if (p.Length < 2) continue;
                    switch (p[0])
                    {
                        case "SN": o.UseShortNames=p[1]=="1"; break;
                        case "HL": o.HiddenLinks.Add(p[1]); break;
                        case "HM": o.HiddenModel.Add(p[1]); break;
                        case "HA": o.HiddenAnnot.Add(p[1]); break;
                    }
                }
            }
            catch { }
            return o;
        }

        public void Save()
        {
            var lines=new List<string>{"SN\t"+(UseShortNames?"1":"0")};
            lines.AddRange(HiddenLinks.OrderBy(x=>x,StringComparer.Ordinal).Select(x=>"HL\t"+x));
            lines.AddRange(HiddenModel.OrderBy(x=>x,StringComparer.Ordinal).Select(x=>"HM\t"+x));
            lines.AddRange(HiddenAnnot.OrderBy(x=>x,StringComparer.Ordinal).Select(x=>"HA\t"+x));
            lines.AddRange(LinkAliases.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>VisLinkNames.Encode(x.Key,x.Value)));
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            string temp=FilePath+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                File.WriteAllLines(temp,lines,Encoding.UTF8);
                if(File.Exists(FilePath))File.Replace(temp,FilePath,null);else File.Move(temp,FilePath);
            }
            finally{try{if(File.Exists(temp))File.Delete(temp);}catch{}}
        }

        public static bool ShowDialog(IWin32Window owner, IEnumerable<string> links, IEnumerable<string> model, IEnumerable<string> annot)
        {
            var s=Load();
            var d=new FluentDialog(owner?.Handle??IntPtr.Zero,"Фильтры и видимость — настройки",900,610,560,380);
            var layout=new DockPanel();
            var hint=d.Text("Полные имена связей отображаются по умолчанию. Включите сокращение наименований, чтобы использовать введённые вами короткие имена.",13,d.Muted);
            hint.Margin=new Thickness(4,0,4,8);DockPanel.SetDock(hint,Dock.Top);layout.Children.Add(hint);
            var tabs=new FluentChoice(d,new[]{"Связи","Элементы","Аннотации"},0);
            DockPanel.SetDock(tabs,Dock.Top);layout.Children.Add(tabs);
            var host=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};layout.Children.Add(host);
            var linkRows=new List<Tuple<string,CheckBox,TextBox>>();
            var linkList=new StackPanel();
            var shortNames=d.Check("",s.UseShortNames);
            shortNames.Content=d.Text("Сокращение наименований",12,d.Muted);
            shortNames.ToolTip="При включении отображаются короткие имена, которые вы введёте в последнем столбце. Пустое поле оставляет полное имя.";
            shortNames.Margin=new Thickness(5,6,5,8);
            linkList.Children.Add(shortNames);
            Grid Columns()
            {
                var row=new Grid{Margin=new Thickness(0,1,0,1)};
                row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(65)});
                row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2,GridUnitType.Star),MinWidth=120});
                row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.3,GridUnitType.Star),MinWidth=110});
                return row;
            }
            void Cell(Grid row,UIElement item,int col)
            {
                Grid.SetColumn(item,col);if(item is FrameworkElement f)f.Margin=new Thickness(5,3,5,3);
                row.Children.Add(item);
            }
            var headers=Columns();int h=0;
            foreach(string name in new[]{"Показ","Полное имя связи","Короткое имя"})
            {var label=d.Text(name,12,d.Muted);label.FontWeight=FontWeights.SemiBold;Cell(headers,label,h++);}
            linkList.Children.Add(headers);
            foreach(string name in links.Concat(s.HiddenLinks).Concat(s.LinkAliases.Keys).Distinct().OrderBy(n=>n,NaturalComparer.Instance))
            {
                var row=Columns();row.Background=linkRows.Count%2==0?d.Card:d.Alternate;
                row.MinHeight=34;
                var check=d.Check("",!s.HiddenLinks.Contains(name));check.HorizontalAlignment=HorizontalAlignment.Center;
                System.Windows.Automation.AutomationProperties.SetName(check,"Показывать "+name);
                var alias=d.Edit(s.LinkAliases.TryGetValue(name,out var value)?value:"",80);
                alias.IsEnabled=s.UseShortNames;
                System.Windows.Automation.AutomationProperties.SetName(alias,"Короткое имя "+name);
                var full=d.Text(name);full.ToolTip=name;
                Cell(row,check,0);Cell(row,full,1);Cell(row,alias,2);
                linkList.Children.Add(row);linkRows.Add(Tuple.Create(name,check,alias));
            }
            void SetAliasEditors(bool enabled){foreach(var row in linkRows)row.Item3.IsEnabled=enabled;}
            shortNames.Checked+=(o,e)=>SetAliasEditors(true);
            shortNames.Unchecked+=(o,e)=>SetAliasEditors(false);
            FrameworkElement Page(UIElement list,Action<bool> select)
            {
                var p=new DockPanel();
                var bar=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,8,0,0)};
                var all=d.MakeButton("Все");var none=d.MakeButton("Ничего");
                all.Click+=(o,e)=>select(true);none.Click+=(o,e)=>select(false);
                bar.Children.Add(all);bar.Children.Add(none);DockPanel.SetDock(bar,Dock.Bottom);p.Children.Add(bar);
                p.Children.Add(d.Scroll(list));return d.Panel(p);
            }
            var linksPage=Page(linkList,value=>{foreach(var row in linkRows)row.Item2.IsChecked=value;});
            var modelRows=new List<Tuple<string,CheckBox>>();var annotRows=new List<Tuple<string,CheckBox>>();
            FrameworkElement Names(IEnumerable<string> names,HashSet<string> hidden,List<Tuple<string,CheckBox>> rows)
            {
                var stack=new StackPanel();
                foreach(var name in names.Concat(hidden).Distinct().OrderBy(n=>n,NaturalComparer.Instance))
                {
                    var check=d.Check(name,!hidden.Contains(name));check.ToolTip=name;stack.Children.Add(check);rows.Add(Tuple.Create(name,check));
                }
                return Page(stack,value=>{foreach(var row in rows)row.Item2.IsChecked=value;});
            }
            var pages=new[]{linksPage,Names(model,s.HiddenModel,modelRows),Names(annot,s.HiddenAnnot,annotRows)};
            host.Content=pages[0];tabs.Changed+=i=>host.Content=pages[i];
            d.SetBody(layout);
            d.SetActions("Сохранить",()=>{
                try
                {
                    s.UseShortNames=shortNames.IsChecked==true;
                    s.HiddenLinks.Clear();s.LinkAliases.Clear();
                    foreach(var row in linkRows)
                    {
                        if(row.Item2.IsChecked!=true)s.HiddenLinks.Add(row.Item1);
                        var alias=VisLinkNames.Clean(row.Item3.Text);if(alias.Length>0)s.LinkAliases[row.Item1]=alias;
                    }
                    s.HiddenModel=new HashSet<string>(modelRows.Where(x=>x.Item2.IsChecked!=true).Select(x=>x.Item1));
                    s.HiddenAnnot=new HashSet<string>(annotRows.Where(x=>x.Item2.IsChecked!=true).Select(x=>x.Item1));
                    s.Save();return true;
                }
                catch(Exception ex)
                {
                    CrashLog.Write(ex,"видимость: сохранение настроек");
                    MessageBox.Show(d,"Настройки не сохранены: "+ex.Message,d.Title,MessageBoxButton.OK,MessageBoxImage.Warning);return false;
                }
            });
            return d.ShowDialog()==true;
        }
    }
}
