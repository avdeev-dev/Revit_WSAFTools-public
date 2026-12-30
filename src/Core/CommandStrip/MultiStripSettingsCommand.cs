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
            if(!CommandStripSession.Enabled||!CommandStripSession.MainMode||!CommandStripSession.PauseAdaptiveForContext())return Result.Cancelled;
            try{return Show(data);}
            catch(Exception ex){message=ex.Message;TaskDialog.Show("Настройки мультиленты — ошибка",ex.Message);return Result.Failed;}
        }
        private Result Show(ExternalCommandData data)
        {
            var options=new[]{
                new[]{"mine","Мои задачи"},new[]{"late","Просрочено"},new[]{"today","Сегодня"},new[]{"chips","Карточки со сроками"},
                new[]{"new","Новая задача"},new[]{"all","Все задачи"},new[]{"refresh","Обновить задачи"},
                new[]{"Аннотации","Аннотации"},new[]{"Элементы","Элементы"},new[]{"Связи","Связанные файлы"},new[]{"РН связей","Рабочие наборы"},new[]{"Фильтры","Фильтры"},new[]{MeasurementShortcutPolicy.TwoPoints,MeasurementShortcutPolicy.TwoPointsLabel+" (режим «Тест»)"},new[]{MeasurementShortcutPolicy.Floor,MeasurementShortcutPolicy.FloorLabel+" (режим «Тест»)"},new[]{"temporary-view","Временный вид"},new[]{"vis-settings","Настройки видимости"}
            };
            options=options.Concat(new[]{new[]{"quick-systems","Системы"},new[]{"quick-favorites","Избранные команды"},new[]{"quick-views","Избранные виды"},new[]{"quick-context","Контекст выделения"}}).ToArray();
            bool supported=AdaptiveLayoutPolicy.Supported(data.Application.Application.VersionNumber,data.Application.Application.VersionBuild);
            // Reading the initial attached preference may perform crash recovery.
            // Capture the files only after that existing lifecycle step.
            bool attached=supported&&CommandStripSession.AttachedPreference;
            var edit=StripLocal.EditPreferences();
            var hidden=edit.Hidden;
            var d=new FluentDialog(data.Application.MainWindowHandle,"Мультилента — настройки",650,650,470,380);
            var stack=new C.StackPanel();
            FluentChoice Choice(string label,string[] values,int index)
            {
                var heading=d.Text(label,13,d.Muted);heading.Margin=new W.Thickness(4,5,4,0);stack.Children.Add(heading);
                var choice=new FluentChoice(d,values,index);stack.Children.Add(choice);return choice;
            }
            var density=Choice("Высота",new[]{"Стандартный","Компактный","Минимальный"},edit.DensityIndex);
            var taskPosition=Choice("Лента задач",new[]{"Сверху","Снизу"},edit.Top(true)?0:1);
            var visPosition=Choice("Лента видимости",new[]{"Сверху","Снизу"},edit.Top(false)?0:1);
            var lists=Choice("Списки видимости",new[]{"Полный","Компактный"},edit.FullLists?0:1);
            var hover=d.Check("Открывать меню при наведении курсора",edit.Hover);
            stack.Children.Add(hover);
            C.CheckBox adaptive=null;
            if(supported)
            {
                adaptive=d.Check("Закреплять мультиленту в каждом окне вида",attached);
                stack.Children.Add(adaptive);
                var safety=d.Text("При сбое закрепления включённые ленты сохраняются: используется резервное плавающее окно. Закрепление использует внутренний интерфейс Revit; возможен сбой Revit.",12,d.Muted);
                safety.TextWrapping=W.TextWrapping.Wrap;
                safety.Margin=new W.Thickness(5);stack.Children.Add(safety);
            }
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
                if(!CommandStripSession.Enabled||!CommandStripSession.MainMode)return false;
                var changes=edit.HiddenChanges(checks.Select(entry=>new KeyValuePair<string,bool>(entry.Key,entry.Value.IsChecked==true)));
                changes[StripPreferenceEdit.DensityFile]=StripPreferenceEdit.DensityText(density.SelectedIndex);
                changes[StripPreferenceEdit.HoverFile]=StripPreferenceEdit.Flag(hover.IsChecked==true);
                changes[StripPreferenceEdit.TaskPositionFile]=StripPreferenceEdit.Position(taskPosition.SelectedIndex==0);
                changes[StripPreferenceEdit.VisibilityPositionFile]=StripPreferenceEdit.Position(visPosition.SelectedIndex==0);
                changes[StripPreferenceEdit.ListFile]=lists.SelectedIndex==0?"full":"compact";
                bool? requested=adaptive==null||adaptive.IsChecked==attached?(bool?)null:adaptive.IsChecked==true;
                if(requested.HasValue)changes[edit.AttachedFile]=StripPreferenceEdit.Flag(requested.Value);
                try
                {
                    if(!CommandStripSession.PrepareAdaptivePreference(requested))
                        throw new InvalidOperationException("Revit не подтвердил снятие закрепления. Настройки не изменены.");
                    if(!StripLocal.TrySaveUserPreferences(changes,edit,d))
                    {
                        // Do not reload possibly partial files from an unverified
                        // rollback. The previous request remains in memory.
                        if(requested==false)CommandStripSession.RequestAdaptiveIdle();
                        return false;
                    }
                    CommandStripSession.ApplySavedAdaptivePreference(requested);
                    return true;
                }
                catch(Exception ex)
                {
                    System.Windows.MessageBox.Show(d,ex.Message,"Настройки мультиленты",W.MessageBoxButton.OK,W.MessageBoxImage.Warning);
                    return false;
                }
            });
            return d.ShowDialog()==true?Result.Succeeded:Result.Cancelled;
        }
    }
}
