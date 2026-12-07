using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using DB = Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    /// <summary>Выбор видов с поиском (общий для блоков плагина).</summary>
    public static class ViewPicker
    {
        public static List<DB.View> GraphicViews(DB.Document doc, bool includeTemplates) =>
            new DB.FilteredElementCollector(doc).OfClass(typeof(DB.View)).Cast<DB.View>()
                .Where(v => (includeTemplates || !v.IsTemplate) && v.ViewType != DB.ViewType.ProjectBrowser &&
                            v.ViewType != DB.ViewType.SystemBrowser && v.ViewType != DB.ViewType.Internal &&
                            v.ViewType != DB.ViewType.Undefined && v.ViewType != DB.ViewType.DrawingSheet &&
                            v.ViewType != DB.ViewType.Schedule && Allowed(v))
                .OrderBy(v => v.IsTemplate).ThenBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        static bool Allowed(DB.View v) { try { return v.AreGraphicsOverridesAllowed(); } catch { return false; } }

        /// <returns>true — пользователь подтвердил выбор; отмена сохраняет исходный набор.</returns>
        public static bool Show(IWin32Window owner, Font font, List<DB.View> views, HashSet<long> selection, string title = "Виды")
            => Show(owner?.Handle??IntPtr.Zero,views,selection,title);

        internal static bool Show(IntPtr owner,List<DB.View> views,HashSet<long> selection,string title="Виды")
        {
            var d=new FluentDialog(owner,title,620,620,420,380);
            var work=new HashSet<long>(selection);
            var root=new System.Windows.Controls.DockPanel();
            var search=d.Edit("",512);search.Margin=new System.Windows.Thickness(3,3,3,8);
            search.ToolTip="Поиск по имени вида";
            System.Windows.Controls.DockPanel.SetDock(search,System.Windows.Controls.Dock.Top);root.Children.Add(search);
            var buttons=new System.Windows.Controls.WrapPanel();
            var all=d.MakeButton("Все видимые");var none=d.MakeButton("Снять");
            var counter=d.Text("",12,d.Muted);buttons.Children.Add(all);buttons.Children.Add(none);buttons.Children.Add(counter);
            System.Windows.Controls.DockPanel.SetDock(buttons,System.Windows.Controls.Dock.Bottom);root.Children.Add(buttons);
            var list=new FluentCheckList(d);root.Children.Add(d.Panel(list));
            void UpdateCount()=>counter.Text="Выбрано: "+work.Count;
            var shown=new List<DB.View>();bool filling=false;
            void Fill()
            {
                filling=true;
                try{
                    list.Clear();shown.Clear();string q=search.Text.Trim();
                    foreach(var v in views.Where(v=>q.Length==0||v.Name.IndexOf(q,StringComparison.CurrentCultureIgnoreCase)>=0))
                    {
                        shown.Add(v);list.Add(v.Id.Value,(v.IsTemplate?"[шаблон] ":"")+v.Name+" — "+v.ViewType,work.Contains(v.Id.Value));
                    }
                }finally{filling=false;}
                UpdateCount();
            }
            list.Changed+=()=>{
                if(filling)return;
                foreach(var v in shown)work.Remove(v.Id.Value);
                work.UnionWith(list.CheckedItems.Cast<long>());UpdateCount();
            };
            search.TextChanged+=(o,e)=>Fill();
            all.Click+=(o,e)=>{filling=true;try{list.SetAll(true);}finally{filling=false;}work.UnionWith(shown.Select(v=>v.Id.Value));UpdateCount();};
            none.Click+=(o,e)=>{filling=true;try{list.SetAll(false);}finally{filling=false;}foreach(var v in shown)work.Remove(v.Id.Value);UpdateCount();};
            d.SetBody(root);d.SetActions("ОК",()=>{selection.Clear();selection.UnionWith(work);return true;});
            Fill();return d.ShowDialog()==true;
        }
    }
}
