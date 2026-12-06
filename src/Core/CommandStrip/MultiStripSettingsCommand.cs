using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.UI;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Form=System.Windows.Forms.Form;
using Label=System.Windows.Forms.Label;
using Button=System.Windows.Forms.Button;
using ComboBox=System.Windows.Forms.ComboBox;
using Control=System.Windows.Forms.Control;

namespace VKiPT.Utilities
{
    [Transaction(TransactionMode.Manual)]
    public sealed class MultiStripSettingsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data,ref string message,ElementSet elements)
        {
            if(!CommandStripSession.Enabled)return Result.Cancelled;
            var options=new Dictionary<string,string>{
                {"mine","Мои задачи"},{"late","Просрочено"},{"today","Сегодня"},
                {"chips","Карточки со сроками"},{"new","Новая задача"},{"all","Все задачи"},{"refresh","Обновить задачи"},
                {"Аннотации","Аннотации"},{"Элементы","Элементы"},{"Связи","Видимость связи"},{"РН связей","РН связей"},{"Фильтры","Фильтры"},{"temporary-view","Временный вид"},{"vis-settings","Настройки видимости"}
            };
            var hidden=new HashSet<string>(StripLocal.Read("command-strip-hidden.txt").Split(new[]{'|'},StringSplitOptions.RemoveEmptyEntries),StringComparer.Ordinal);
            using(var f=new Form{Text="Мультилента — настройки",Font=new Font("Segoe UI",9f),ClientSize=new Size(500,544),StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false,AutoScaleMode=AutoScaleMode.Font})
            {
                ComboBox Choice(string title,int y,string[] values,int index)
                {
                    f.Controls.Add(new Label{Text=title,Left=14,Top=y+4,Width=160});
                    var c=new ComboBox{Left=180,Top=y,Width=302,DropDownStyle=ComboBoxStyle.DropDownList};
                    c.Items.AddRange(values);c.SelectedIndex=index;f.Controls.Add(c);return c;
                }
                var density=Choice("Высота",14,new[]{"Стандартный","Компактный","Минимальный"},(int)StripLocal.LoadDensity());
                var taskPosition=Choice("Лента задач",48,new[]{"Сверху","Снизу"},StripLocal.LoadTop(true)?0:1);
                var visPosition=Choice("Лента видимости",82,new[]{"Сверху","Снизу"},StripLocal.LoadTop(false)?0:1);
                var lists=Choice("Списки видимости",116,new[]{"Полный","Компактный"},StripLocal.Read("command-strip-list.txt")=="compact"?1:0);
                f.Controls.Add(new Label{Text="Кнопки ленты задач",Left=14,Top=157,Width=220});
                f.Controls.Add(new Label{Text="Кнопки ленты видимости",Left=256,Top=157,Width=220});
                var tasks=new CheckedListBox{Left=14,Top=179,Width=230,Height=255,CheckOnClick=true};
                var vis=new CheckedListBox{Left=256,Top=179,Width=230,Height=255,CheckOnClick=true};
                var keys=new[]{"mine","late","today","chips","new","all","refresh","Аннотации","Элементы","Связи","РН связей","Фильтры","temporary-view","vis-settings"};
                for(int i=0;i<keys.Length;i++)
                {
                    var list=i<7?tasks:vis;
                    list.Items.Add(options[keys[i]],!hidden.Contains(keys[i]));
                }
                f.Controls.Add(tasks);f.Controls.Add(vis);
                f.Controls.Add(new Label{Text="Изменения применяются к открытым лентам. Закрытые ленты не открываются автоматически.",Left=14,Top=449,Width=470,Height=40});
                var ok=new Button{Text="Применить",Left=280,Top=500,Width=100,Height=30,DialogResult=DialogResult.OK};
                var cancel=new Button{Text="Отмена",Left=386,Top=500,Width=100,Height=30,DialogResult=DialogResult.Cancel};
                f.Controls.AddRange(new Control[]{ok,cancel});f.AcceptButton=ok;f.CancelButton=cancel;
                FluentTheme.Apply(f);
                if(f.ShowDialog(new WindowWrapper(data.Application.MainWindowHandle))!=DialogResult.OK)return Result.Cancelled;
                for(int i=0;i<keys.Length;i++)
                {
                    var selected=i<7?tasks.GetItemChecked(i):vis.GetItemChecked(i-7);
                    if(selected)hidden.Remove(keys[i]);else hidden.Add(keys[i]);
                }
                StripLocal.SaveDensity((StripDensity)density.SelectedIndex);
                StripLocal.SaveTop(true,taskPosition.SelectedIndex==0);
                StripLocal.SaveTop(false,visPosition.SelectedIndex==0);
                StripLocal.Save("command-strip-list.txt",lists.SelectedIndex==0?"full":"compact");
                StripLocal.Save("command-strip-hidden.txt",string.Join("|",hidden.OrderBy(x=>x)));
                CommandStripSession.ReloadSettings();
                return Result.Succeeded;
            }
        }
    }
}