using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace VKiPT.Utilities
{
    /// <summary>
    /// Панель «Фильтры и видимость». Сверху — вкладки «Модель» / «Связи»; ниже — режимы и разделы, поиск,
    /// список: включённые на виде элементы подсвечены, щелчок — включить/выключить. Те же правила устойчивости, что у панели задач:
    /// стандартные элементы WPF, обновление только отложенно (не во время стыковки), каждый обработчик защищён.
    /// </summary>
    internal sealed class VisPaneView : Grid
    {
        readonly VisApp _svc;
        readonly Brush _bg, _fg, _fg2, _on, _onText, _tabOn, _red;
        readonly PaneButton _tabLinks, _tabModel, _settings, _legacy;
        VisSettings _vs = VisSettings.Load();
        readonly PanePalette _pal;
        readonly WrapPanel _sub;
        readonly TextBox _search;
        readonly TextBlock _banner;
        readonly Button _bulkOn,_bulkOff;
        long[] _bulkIds=Array.Empty<long>();
        int _bulkGroup;
        readonly Panel _items;
        readonly bool _strip, _full;
        readonly double _maxWidth, _maxHeight;
        readonly ScrollViewer _scroll;
        readonly Brush _stripBorder;
        readonly DispatcherTimer _debounce;
        VisSnapshot _snap = new VisSnapshot();
        int _tab;             // 0 — связи, 1 — модель
        int _linkMode;        // 0 — рабочие наборы основной модели, 1 — связанные файлы
        int _section;         // 0 — элементы, 1 — аннотации, 2 — фильтры
        bool _detached, _actionPending;
        string _message;

        void Safe(Action a, string where)
        {
            if (_detached) return;
            try { a(); } catch (Exception ex) { CrashLog.Write(ex, "видимость (панель): " + where); }
        }

        public VisPaneView(VisApp svc, bool dark, bool strip=false, bool full=false, double maxWidth=350, double maxHeight=280,
            Brush surface=null,Brush ink=null,Brush muted=null,Brush accent=null,Brush selected=null,Brush border=null)
        {
            _svc = svc; _strip=strip; _full=full; _maxWidth=maxWidth; _maxHeight=maxHeight; _stripBorder=border;
            _pal = PanePalette.Make(dark);
            _bg = _pal.Bg; _fg = _pal.Text; _fg2 = _pal.Text2; _red = _pal.Red;
            _on = _pal.Sel; _onText = _pal.SelText; _tabOn = _pal.Accent;
            if(strip){_bg=surface;_fg=ink;_fg2=muted;_on=selected;_onText=ink;_tabOn=accent;SetValue(System.Windows.Documents.TextElement.FontFamilyProperty,new FontFamily("Segoe UI"));SetValue(System.Windows.Documents.TextElement.FontSizeProperty,12.0);}
            Background = _bg; ClipToBounds=true;
            for (int i = 0; i < 4; i++) RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // вкладки и настройки
            // Construct once; wrap controls rather than clip them on narrow docked panes.
            var top = new WrapPanel { Margin = new Thickness(6, 6, 6, 2) };
            _tabLinks = TabButton("Связи", () => { _tab = 0; Render(); });
            _tabModel = TabButton("Модель", () => { _tab = 1; Render(); });
            _settings = new PaneButton("⚙", _pal, "Настройки: имена связей и состав списков")
            { Padding = new Thickness(8, 3, 8, 3) };
            _legacy=new PaneButton("Исходный вид",_pal,"Вернуться из временного вида старой версии, не удаляя копию");
            _legacy.Visibility=Visibility.Collapsed;
            _legacy.Click+=()=>Safe(()=>_svc.Do(_snap,VisApp.ReturnFromLegacyView),"исходный вид");
            _settings.Click += () => Safe(() => Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { if (!_detached) Safe(OpenSettings, "настройки"); })), "настройки");
            top.Children.Add(_tabModel); top.Children.Add(_tabLinks); top.Children.Add(_settings);
            top.Children.Add(TabButton("⟳", RequestRefresh)); top.Children.Add(_legacy);
            Grid.SetRow(top, 0); Children.Add(top);
            if(strip)top.Visibility=Visibility.Collapsed;

            _sub = new WrapPanel { Margin = new Thickness(6, 2, 6, 2) };
            Grid.SetRow(_sub, 1); Children.Add(_sub);
            if(strip)_sub.Visibility=Visibility.Collapsed;

            var row2 = new StackPanel { Margin = new Thickness(6, 2, 6, 2) };
            _search = _pal.SearchBox("Поиск по короткому, полному имени или рабочему набору");
            if(strip)StripFluentStyle.StyleSearch(_search,_bg,_fg,_stripBorder,_tabOn);
            _search.TextChanged += (s, e) => Safe(RenderList, "поиск");
            _banner = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 4, 2, 2), Foreground = _fg2 };
            row2.Children.Add(_search); row2.Children.Add(_banner);
            Grid.SetRow(row2, 2); Children.Add(row2);
            var bulk=new WrapPanel{Margin=new Thickness(6,0,6,2)};
            _bulkOn=BulkButton("ВКЛ все",true);
            _bulkOff=BulkButton("ВЫКЛ все",false);
            bulk.Children.Add(_bulkOn);bulk.Children.Add(_bulkOff);
            Grid.SetRow(bulk,3);Children.Add(bulk);

            _items = strip&&full?(Panel)new Grid():new StackPanel();
            _items.Margin=new Thickness(4,2,4,4);
            _scroll = new ScrollViewer { Content = _items, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            if(strip)FluentScroll.Apply(_scroll,_bg,_stripBorder,_tabOn);
            Grid.SetRow(_scroll, 4); Children.Add(_scroll);
            if(strip){Width=Math.Min(350,maxWidth);MaxHeight=maxHeight;Height=double.NaN;RowDefinitions[4].Height=GridLength.Auto;_scroll.MaxHeight=Math.Max(80,maxHeight-142);}

            _debounce = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(350) };
            _debounce.Tick += (s, e) => Safe(() => { _debounce.Stop(); if (!_detached && IsLoaded && IsVisible) _svc.Refresh(); }, "обновление");

            // Revit can unload/reload the child view while rehosting. Refresh only
            // after WPF has completed the new visual attachment.
            Loaded += (s, e) => {if(!_strip)ScheduleRefresh();};
            Unloaded += (s, e) =>
            {
                _debounce.Stop();
            };
            IsVisibleChanged += (s, e) =>
            {
                if (IsVisible&&!_strip) ScheduleRefresh();
                else _debounce.Stop();
            };
            Render();
        }

        Button BulkButton(string text,bool visible)
        {
            var b=new Button{Content=text,Foreground=_fg,Background=_bg,BorderBrush=_stripBorder??_pal.Border,
                BorderThickness=new Thickness(1),Padding=new Thickness(8,3,8,3),Margin=new Thickness(2),
                MinHeight=26,Cursor=Cursors.Hand,Template=StripFluentStyle.ButtonTemplate(_tabOn),IsEnabled=false};
            b.Click+=(s,e)=>Safe(()=>{
                if(_actionPending||_bulkIds.Length==0)return;
                var expected=_snap;var ids=_bulkIds.ToArray();int group=_bulkGroup;
                RunAction(expected,app=>VisApp.SetGroupVisibility(app,expected,group,ids,visible));
            },text);
            return b;
        }
        void BulkItems(int group,IEnumerable<VisItem> items,bool enabled=true)
        {
            _bulkGroup=group;
            _bulkIds=items.Select(x=>x.Id).Distinct().ToArray();
            _bulkOn.IsEnabled=_bulkOff.IsEnabled=enabled&&!_actionPending&&_snap.ViewOk&&_bulkIds.Length>0;
            _bulkOn.ToolTip=_bulkOff.ToolTip="Все пункты текущего списка ("+_bulkIds.Length+"), с учётом поиска и настроек. Только на текущем виде.";
        }

        PaneButton TabButton(string text, Action a)
        {
            var b = new PaneButton(text, _pal) { Padding = new Thickness(14, 4, 14, 4) };
            b.Click += () => Safe(a, text);
            return b;
        }

        internal void SelectStripGroup(int group)
        {
            if(group>=0&&group<=2){_tab=1;_section=group;}
            else {_tab=0;_linkMode=group==4?0:1;}
            if(_strip && _tab==0) Width=Math.Min(_maxWidth,600);
            Render();
        }
        internal void SeedStrip(VisSnapshot snap){_snap=snap??new VisSnapshot{Problem="Обновление вида…"};Render();}
        internal void ReloadSettings(){_vs=VisSettings.Load();RenderList();}
        public void Detach()
        {
            _detached = true;
            try { _debounce.Stop(); } catch { }
        }

        /// <summary>Выполнить в интерфейсном потоке панели (из внешнего события Revit).</summary>
        public void Post(Action a)
        {
            if (_detached) return;
            try { Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { if (!_detached) Safe(a, "показ"); })); } catch { }
        }

        void ScheduleRefresh()
        {
            if (_detached) return;
            try
            {
                Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
                {
                    if (!_detached && IsLoaded && IsVisible) RequestRefresh();
                }));
            }
            catch { }
        }

        /// <summary>Вид сменился или модель изменилась — обновить (не чаще чем раз в 350 мс; скрытая панель — при показе).</summary>
        public void RequestRefresh()
        {
            if (_detached) return;
            try { Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => Safe(() => { if (!_detached) { _debounce.Stop(); _debounce.Start(); } }, "обновление"))); } catch { }
        }

        public void Apply(VisSnapshot snap, string message)
        {
            if (_detached) return;
            _snap = snap ?? new VisSnapshot();
            if (message != null || !_snap.ViewOk) _message = message;
            // Preserve a rejected action's message across the next idle refresh; clear on the next explicit action.
            Render();
        }

        // ------------------------------------------------------------ отображение

        void Render()
        {
            _tabLinks.Active = _tab == 0;
            _tabModel.Active = _tab == 1;
            _legacy.Visibility=_snap.IsTemp?Visibility.Visible:Visibility.Collapsed;

            _sub.Children.Clear();
            if (!_strip && _tab == 0)
            {
                _sub.Children.Add(SubButton("Рабочие наборы", _linkMode == 0, () => { _linkMode = 0; Render(); },
                    "Все пользовательские рабочие наборы основной модели; щелчок — включить/выключить набор на текущем виде"));
                _sub.Children.Add(SubButton("Связанные файлы", _linkMode == 1, () => { _linkMode = 1; Render(); },
                    "Связанные файлы модели; щелчок — показать/скрыть тип связи на текущем виде"));
            }
            else if(!_strip)
            {
                _sub.Children.Add(SubButton("Элементы", _section == 0, () => { _section = 0; Render(); }, "Категории модели"));
                _sub.Children.Add(SubButton("Аннотации", _section == 1, () => { _section = 1; Render(); }, "Категории аннотаций"));
                _sub.Children.Add(SubButton("Фильтры", _section == 2, () => { _section = 2; Render(); }, "Фильтры вида"));
            }

            var lines = new List<string>();
            _banner.ToolTip=string.Join("\n",new[]{"Вид: "+_snap.ViewName,string.IsNullOrEmpty(_snap.Template)?"":"Шаблон: "+_snap.Template+" — может управлять видимостью."}.Where(x=>x.Length>0));
            if(_strip)lines.Add("Вид: "+(string.IsNullOrEmpty(_snap.ViewName)?"—":_snap.ViewName));
            if (!string.IsNullOrEmpty(_snap.Template)) lines.Add("Шаблон: "+_snap.Template+" (может ограничивать видимость).");
            if(_snap.IsTemp)lines.Add("Временный вид старой версии.");
            if (!string.IsNullOrEmpty(_snap.Problem)) lines.Add(_snap.Problem);
            if (_tab == 0 && _linkMode == 0 && _snap.ViewOk && !_snap.Workshared) lines.Add("Модель без рабочих наборов.");
            if (!string.IsNullOrEmpty(_message)) lines.Add(_message);
            if (_actionPending) lines.Add("Применение настройки…");
            _banner.Text = string.Join("\n", lines);
            _banner.Visibility=lines.Count==0?Visibility.Collapsed:Visibility.Visible;
            _banner.Foreground = !string.IsNullOrEmpty(_message) || !string.IsNullOrEmpty(_snap.Problem) ? _red : _fg2;
            RenderList();
        }

        PaneButton SubButton(string text, bool active, Action a, string tip)
        {
            var b = new PaneButton(text, _pal, tip) { Active = active };
            b.Click += () => Safe(a, text);
            return b;
        }

        /// <summary>Окно настроек панели — поверх окна самой панели (откреплённой или пристыкованной).</summary>
        void OpenSettings()
        {
            System.Windows.Forms.IWin32Window owner = null;
            try
            {
                if (PresentationSource.FromVisual(this) is System.Windows.Interop.HwndSource src && src.Handle != IntPtr.Zero)
                {
                    var root = TkWin.GetAncestor(src.Handle, 2);
                    if (root != IntPtr.Zero) owner = new WindowWrapper(root);
                }
            }
            catch { }
            if (VisSettings.ShowDialog(owner, _snap.Links.Select(x => x.Name), _snap.Model.Select(x => x.Name), _snap.Annot.Select(x => x.Name)))
            {
                _vs = VisSettings.Load();
                RenderList();
            }
        }

        void RenderList()
        {
            _items.Children.Clear();
            _items.IsEnabled=!_actionPending;
            BulkItems(-1,Enumerable.Empty<VisItem>(),false);
            if(_items is Grid empty){empty.RowDefinitions.Clear();empty.ColumnDefinitions.Clear();}
            if (!_snap.ViewOk || _detached) return;
            var expected = _snap;
            string q = (_search.Text ?? "").Trim();
            bool Match(string n) => q.Length == 0 || n.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0;

            if (_tab == 0)
            {
                if(_linkMode==0)
                {
                    var worksets=_snap.Worksets.Where(x=>Match(x.Name)).OrderBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ThenBy(x=>x.Id).ToList();
                    BulkItems(4,worksets,_snap.Workshared);
                    bool IsLink(VisItem ws)=>ws.Name.StartsWith("0_Связи",StringComparison.CurrentCultureIgnoreCase);
                    UIElement WorksetItem(VisItem ws)
                    {
                        long id=ws.Id;
                        return Item(ws.Name,"",ws.On,_snap.Workshared,
                            ()=>RunAction(expected,app=>VisApp.ToggleWorkset(app,id,!ws.On)),
                            ws.Name+"\nРабочий набор основной модели"+(ws.Closed?" — закрыт; настройка вида не открывает набор.":""),true);
                    }
                    if(_strip)
                    {
                        var sections=new List<StackPanel>();
                        foreach(var group in worksets.GroupBy(IsLink).OrderByDescending(x=>x.Key))
                        {
                            var section=new StackPanel{Margin=new Thickness(4)};
                            section.Children.Add(new TextBlock{Text=group.Key?"Рабочие наборы связей":"Рабочие наборы модели",Foreground=_fg2,FontWeight=FontWeights.SemiBold,Margin=new Thickness(4,4,4,6),TextWrapping=TextWrapping.Wrap});
                            foreach(var ws in group)section.Children.Add(WorksetItem(ws));
                            sections.Add(section);
                        }
                        if(sections.Count==0)
                        {
                            var section=new StackPanel{Margin=new Thickness(4)};
                            section.Children.Add(Note(_snap.Worksets.Count==0
                                ? (_snap.Workshared?"В основной модели нет пользовательских рабочих наборов.":"Модель не является совместно используемой.")
                                : "Рабочие наборы не найдены."));
                            sections.Add(section);
                        }
                        Width=WorksetStripLayout.Apply(_items,sections,_full,_maxWidth);
                        return;
                    }
                    foreach(var group in worksets.GroupBy(IsLink).OrderByDescending(x=>x.Key))
                    {
                        _items.Children.Add(Note(group.Key?"Рабочие наборы связей":"Рабочие наборы модели"));
                        foreach(var ws in group)_items.Children.Add(WorksetItem(ws));
                    }
                    if(_snap.Worksets.Count==0)
                        _items.Children.Add(Note(_snap.Workshared?"В основной модели нет пользовательских рабочих наборов.":"Модель не является совместно используемой."));
                }
                else
                {
                    var labels=VisLinkNames.Labels(_snap.Links.Select(x=>x.Name),_vs.LinkAliases,_vs.UseShortNames);
                    var links=_snap.Links.Where(x=>!_vs.HiddenLinks.Contains(x.Name)&&
                        (Match(x.Name)||Match(x.WsName)||Match(labels[x.Name])))
                        .OrderBy(x=>labels[x.Name],StringComparer.CurrentCultureIgnoreCase)
                        .ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ThenBy(x=>x.Id).ToList();
                    BulkItems(3,links);
                    foreach(var it in links)
                    {
                        string label=labels[it.Name];
                        string details=it.Name+(string.IsNullOrEmpty(it.WsName)?"":"\n"+it.WsName);
                        long id=it.Id;
                        _items.Children.Add(Item(label,"",it.On,true,
                            ()=>RunAction(expected,app=>VisApp.ToggleLink(app,id,!it.On)),details,true));
                    }
                    if(_snap.Links.Count==0)_items.Children.Add(Note("Связанных файлов в модели нет."));
                }
            }
            else
            {
                var list = _section == 0 ? _snap.Model : _section == 1 ? _snap.Annot : _snap.Filters;
                var hidden = _section == 0 ? _vs.HiddenModel : _section == 1 ? _vs.HiddenAnnot : null;
                var rows=list.Where(x=>(hidden==null||!hidden.Contains(x.Name))&&Match(x.Name))
                    .OrderBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ThenBy(x=>x.Id).ToList();
                BulkItems(_section,rows);
                foreach(var it in rows)
                {
                    long id = it.Id;
                    _items.Children.Add(Item(it.Name, "", it.On, true, _section == 2
                        ? (Action)(() => RunAction(expected, app => VisApp.ToggleFilter(app, id)))
                        : () => RunAction(expected, app => VisApp.ToggleCategory(app, id))));
                }
                if (list.Count == 0) _items.Children.Add(Note(_section == 2 ? "На виде нет фильтров." : "Нет категорий."));
            }
            if(_strip&&_full&&_items is Grid grid)
            {
                int rows=Math.Max(1,(int)((_maxHeight-142)/26));
                int cellWidth=_tab==0?560:230;
                int cols=_tab==0&&_linkMode==0?1:Math.Max(1,Math.Min(5,Math.Min((int)(_maxWidth/cellWidth),(int)Math.Ceiling(_items.Children.Count/(double)rows))));
                ColumnMajorLayout.Apply(grid,cols);
                Width=Math.Min(_maxWidth,Math.Max(300,cols*cellWidth));
            }
        }

        void RunAction(VisSnapshot expected, Func<Autodesk.Revit.UI.UIApplication,string> action)
        {
            if (_detached || _actionPending) return;
            _actionPending=true;_message=null;_items.IsEnabled=false;
            _bulkOn.IsEnabled=_bulkOff.IsEnabled=false;
            _svc.Do(expected,action,message=>Post(()=>{
                _actionPending=false;_message=message;Render();
            }));
        }

        UIElement Note(string text) => new TextBlock { Text = text, Foreground = _fg2, Margin = new Thickness(6, 6, 6, 6), TextWrapping = TextWrapping.Wrap };

        /// <summary>Строка списка: включённое подсвечено; щелчок — переключить.</summary>
        UIElement Item(string name, string sub, bool on, bool enabled, Action toggle,string details=null,bool compact=false)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = name, TextWrapping = compact||_strip?TextWrapping.NoWrap:TextWrapping.Wrap, TextTrimming=compact||_strip?TextTrimming.CharacterEllipsis:TextTrimming.None, Foreground = on ? _onText : _fg2, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal });
            if (!string.IsNullOrEmpty(sub))
                sp.Children.Add(new TextBlock { Text = sub, FontSize = 11, TextWrapping = TextWrapping.Wrap, Foreground = on ? _onText : _fg2 });
            var b = new Border
            {
                Child = sp, Background = on ? _on : Brushes.Transparent, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 1, 0, 1),
                CornerRadius = new CornerRadius(3), Cursor = enabled ? Cursors.Hand : Cursors.Arrow,
                ToolTip = (details??name)+(enabled?"\n"+(on ? "Включено на виде — щелчок, чтобы выключить" : "Выключено на виде — щелчок, чтобы включить"):"")
            };
            if(_strip)
            {
                if(compact)b.MinHeight=24;else b.Height=24;
                b.Padding=new Thickness(6,2,6,2);b.Margin=new Thickness(1);
                b.BorderBrush=_stripBorder;b.BorderThickness=new Thickness(1);b.CornerRadius=StripFluentStyle.ControlRadius;
                sp.Children.Clear();
                sp.Children.Add(new TextBlock{Text=(on?"✓  ":"○  ")+name,Foreground=enabled?_fg:_fg2,
                    TextTrimming=compact?TextTrimming.None:TextTrimming.CharacterEllipsis,
                    TextWrapping=compact?TextWrapping.Wrap:TextWrapping.NoWrap,VerticalAlignment=VerticalAlignment.Center});
            }
            if (enabled)
                b.PreviewMouseLeftButtonDown += (s, e) =>      // по нажатию: в откреплённой панели отпускание мыши перехватывает Revit
                {
                    e.Handled = true;
                    if (!_detached) Safe(() => { _message = null; toggle(); }, "переключение");
                };
            return b;
        }
    }
}
