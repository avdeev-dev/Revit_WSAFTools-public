using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace VKiPT.Utilities
{
    // Owned modal window; no global WPF resources or changes to Revit's visual tree.
    internal sealed class FluentDialog : Window
    {
        internal readonly Brush Surface, Card, Ink, Muted, BorderBrushSoft, Accent, Selected, OnAccent, Alternate;
        private readonly DockPanel root;
        private readonly WrapPanel footer;
        private UIElement body;

        internal FluentDialog(IntPtr owner,string title,double width,double height,double minWidth,double minHeight)
            : this(owner,title,width,height,minWidth,minHeight,FluentPaletteFactory.Make(FluentTheme.RevitDark())) { }

        internal FluentDialog(IntPtr owner,string title,double width,double height,double minWidth,double minHeight,FluentPalette p)
        {
            Brush B(System.Drawing.Color c)=>StripFluentStyle.BrushOf(c);
            bool hc=SystemParameters.HighContrast;
            Surface=hc?SystemColors.WindowBrush:B(p.Bg);
            Card=hc?SystemColors.WindowBrush:B(p.Card);
            Ink=hc?SystemColors.WindowTextBrush:B(p.Text);
            Muted=hc?SystemColors.WindowTextBrush:B(p.Text2);
            BorderBrushSoft=hc?SystemColors.WindowTextBrush:B(p.Border);
            Accent=hc?SystemColors.HighlightBrush:B(p.Accent);
            Selected=hc?SystemColors.HighlightBrush:B(p.Sel);
            OnAccent=hc?SystemColors.HighlightTextBrush:B(p.OnAccent);
            Alternate=hc?SystemColors.WindowBrush:B(p.Alt);
            FluentTable.ApplyDialogResources(this);
            Title=title;Width=width;Height=height;MinWidth=minWidth;MinHeight=minHeight;
            ShowInTaskbar=false;WindowStartupLocation=owner==IntPtr.Zero?WindowStartupLocation.CenterScreen:WindowStartupLocation.CenterOwner;
            if(owner!=IntPtr.Zero)new WindowInteropHelper(this).Owner=owner;
            FontFamily=new FontFamily("Segoe UI");FontSize=13;Background=Surface;Foreground=Ink;
            UseLayoutRounding=true;SnapsToDevicePixels=true;
            WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.CanResize;
            WindowChrome.SetWindowChrome(this,new WindowChrome{CaptionHeight=38,ResizeBorderThickness=new Thickness(6),GlassFrameThickness=new Thickness(0),CornerRadius=new CornerRadius(0),UseAeroCaptionButtons=false});
            root=new DockPanel{LastChildFill=true};
            Content=new Border{Child=root,Background=Surface,BorderBrush=BorderBrushSoft,BorderThickness=new Thickness(1)};
            var header=new DockPanel{Height=38,Background=Card,LastChildFill=true};
            DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
            var buttons=new StackPanel{Orientation=Orientation.Horizontal};
            DockPanel.SetDock(buttons,Dock.Right);header.Children.Add(buttons);
            Button Caption(string glyph,string tip,Action click)
            {
                var b=MakeButton(glyph,false);b.Width=42;b.MinWidth=42;b.Height=32;b.Padding=new Thickness(0);b.Margin=new Thickness(0,2,2,2);
                b.ToolTip=tip;System.Windows.Automation.AutomationProperties.SetName(b,tip);
                WindowChrome.SetIsHitTestVisibleInChrome(b,true);
                b.Click+=(s,e)=>click();buttons.Children.Add(b);return b;
            }
            Caption("—","Свернуть",()=>SystemCommands.MinimizeWindow(this));
            var max=Caption("□","Развернуть или восстановить",()=>{if(WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(this);else SystemCommands.MaximizeWindow(this);});
            StateChanged+=(s,e)=>max.Content=WindowState==WindowState.Maximized?"❐":"□";
            Caption("×","Закрыть",()=>Close());
            var caption=Text(title,14,Ink);caption.FontWeight=FontWeights.SemiBold;caption.Margin=new Thickness(12,0,8,0);caption.VerticalAlignment=VerticalAlignment.Center;caption.TextWrapping=TextWrapping.NoWrap;caption.TextTrimming=TextTrimming.CharacterEllipsis;
            caption.ToolTip=title;header.Children.Add(caption);
            footer=new WrapPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(12,6,12,12),Visibility=Visibility.Collapsed};
            DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        }
        internal TextBlock Text(string text,double size=13,Brush brush=null)=>new TextBlock{Text=text??"",FontSize=size,Foreground=brush??Ink,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
        internal Button MakeButton(string text,bool primary=false)
        {
            var b=new Button{Content=text,MinHeight=30,MinWidth=72,Padding=new Thickness(12,4,12,4),Margin=new Thickness(3),Foreground=primary?OnAccent:Ink,Background=primary?Accent:Card,BorderBrush=primary?Accent:BorderBrushSoft,BorderThickness=new Thickness(1),Cursor=System.Windows.Input.Cursors.Hand};
            b.Template=StripFluentStyle.ButtonTemplate(Accent);return b;
        }
        internal CheckBox Check(string text,bool value)
        {
            // A horizontal StackPanel gives its children unbounded width. Use a last-child-fill
            // DockPanel so even long Russian labels/family names can actually wrap.
            var cb=new CheckBox{Content=Text(text),IsChecked=value,Foreground=Ink,Margin=new Thickness(4,5,4,5),VerticalContentAlignment=VerticalAlignment.Center};
            if(!string.IsNullOrEmpty(text)){cb.ToolTip=Text(text);System.Windows.Automation.AutomationProperties.SetName(cb,text);}
            var panel=new FrameworkElementFactory(typeof(DockPanel));panel.SetValue(DockPanel.LastChildFillProperty,true);
            var frame=new FrameworkElementFactory(typeof(Border),"CheckFrame");frame.SetValue(Border.WidthProperty,18.0);frame.SetValue(Border.HeightProperty,18.0);frame.SetValue(Border.CornerRadiusProperty,new CornerRadius(4));frame.SetValue(Border.BackgroundProperty,Card);frame.SetValue(Border.BorderBrushProperty,BorderBrushSoft);frame.SetValue(Border.BorderThicknessProperty,new Thickness(1));frame.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
            var mark=new FrameworkElementFactory(typeof(TextBlock),"CheckMark");mark.SetValue(TextBlock.TextProperty,"✓");mark.SetValue(TextBlock.ForegroundProperty,OnAccent);mark.SetValue(TextBlock.FontWeightProperty,FontWeights.SemiBold);mark.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);mark.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);mark.SetValue(UIElement.VisibilityProperty,Visibility.Collapsed);frame.AppendChild(mark);frame.SetValue(DockPanel.DockProperty,Dock.Left);panel.AppendChild(frame);
            var content=new FrameworkElementFactory(typeof(ContentPresenter));content.SetValue(FrameworkElement.MarginProperty,new Thickness(7,0,0,0));content.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);panel.AppendChild(content);
            var template=new ControlTemplate(typeof(CheckBox)){VisualTree=panel};
            var checkedTrigger=new Trigger{Property=ToggleButton.IsCheckedProperty,Value=true};checkedTrigger.Setters.Add(new Setter(Border.BackgroundProperty,Accent,"CheckFrame"));checkedTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty,Visibility.Visible,"CheckMark"));template.Triggers.Add(checkedTrigger);
            var focus=new Trigger{Property=UIElement.IsKeyboardFocusWithinProperty,Value=true};focus.Setters.Add(new Setter(Border.BorderBrushProperty,Accent,"CheckFrame"));focus.Setters.Add(new Setter(Border.BorderThicknessProperty,new Thickness(2),"CheckFrame"));template.Triggers.Add(focus);
            var disabled=new Trigger{Property=UIElement.IsEnabledProperty,Value=false};disabled.Setters.Add(new Setter(UIElement.OpacityProperty,0.5));template.Triggers.Add(disabled);cb.Template=template;
            return cb;
        }
        internal TextBox Edit(string text,int limit)
        {
            var tb=new TextBox{Text=text??"",MaxLength=limit,MinHeight=30,VerticalContentAlignment=VerticalAlignment.Center};
            tb.Style=FluentTable.TextBoxStyle(this);return tb;
        }
        internal Border Panel(UIElement child)=>new Border{Child=child,Background=Card,BorderBrush=BorderBrushSoft,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(8),Padding=new Thickness(10),Margin=new Thickness(3)};
        internal ScrollViewer Scroll(UIElement child)=>FluentScroll.Create(child,Card,BorderBrushSoft,Accent);
        // Bound only the busy top/bottom sections, not their data grids. A ScrollViewer
        // around an entire DockPanel would disable its finite-height table viewport.
        internal ScrollViewer ScrollSection(UIElement child,FrameworkElement container,double fraction)
        {
            var scroll=Scroll(child);
            fraction=Math.Max(0.1,Math.Min(0.8,fraction));
            void Update(double height){scroll.MaxHeight=Math.Max(1,height*fraction);}
            Update(container.ActualHeight>0?container.ActualHeight:Math.Max(1,Height-90));
            container.SizeChanged+=(s,e)=>Update(e.NewSize.Height);
            return scroll;
        }
        internal void SetBody(UIElement element)
        {
            if(body!=null)root.Children.Remove(body);
            body=new Border{Child=element,Padding=new Thickness(12,10,12,4)};root.Children.Add(body);
        }
        internal void SetActions(string save,Func<bool> commit)
        {
            footer.Visibility=Visibility.Visible;
            var cancel=MakeButton("Отмена");cancel.IsCancel=true;footer.Children.Add(cancel);
            var ok=MakeButton(save,true);ok.IsDefault=true;ok.Click+=(s,e)=>{if(commit())DialogResult=true;};footer.Children.Add(ok);
        }
    }

    internal sealed class FluentChoice : WrapPanel
    {
        private readonly FluentDialog dialog;
        private readonly Button[] buttons;
        internal int SelectedIndex{get;private set;}
        internal event Action<int> Changed;
        internal FluentChoice(FluentDialog dialog,string[] options,int selected)
        {
            this.dialog=dialog;buttons=new Button[options.Length];
            for(int i=0;i<options.Length;i++){int index=i;var b=dialog.MakeButton(options[i]);b.Click+=(s,e)=>Select(index);buttons[i]=b;Children.Add(b);}
            Select(selected);
        }
        internal void SetLabel(int index,string label)=>buttons[index].Content=label;
        internal void SetOptionEnabled(int index,bool enabled)=>buttons[index].IsEnabled=enabled;
        internal void Select(int selected)
        {
            if(selected<0||selected>=buttons.Length)selected=0;
            SelectedIndex=selected;
            for(int i=0;i<buttons.Length;i++){buttons[i].Background=i==selected?dialog.Accent:dialog.Card;buttons[i].Foreground=i==selected?dialog.OnAccent:dialog.Ink;}
            Changed?.Invoke(selected);
        }
    }
}
