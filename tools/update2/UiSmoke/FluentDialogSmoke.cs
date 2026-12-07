using System.Linq;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using VKiPT.Utilities;

// Revit theme adapter only; actual dialog, palette, WPF templates and mode guard are source linked.
namespace VKiPT.Utilities { internal static class FluentTheme { internal static bool RevitDark()=>false; } }
static class FluentDialogSmoke
{
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
    static T VisualChild<T>(DependencyObject parent) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
        {
            var child=VisualTreeHelper.GetChild(parent,i);
            if(child is T match)return match;
            var nested=VisualChild<T>(child);
            if(nested!=null)return nested;
        }
        return null;
    }
    internal static void Run()
    {
        const string key="VKiPT.Ribbon.ExperimentalReady";
        var old=AppDomain.CurrentDomain.GetData(key);
        try{
            AppDomain.CurrentDomain.SetData(key,null);Check(!ExperimentalMode.Enabled,"missing loader mode fails closed");
            AppDomain.CurrentDomain.SetData(key,false);Check(!ExperimentalMode.Enabled,"work mode blocks updater");
            AppDomain.CurrentDomain.SetData(key,true);Check(ExperimentalMode.Enabled,"test mode permits updater");
            AppDomain.CurrentDomain.SetData(key,false);Check(!ExperimentalMode.Enabled,"return to work blocks updater");
        }finally{AppDomain.CurrentDomain.SetData(key,old);}
        foreach(int count in new[]{0,1,2,7,15,31})
        foreach(int columns in new[]{1,2,3,5})
        {
            var grid=new Grid();
            for(int i=0;i<count;i++)grid.Children.Add(new TextBlock{Text=i.ToString()});
            ColumnMajorLayout.Apply(grid,columns);
            int rows=grid.RowDefinitions.Count;
            for(int i=0;i<count;i++)Check(Grid.GetRow(grid.Children[i])==i%rows&&Grid.GetColumn(grid.Children[i])==i/rows,"column order "+count+"/"+columns+"/"+i);
        }
        var draft=new AutoInsDraftRow{Min="50",Max="20,5",Thickness="15,5",Insulation="A"};
        Check(draft.TryRead(out double lo,out double hi,out double th,out int col,out string err)&&lo==20.5&&hi==50&&th==15.5,"auto insulation numeric format and range");
        draft.Thickness="";Check(!draft.TryRead(out lo,out hi,out th,out col,out err)&&col==5,"auto insulation requires thickness");
        draft.Insulation=AutoInsDraftRow.NoIns;Check(draft.TryRead(out lo,out hi,out th,out col,out err)&&th==0,"auto insulation no-insulation rule");
        draft.Min="Infinity";Check(!draft.TryRead(out lo,out hi,out th,out col,out err)&&col==2,"auto insulation rejects non-finite input");
        draft.Min="";draft.Max="";Check(draft.TryRead(out lo,out hi,out th,out col,out err)&&lo==0&&hi==10000,"auto insulation open range");
        var ordered=new System.Collections.ObjectModel.ObservableCollection<AutoInsDraftRow>{draft,new AutoInsDraftRow{System="В1"}};
        var specific=ordered[1];ordered.Move(1,0);Check(ReferenceEquals(ordered[0],specific),"auto insulation explicit rule order");
        Check(TaskEditorInput.ParseDate("7.12.2026")==new DateTime(2026,12,7),"task date parsing");
        Check(!TaskEditorInput.ParseDate("31.02.2026").HasValue,"task invalid date");
        Check(TaskEditorInput.ParseTime("9")=="09:00"&&TaskEditorInput.ParseTime("9.30")=="09:30","task free time input");
        Check(TaskEditorInput.ParseTime("")==""&&TaskEditorInput.ParseTime("25:00")==null&&TaskEditorInput.ParseTime("-01:00")==null,"task empty and invalid time");
        var mine=new TaskItem{Title="Проверить ВК",Assignee="A",Priority=2};
        var other=new TaskItem{Title="Другая",Assignee="B"};
        var done=new TaskItem{Title="Готово",Assignee="A",Done=true};
        var authored=new TaskItem{Title="Автор",Author="A"};
        var tasks=new[]{mine,other,done,authored};
        Check(TaskListQuery.Filter(tasks,true,"a",0,"",DateTime.Today).SequenceEqual(new[]{mine,authored}),"task list my open and priority");
        Check(TaskListQuery.Filter(tasks,true,"a",4,"вк",DateTime.Today).Single()==mine,"task list case insensitive search");
        Check(TaskListQuery.Filter(tasks,true,"a",5,"",DateTime.Today).Single()==done,"task list completed filter");
        Check(TaskListQuery.Filter(tasks,false,"a",0,"",DateTime.Today).Count()==3,"task list personal scope");
        foreach(bool dark in new[]{false,true})
        {
            var p=FluentPaletteFactory.Make(dark);
            using(var progress=new FluentProgressView(IntPtr.Zero,"Progress smoke",p))
            {
                progress.Phase("Проверка",0);
                Check(progress.Maximum==1&&progress.Current==0,"progress zero total "+dark);
                progress.Phase("Выполнение",5);progress.Report(8);
                Check(progress.Maximum==5&&progress.Current==5,"progress clamps count "+dark);
                progress.RequestCancel();progress.RequestCancel();
                bool cancelled=false;
                try{progress.Report(1);}catch(OperationCanceledException){cancelled=true;}
                Check(cancelled&&progress.CancelRequested,"progress cancellation "+dark);
            }
            var d=new FluentDialog(IntPtr.Zero,"Smoke",650,540,470,380,p);
            try
            {
                var layout=new StackPanel();
                var check=d.Check("Показывать",false);layout.Children.Add(check);
                var edit=d.Edit("АР",80);layout.Children.Add(edit);
                var choice=new FluentChoice(d,new[]{"Сверху","Снизу"},0);layout.Children.Add(choice);
                int changed=-1;choice.Changed+=i=>changed=i;
                var model=new InsulationRow{System="В1",Size="50",Type="A",Thickness="20"};
                int changes=0;model.PropertyChanged+=(o,e)=>changes++;model.Checked=true;model.Thickness="25";
                Check(changes==2&&model.Checked&&model.Thickness=="25","insulation row edit "+dark);
                var table=FluentTable.Create(d);
                table.Columns.Add(FluentTable.CheckColumn(d,nameof(InsulationRow.Checked)));
                table.Columns.Add(FluentTable.TextColumn(d,"Система",nameof(InsulationRow.System),1,true));
                table.Columns.Add(FluentTable.ComboColumn(d,"Тип",nameof(InsulationRow.Type),new[]{"A","B"},2));
                table.ItemsSource=new[]{model};layout.Children.Add(table);
                var combo=FluentTable.Combo(d,new[]{"A","B"});combo.SelectedIndex=0;combo.ApplyTemplate();
                if(!SystemParameters.HighContrast)Check(combo.Template.FindName("PART_Popup",combo)!=null,"fluent combo popup "+dark);
                combo.SelectedIndex=1;Check((string)combo.SelectedItem=="B","combo selection "+dark);

                var editableCombo=new ComboBox{IsEditable=true,IsTextSearchEnabled=false,MinHeight=30};
                editableCombo.Items.Add("A");editableCombo.Text="A";editableCombo.ApplyTemplate();
                FluentTable.ThemeResources(editableCombo,d);layout.Children.Add(editableCombo);

                var checks=new FluentCheckList(d);int changes2=0;checks.Changed+=()=>changes2++;
                checks.Add("АР  (особый)","АР  (особый)  (3)",true);checks.Add(7L,"Вид",false);
                Check(checks.Count==2&&checks.CheckedItems.Cast<string>().Single()=="АР  (особый)","typed check list identity "+dark);
                checks.SetItemChecked(1,true);Check(changes2==1&&checks.CheckedItems.Contains(7L),"typed check list toggle "+dark);
                checks.SetAll(false);Check(!checks.CheckedItems.Any(),"typed check list clear selection "+dark);
                checks.Clear();Check(checks.Count==0,"typed check list clear rows "+dark);
                var numericHost=new StackPanel();
                var numeric=new FluentNumberField(d,numericHost,"Тестовое значение",12.5,0,20,1);
                numeric.Box.Text="12.5";
                Check(numeric.TryRead(out var numericValue)&&Math.Abs(numericValue-12.5)<0.001,"fluent numeric accepts bounded decimal "+dark);
                numeric.Box.Text="21";Check(!numeric.TryRead(out numericValue),"fluent numeric rejects value above maximum "+dark);
                numeric.Box.Text="-1";Check(!numeric.TryRead(out numericValue),"fluent numeric rejects value below minimum "+dark);
                numeric.Box.Text="12.55";Check(!numeric.TryRead(out numericValue),"fluent numeric rejects excess precision "+dark);
                numeric.Box.Text="invalid";Check(!numeric.TryRead(out numericValue),"fluent numeric rejects non-numeric input "+dark);
                layout.Children.Add(numericHost);
                var scroll=d.Scroll(layout);
                if(!SystemParameters.HighContrast)
                {
                    var bar=new System.Windows.Controls.Primitives.ScrollBar{Orientation=Orientation.Vertical,Style=(Style)scroll.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)]};
                    bar.ApplyTemplate();
                    var track=bar.Template.FindName("PART_Track",bar) as System.Windows.Controls.Primitives.Track;
                    Check(track!=null&&track.Thumb!=null&&track.DecreaseRepeatButton!=null&&track.IncreaseRepeatButton!=null,"fluent scrollbar track "+dark);
                    Check(track.IsDirectionReversed,"vertical scroll direction "+dark);
                }
                d.SetBody(scroll);d.SetActions("Применить",()=>false);
                d.ApplyTemplate();layout.Measure(new Size(450,380));layout.Arrange(new Rect(0,0,450,380));layout.UpdateLayout();
                // Exercise the real Loaded lifecycle: WPF may recreate the default ComboBox template
                // when the dialog is attached to a presentation source.
                d.Opacity=0;d.ShowInTaskbar=false;d.ShowActivated=false;d.Show();
                d.Dispatcher.Invoke(new Action(()=>{}),DispatcherPriority.ApplicationIdle);
                layout.UpdateLayout();
                Check(check.ApplyTemplate()||check.Template!=null,"checkbox template "+dark);
                check.IsChecked=true;check.UpdateLayout();Check(check.IsChecked==true,"checkbox state "+dark);
                Check(edit.Template!=null&&edit.Text=="АР"&&edit.MaxLength==80,"alias editor "+dark);
                var editableEditor=editableCombo.Template?.FindName("PART_EditableTextBox",editableCombo) as TextBox;
                Check(editableEditor!=null,"editable combo native editor part "+dark);
                bool editorPalette=editableEditor.Background==d.Card&&editableEditor.Foreground==d.Ink&&
                    editableEditor.BorderThickness==new Thickness(0)&&editableEditor.CaretBrush==d.Ink&&
                    editableEditor.SelectionBrush==d.Selected;
                if(!editorPalette)Console.WriteLine("DEBUG editable combo "+dark+
                    " bg="+editableEditor.Background+" expected="+d.Card+
                    " fg="+editableEditor.Foreground+" expectedFg="+d.Ink+
                    " border="+editableEditor.BorderThickness+
                    " caret="+editableEditor.CaretBrush+" expectedCaret="+d.Ink+
                    " selection="+editableEditor.SelectionBrush+" expectedSelection="+d.Selected);
                Check(editorPalette,"editable combo editor palette "+dark);
                var editableToggle=VisualChild<ToggleButton>(editableCombo);
                Check(editableToggle!=null&&editableToggle.Background==d.Card&&
                    editableToggle.Foreground==d.Ink&&editableToggle.BorderBrush==d.BorderBrushSoft,
                    "editable combo dropdown palette "+dark);
                ((Button)choice.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(choice.SelectedIndex==1&&changed==1,"independent choice event "+dark);
                Check(d.MinWidth==470&&d.MinHeight==380,"minimum dialog size "+dark);
                if(!SystemParameters.HighContrast)Check(((SolidColorBrush)d.Surface).Color.R==p.Bg.R,"actual palette "+dark);
            }finally{d.Close();}
        }
    }
}
