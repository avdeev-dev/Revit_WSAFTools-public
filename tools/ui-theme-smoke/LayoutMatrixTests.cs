using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using VKiPT.Utilities;

// Actual WPF visuals using production templates and dialogs, but no Revit API,
// no user input injection, and no manipulation of real Windows DPI or themes.
internal static partial class Program
{
    private const string LongLabel="Очень длинное русское наименование сантехнического семейства и связанной модели: помещение, стояк и параметры подключения";
    private static string Theme(bool dark)=>dark?"dark":"light";
    private static void Pump(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
        window.UpdateLayout();
    }
    private static IEnumerable<T> Visuals<T>(DependencyObject root) where T:DependencyObject
    {
        if(root==null)yield break;
        if(root is T match)yield return match;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var child in Visuals<T>(VisualTreeHelper.GetChild(root,i)))yield return child;
    }
    private static T Ancestor<T>(DependencyObject child) where T:DependencyObject
    {
        for(var value=child;value!=null;value=VisualTreeHelper.GetParent(value))
            if(value is T target)return target;
        return null;
    }
    private static Rect Bounds(FrameworkElement child,FrameworkElement parent)=>
        child.TransformToAncestor(parent).TransformBounds(new Rect(0,0,child.ActualWidth,child.ActualHeight));
    private static void Within(FrameworkElement child,FrameworkElement parent,string label)
    {
        Require(child.IsVisible&&child.ActualWidth>0&&child.ActualHeight>0,label+" visible and nonzero");
        var r=Bounds(child,parent);
        Require(r.Left>=-1.5&&r.Top>=-1.5&&r.Right<=parent.ActualWidth+1.5&&r.Bottom<=parent.ActualHeight+1.5,
            label+" bounds "+r+" inside "+parent.ActualWidth+"x"+parent.ActualHeight);
    }
    private static void Separate(FrameworkElement a,FrameworkElement b,FrameworkElement parent,string label)
    {
        var left=Bounds(a,parent);var right=Bounds(b,parent);
        var overlap=Rect.Intersect(left,right);
        Require(overlap.IsEmpty||overlap.Width<=1||overlap.Height<=1,label+" overlap: "+overlap);
    }
    private static bool TryKeyboardFocus(Window window,Control target)
    {
        window.Activate();target.Focus();Keyboard.Focus(target);Pump(window);
        if(target.IsKeyboardFocusWithin)return true;
        // A hosted runner can deny foreground desktop activation. Logical
        // focus alone is NOT evidence that the actual keyboard-focus visual works.
        Require(!window.IsActive,"active window could not focus "+target.GetType().Name);
        return false;
    }
    private static void CheckFocusTrigger(Control control,DependencyProperty property,string surface)
    {
        Require(control.Template.Triggers.OfType<Trigger>().Any(t=>t.Property==property&&Equals(t.Value,true)&&
            t.Setters.OfType<Setter>().Any(s=>s.TargetName==surface&&s.Property==Border.BorderBrushProperty)),
            "focus trigger must address visible "+surface+" even with local control BorderBrush");
    }
    private static void CheckInteractionMatrix(bool dark)
    {
        var d=new FluentDialog(IntPtr.Zero,"Длинные строки, выбор и фокус",640,520,400,320,FluentPaletteFactory.Make(dark));
        try
        {
            var panel=new StackPanel();
            var edit=d.Edit(LongLabel,512);panel.Children.Add(edit);
            var search=new TextBox{Text=LongLabel,MinHeight=30};StripFluentStyle.StyleSearch(search,d.Card,d.Ink,d.BorderBrushSoft,d.Accent);panel.Children.Add(search);
            var buttons=new WrapPanel();var primary=d.MakeButton("Сохранить настройки",true);var ordinary=d.MakeButton("Применить");buttons.Children.Add(primary);buttons.Children.Add(ordinary);panel.Children.Add(buttons);
            var check=d.Check(LongLabel,false);panel.Children.Add(check);
            var choice=new FluentChoice(d,new[]{"ВКиПТ","Тест / дополнительный режим"},0);panel.Children.Add(choice);
            var list=new ListBox{ItemsSource=new[]{"Первый вариант","Выбранный вариант"},SelectedIndex=1,Height=66};panel.Children.Add(list);
            var values=Enumerable.Range(0,35).Select(i=>$"{i:00} — {LongLabel}").ToArray();
            var plain=FluentTable.Combo(d,values);plain.Width=260;plain.HorizontalAlignment=HorizontalAlignment.Left;plain.SelectedIndex=1;panel.Children.Add(plain);
            d.SetBody(d.Scroll(panel));d.Show();Pump(d);
            ColorEqual(Part<Border>(primary,"ButtonSurface").Background,d.Accent,"primary actual fill");
            ColorEqual(primary.Foreground,d.OnAccent,"primary text");
            ColorEqual(Part<Border>(ordinary,"ButtonSurface").Background,d.Card,"ordinary actual fill");
            CheckFocusTrigger(ordinary,UIElement.IsKeyboardFocusedProperty,"ButtonSurface");
            CheckFocusTrigger(search,UIElement.IsKeyboardFocusWithinProperty,"InputSurface");
            bool actualFocus=TryKeyboardFocus(d,ordinary);
            if(actualFocus)
            {
                ColorEqual(Part<Border>(ordinary,"ButtonSurface").BorderBrush,d.Accent,"keyboard-focused button actual border");
                Require(TryKeyboardFocus(d,search),"search accepts keyboard focus");
                ColorEqual(Part<Border>(search,"InputSurface").BorderBrush,d.Accent,"keyboard-focused local-style search actual border");
                ColorEqual(Part<Border>(ordinary,"ButtonSurface").BorderBrush,d.BorderBrushSoft,"button loses focus border");
                Require(TryKeyboardFocus(d,edit),"standard editor receives keyboard focus");
                ColorEqual(Part<Border>(edit,"InputSurface").BorderBrush,d.Accent,"keyboard-focused standard editor actual border");
            }
            edit.Select(0,12);Require(edit.SelectedText==LongLabel.Substring(0,12),"editor selection works");
            ColorEqual(edit.SelectionBrush,d.Selected,"editor selected-text fill");ColorEqual(edit.SelectionTextBrush,d.Ink,"editor selected-text foreground");
            ColorEqual(search.SelectionBrush,d.Accent,"search selected-text fill");ColorEqual(search.SelectionTextBrush,d.Card,"search selected-text foreground");
            Require(Part<TextBlock>(check,"CheckMark").Visibility==Visibility.Collapsed,"unchecked mark hidden");
            check.IsChecked=true;Pump(d);ColorEqual(Part<Border>(check,"CheckFrame").Background,d.Accent,"checked actual fill");
            Require(Part<TextBlock>(check,"CheckMark").Visibility==Visibility.Visible,"checked mark visible");
            check.IsEnabled=false;ordinary.IsEnabled=false;edit.IsEnabled=false;Pump(d);
            Require(check.Opacity<=0.55&&ordinary.Opacity<=0.55&&edit.Opacity<=0.6,"disabled controls visibly dimmed");
            ColorEqual(Part<Border>(edit,"InputSurface").Background,d.Card,"disabled editor retains themed surface");
            check.IsEnabled=true;ordinary.IsEnabled=true;edit.IsEnabled=true;
            int changed=-1;choice.Changed+=i=>changed=i;choice.Select(1);Pump(d);
            var choiceButtons=choice.Children.OfType<Button>().ToArray();
            Require(choice.SelectedIndex==1&&changed==1,"choice reports selected option");
            ColorEqual(Part<Border>(choiceButtons[1],"ButtonSurface").Background,d.Accent,"selected choice actual fill");
            ColorEqual(Part<Border>(choiceButtons[0],"ButtonSurface").Background,d.Card,"unselected choice actual fill");
            choice.SetOptionEnabled(0,false);Require(!choiceButtons[0].IsEnabled,"choice disabled state");
            var selectedItem=list.ItemContainerGenerator.ContainerFromIndex(1) as ListBoxItem;
            Require(selectedItem!=null,"actual list item generated");ColorEqual(Part<Border>(selectedItem,"ItemFrame").Background,d.Selected,"selected actual list row");
            CheckCombo(plain,d);Require(Equals(plain.ToolTip,values[1]),"long selected item has full tooltip");
            plain.BringIntoView();Pump(d);plain.IsDropDownOpen=true;Pump(d);
            var popup=Part<Popup>(plain,"PART_Popup");Require(popup.IsOpen,"actual combo popup opened");
            var drop=(Border)popup.Child;ColorEqual(drop.Background,d.Card,"actual dropdown surface");
            var scroll=Visuals<ScrollViewer>(drop).First();Require(scroll.ComputedVerticalScrollBarVisibility==Visibility.Visible,"long choice list exposes vertical scrolling");
            Require(scroll.ActualHeight<=plain.MaxDropDownHeight+2,"dropdown honors height limit");
            var dropBar=Visuals<ScrollBar>(scroll).FirstOrDefault(b=>b.Orientation==Orientation.Vertical&&b.IsVisible);
            Require(dropBar!=null,"actual dropdown scrollbar generated");
            ColorEqual(dropBar.Background,d.Card,"dropdown scrollbar inherits local themed fill");
            ColorEqual(Part<Track>(dropBar,"PART_Track").Thumb.Background,d.BorderBrushSoft,"dropdown actual thumb fill");
            var pick=plain.ItemContainerGenerator.ContainerFromIndex(1) as ComboBoxItem;
            Require(pick!=null&&pick.IsSelected,"selected dropdown row generated");ColorEqual(Part<Border>(pick,"ItemFrame").Background,d.Selected,"selected dropdown actual fill");
            plain.SelectedIndex=2;Pump(d);Require(plain.SelectedItem.Equals(values[2]),"selection updates actual item");
            plain.IsDropDownOpen=false;Pump(d);Require(!popup.IsOpen,"dropdown closes");
            Console.WriteLine("PASS "+Theme(dark)+" — actual button, checkbox, choice, list, selection, long dropdown and disabled visuals; keyboard focus: "+(actualFocus?"executed":"SKIP (runner denied active desktop)"));
        }
        finally{d.Close();}
    }
    public sealed class MatrixRow
    {
        public string Value {get;set;}
        public string Choice {get;set;}
        public bool Active {get;set;}
    }
    private static void CheckDataGridEditing(bool dark)
    {
        var d=new FluentDialog(IntPtr.Zero,"Редактирование таблицы — проверка",640,420,400,320,FluentPaletteFactory.Make(dark));
        try
        {
            var row=new MatrixRow{Value="Исходное значение",Choice="ВК",Active=false};
            var grid=FluentTable.Create(d);var text=FluentTable.TextColumn(d,"Длинное имя системы",nameof(MatrixRow.Value),2,false,145);
            var combo=FluentTable.ComboColumn(d,"Система",nameof(MatrixRow.Choice),new[]{"ВК","Т3","Т4"},1.0);
            var check=FluentTable.CheckColumn(d,nameof(MatrixRow.Active));grid.Columns.Add(text);grid.Columns.Add(combo);grid.Columns.Add(check);
            grid.ItemsSource=new[]{row,new MatrixRow{Value="Вторая строка",Choice="Т3"}};d.SetBody(grid);d.Show();Pump(d);
            grid.SelectedItem=row;grid.CurrentCell=new DataGridCellInfo(row,text);grid.ScrollIntoView(row,text);Pump(d);
            var display=text.GetCellContent(row) as TextBlock;Require(display!=null,"actual grid textual cell");
            var cell=Ancestor<DataGridCell>(display);Require(cell!=null&&cell.IsSelected,"actual selected grid cell");
            ColorEqual(cell.Background,d.Selected,"selected grid actual background");ColorEqual(cell.Foreground,d.Ink,"selected grid foreground");
            Require(grid.BeginEdit(),"DataGrid starts native editing");Pump(d);
            var editor=text.GetCellContent(row) as TextBox;Require(editor!=null,"actual grid editing element generated");
            ColorEqual(Part<Border>(editor,"InputSurface").Background,d.Card,"actual grid editor themed surface");
            editor.Text="Изменённое значение";Require(grid.CommitEdit(DataGridEditingUnit.Cell,true),"native cell commit");
            Require(grid.CommitEdit(DataGridEditingUnit.Row,true),"native row commit");Pump(d);
            Require(row.Value=="Изменённое значение","grid editor updates bound row");
            var comboBox=Visuals<ComboBox>(combo.GetCellContent(row)).FirstOrDefault();var checkBox=Visuals<CheckBox>(check.GetCellContent(row)).FirstOrDefault();
            Require(comboBox!=null&&checkBox!=null,"actual combo and checkbox template cells");
            comboBox.SelectedIndex=2;checkBox.IsChecked=true;Pump(d);
            Require(row.Choice=="Т4"&&row.Active,"native template cells update bound row");
            CheckCombo(comboBox,d);ColorEqual(Part<Border>(checkBox,"CheckFrame").Background,d.Accent,"grid checkbox selected fill");
            Console.WriteLine("PASS "+Theme(dark)+" — DataGrid actual selection, editing, row commit, combo and checkbox binding");
        }
        finally{d.Close();}
    }
    private static void CheckNativeScroll(bool dark)
    {
        var d=new FluentDialog(IntPtr.Zero,"Нативная прокрутка",480,380,400,320,FluentPaletteFactory.Make(dark));
        try
        {
            var content=new Border{Width=1500,Height=1200,Background=d.Surface};var scroll=d.Scroll(content);
            scroll.HorizontalScrollBarVisibility=ScrollBarVisibility.Auto;d.SetBody(scroll);d.Show();Pump(d);
            Require(scroll.ComputedVerticalScrollBarVisibility==Visibility.Visible&&scroll.ComputedHorizontalScrollBarVisibility==Visibility.Visible,"both scrollbars visible for oversized content");
            var bars=Visuals<ScrollBar>(scroll).Where(b=>b.IsVisible).ToArray();
            var vertical=bars.First(b=>b.Orientation==Orientation.Vertical);var horizontal=bars.First(b=>b.Orientation==Orientation.Horizontal);
            Require(Math.Abs(vertical.ActualWidth-12)<=1.5&&Math.Abs(horizontal.ActualHeight-12)<=1.5,"native scrollbar thickness");
            var v=Part<Track>(vertical,"PART_Track");var h=Part<Track>(horizontal,"PART_Track");
            Require(v.IsDirectionReversed&&!h.IsDirectionReversed,"vertical/horizontal track direction");
            Require(v.DecreaseRepeatButton.Command==ScrollBar.PageUpCommand&&v.IncreaseRepeatButton.Command==ScrollBar.PageDownCommand,"native vertical page commands");
            Require(h.DecreaseRepeatButton.Command==ScrollBar.PageLeftCommand&&h.IncreaseRepeatButton.Command==ScrollBar.PageRightCommand,"native horizontal page commands");
            ColorEqual(vertical.Background,d.Card,"vertical scrollbar fill");ColorEqual(horizontal.Background,d.Card,"horizontal scrollbar fill");
            ColorEqual(v.Thumb.Background,d.BorderBrushSoft,"actual scrollbar thumb fill");
            scroll.ScrollToVerticalOffset(240);scroll.ScrollToHorizontalOffset(180);Pump(d);
            Require(Math.Abs(scroll.VerticalOffset-240)<2&&Math.Abs(scroll.HorizontalOffset-180)<2,"native scrolling reaches requested offsets");
            Require(Math.Abs(v.Value-vertical.Value)<2&&Math.Abs(h.Value-horizontal.Value)<2,"track follows actual scrollbar values");
            scroll.ScrollToEnd();Pump(d);Require(Math.Abs(scroll.VerticalOffset-scroll.ScrollableHeight)<2,"scroll reaches vertical end");
            Console.WriteLine("PASS "+Theme(dark)+" — native horizontal/vertical scrollbars, track, page commands and actual movement");
        }
        finally{d.Close();}
    }
    private static void CheckDialogLayoutMatrix(bool dark,double scale)
    {
        // Actual logical WPF layout at the dialog's minimum size. The synthetic
        // transform scales content while keeping the equivalent logical viewport;
        // this is not Windows per-monitor DPI, a screenshot, or Revit acceptance.
        var d=new FluentDialog(IntPtr.Zero,LongLabel,420*scale,340*scale,420*scale,340*scale,FluentPaletteFactory.Make(dark));
        try
        {
            var frame=(Border)d.Content;frame.LayoutTransform=new ScaleTransform(scale,scale);
            var shell=(DockPanel)frame.Child;var body=new DockPanel{LastChildFill=true};
            var top=new StackPanel();var check=d.Check(LongLabel,true);check.Width=215;check.HorizontalAlignment=HorizontalAlignment.Left;top.Children.Add(check);
            for(int i=0;i<9;i++)top.Children.Add(d.Text("Дополнительная настройка модели № "+i));
            var upper=d.ScrollSection(top,body,0.31);DockPanel.SetDock(upper,Dock.Top);body.Children.Add(upper);
            var bottom=new StackPanel();bottom.Children.Add(d.Text(LongLabel));bottom.Children.Add(new FluentChoice(d,new[]{"Проверить связанные модели","Настроить фильтры","Показать результаты"},0));
            var lower=d.ScrollSection(bottom,body,0.28);DockPanel.SetDock(lower,Dock.Bottom);body.Children.Add(lower);
            var grid=FluentTable.Create(d);grid.ItemsSource=new[]{new MatrixRow{Value=LongLabel}};
            grid.Columns.Add(FluentTable.TextColumn(d,"Данные модели",nameof(MatrixRow.Value),1,true,90));body.Children.Add(grid);
            d.SetBody(body);d.SetActions("Сохранить и продолжить",()=>true);d.Show();Pump(d);
            var header=shell.Children.OfType<DockPanel>().First();var footer=shell.Children.OfType<WrapPanel>().Single();
            var actions=footer.Children.OfType<Button>().ToArray();var headerButtons=Visuals<Button>(header).ToArray();
            Require(actions.Length==2&&actions.Any(b=>b.IsDefault)&&actions.Any(b=>b.IsCancel),"default/cancel footer actions exist");
            Require(headerButtons.Length==3,"window chrome keeps three actions");
            foreach(var button in actions){Within(button,footer,"footer "+button.Content);Require(button.IsEnabled&&button.ActualHeight>=29,"footer usable height");}
            foreach(var button in headerButtons)Within(button,header,"caption "+button.Content);
            var caption=header.Children.OfType<TextBlock>().Single();Within(caption,header,"long window caption");
            Require(caption.TextTrimming==TextTrimming.CharacterEllipsis&&Equals(caption.ToolTip,LongLabel),"long caption keeps full text available without overlap");
            foreach(var button in headerButtons)Separate(caption,button,header,"title and chrome action");
            Separate(actions[0],actions[1],footer,"footer actions");
            Within(header,shell,"header");Within(footer,shell,"footer");Within(body,shell,"dialog body");
            Separate(header,body,shell,"header and body");Separate(footer,body,shell,"footer and body");
            Require(body.ActualWidth>=320&&grid.ActualHeight>45,"finite data grid viewport at minimum dimensions");
            Require(upper.ExtentHeight>upper.ViewportHeight&&lower.ExtentHeight>lower.ViewportHeight,"both dense sections independently scroll");
            Require(((TextBlock)check.Content).ActualHeight>30,"long Russian checkbox wraps");
            upper.ScrollToEnd();lower.ScrollToEnd();Pump(d);
            Require(upper.VerticalOffset>0&&lower.VerticalOffset>0,"lower controls reachable by independent scrolling");
            foreach(var button in actions)Within(button,footer,"footer after scrolling "+button.Content);
            Console.WriteLine("PASS "+Theme(dark)+" — minimum-size layout, caption/footer geometry, table viewport, long labels and scrolling; synthetic content transform "+scale.ToString("0.00",System.Globalization.CultureInfo.InvariantCulture)+" (not OS DPI)");
        }
        finally{d.Close();}
    }
    private static void Invoke(Button button)
    {
        var provider=(IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke);
        Require(provider!=null,"native button invoke provider");provider.Invoke();
    }
    private static void CheckModalFooter(bool dark)
    {
        // Schedule actual WPF automation after Loaded. Keep modal test bounded
        // and surface exceptions without leaving the modal dispatcher blocked.
        var d=new FluentDialog(IntPtr.Zero,"Проверка подтверждения",420,320,400,300,FluentPaletteFactory.Make(dark));
        int commits=0;Exception failure=null;
        d.SetBody(d.Text("Сначала проверка отклоняет сохранение, затем разрешает."));d.SetActions("Применить",()=>++commits==2);
        d.Loaded+=(s,e)=>d.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
            try
            {
                var ok=Visuals<Button>(d).Single(b=>b.IsDefault);Invoke(ok);Pump(d);
                Require(commits==1&&d.IsVisible,"action validation keeps dialog open");Invoke(ok);Pump(d);
                Require(commits==2&&!d.IsVisible,"successful action closes modal dialog");
            }
            catch(Exception ex){failure=ex;if(d.IsVisible)d.Close();}
        }));
        var result=d.ShowDialog();if(failure!=null)throw failure;
        Require(result==true&&commits==2,"native modal result accepted only once validated");
        var cancel=new FluentDialog(IntPtr.Zero,"Проверка отмены",420,320,400,300,FluentPaletteFactory.Make(dark));
        bool committed=false;cancel.SetBody(cancel.Text("Отмена не вызывает сохранение."));cancel.SetActions("Применить",()=>{committed=true;return true;});
        cancel.Loaded+=(s,e)=>cancel.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
            try{Invoke(Visuals<Button>(cancel).Single(b=>b.IsCancel));Pump(cancel);Require(!cancel.IsVisible,"native cancel action closes modal");}
            catch(Exception ex){failure=ex;if(cancel.IsVisible)cancel.Close();}
        }));
        var cancelled=cancel.ShowDialog();if(failure!=null)throw failure;
        Require(cancelled!=true&&!committed,"native cancel leaves data unchanged");
        Console.WriteLine("PASS "+Theme(dark)+" — actual modal footer automation, validation, acceptance and cancel");
    }
}
