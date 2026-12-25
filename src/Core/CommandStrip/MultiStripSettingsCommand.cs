using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.UI;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using W=System.Windows;
using C=System.Windows.Controls;

namespace VKiPT.Utilities
{
    [Transaction(TransactionMode.Manual)]
    public sealed class MultiStripSettingsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data,ref string message,ElementSet elements)
        {
            if(!CommandStripSession.Enabled||!CommandStripSession.SuspendAdaptiveForNativeOperation())return Result.Cancelled;
            var options=new[]{
                new[]{"mine","Мои задачи"},new[]{"late","Просрочено"},new[]{"today","Сегодня"},new[]{"chips","Карточки со сроками"},
                new[]{"new","Новая задача"},new[]{"all","Все задачи"},new[]{"refresh","Обновить задачи"},
                new[]{"Аннотации","Аннотации"},new[]{"Элементы","Элементы"},new[]{"Связи","Связанные файлы"},new[]{"РН связей","Рабочие наборы"},new[]{"Фильтры","Фильтры"},new[]{"temporary-view","Временный вид"},new[]{"vis-settings","Настройки видимости"}
            };
            options=options.Concat(new[]{new[]{"quick-systems","Системы"},new[]{"quick-favorites","Избранные команды"},new[]{"quick-views","Избранные виды"},new[]{"quick-context","Контекст выделения"}}).ToArray();
            var hidden=StripLocal.LoadHiddenButtons();
            var d=new FluentDialog(data.Application.MainWindowHandle,"Мультилента — настройки",650,650,470,380);
            var stack=new C.StackPanel();
            FluentChoice Choice(string label,string[] values,int index)
            {
                var heading=d.Text(label,13,d.Muted);heading.Margin=new W.Thickness(4,5,4,0);stack.Children.Add(heading);
                var choice=new FluentChoice(d,values,index);stack.Children.Add(choice);return choice;
            }
            var density=Choice("Высота",new[]{"Стандартный","Компактный","Минимальный"},(int)StripLocal.LoadDensity());
#if !REVIT2024
            var taskPosition=Choice("Лента задач",new[]{"Сверху","Снизу"},StripLocal.LoadTop(true)?0:1);
            var visPosition=Choice("Лента видимости",new[]{"Сверху","Снизу"},StripLocal.LoadTop(false)?0:1);
#endif
            var lists=Choice("Списки видимости",new[]{"Полный","Компактный"},StripLocal.Read("command-strip-list.txt")=="compact"?1:0);
#if REVIT2024
            var safety=d.Text("Режим восстановления: одно плавающее окно при одном открытом виде. Закрепление, отдельные позиции и автоматическое открытие временно отключены.",12,d.Muted);
            safety.TextWrapping=W.TextWrapping.Wrap;safety.Margin=new W.Thickness(5);stack.Children.Add(safety);
#else
            C.CheckBox adaptive=null;
            if(AdaptiveLayoutPolicy.Supported(data.Application.Application.VersionNumber,data.Application.Application.VersionBuild))
            {
                adaptive=d.Check("Закреплять мультиленту в каждом окне вида",CommandStripSession.AdaptiveRequested);
                stack.Children.Add(adaptive);
                var safety=d.Text("При смене вида, перетаскивании, диалоге или плавающем окне мультилента временно снимается. При сбое компоновки она отключается до перезапуска Revit. Внутренний интерфейс Revit не является публичным API; возможен сбой Revit.",12,d.Muted);
                safety.TextWrapping=W.TextWrapping.Wrap;
                safety.Margin=new W.Thickness(5);stack.Children.Add(safety);
            }
#endif
            var groups=new C.Grid{Margin=new W.Thickness(0,8,0,4)};
            groups.ColumnDefinitions.Add(new C.ColumnDefinition());groups.ColumnDefinitions.Add(new C.ColumnDefinition());
            var taskList=new C.StackPanel();var visList=new C.StackPanel();
            taskList.Children.Add(d.Text("Кнопки ленты задач",14));visList.Children.Add(d.Text("Кнопки ленты видимости",14));
            var checks=new Dictionary<string,C.CheckBox>(StringComparer.Ordinal);
            for(int i=0;i<options.Length;i++)
            {
                string key=options[i][0];var cb=d.Check(options[i][1],!hidden.Contains(key));
                checks[key]=cb;(i<7?taskList:visList).Children.Add(cb);
            }
            var left=d.Panel(taskList);var right=d.Panel(visList);
            groups.Children.Add(left);C.Grid.SetColumn(right,1);groups.Children.Add(right);stack.Children.Add(groups);
            var hint=d.Text("Изменения применяются к открытым лентам. Закрытые ленты не открываются автоматически.",12,d.Muted);hint.Margin=new W.Thickness(5);stack.Children.Add(hint);
            d.SetBody(d.Scroll(stack));
            d.SetActions("Применить",()=>{
                foreach(var entry in checks)if(entry.Value.IsChecked==true)hidden.Remove(entry.Key);else hidden.Add(entry.Key);
                StripLocal.SaveDensity((StripDensity)density.SelectedIndex);
#if !REVIT2024
                StripLocal.SaveTop(true,taskPosition.SelectedIndex==0);StripLocal.SaveTop(false,visPosition.SelectedIndex==0);
#endif
                StripLocal.Save("command-strip-list.txt",lists.SelectedIndex==0?"full":"compact");
                StripLocal.SaveHiddenButtons(hidden,checks.ContainsKey("quick-favorites"));
#if !REVIT2024
                if(adaptive!=null)CommandStripSession.SetAdaptiveRequested(adaptive.IsChecked==true);
#endif
                CommandStripSession.ReloadSettings();return true;
            });
            return d.ShowDialog()==true?Result.Succeeded:Result.Cancelled;
        }
    }
}
