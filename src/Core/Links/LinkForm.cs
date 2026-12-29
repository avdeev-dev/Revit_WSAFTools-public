using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using DB=Autodesk.Revit.DB;
using UIDocument=Autodesk.Revit.UI.UIDocument;

namespace VKiPT.Utilities
{
    // Owned modal window; Revit API operations remain synchronous in external-command context.
    internal sealed class LinkForm : IProgressSink
    {
        readonly UIDocument _uidoc;
        readonly DB.Document _doc;
        readonly LinkSettings _s;
        List<LinkInfo> _links;
        readonly List<DB.View> _views;
        readonly HashSet<long> _viewSel=new HashSet<long>();
        HashSet<string> _readLinkNames=new HashSet<string>();
        readonly FluentDialog _window;
        DockPanel _body;
        DataGrid _gridGroups,_gridLinks;
        FluentChoice _viewMode;
        Button _btnViews;
        FluentCheckList _lbGroups,_lbCats,_lbWsGroups,_lbWorksets;
        TextBox _tbPattern,_tbLog;
        TextBlock _lblHidden,_lblWs;
        ProgressBar _bar;
        bool _applyingWorksets,_filling;
        readonly ObservableCollection<GroupDraft> _groups=new ObservableCollection<GroupDraft>();
        readonly ObservableCollection<LinkDraft> _assignments=new ObservableCollection<LinkDraft>();
        readonly ObservableCollection<string> _choices=new ObservableCollection<string>();
        const string Auto="(авто)";
        public enum PendingAction{None,HideInLinks,Reveal}
        public PendingAction Pending{get;private set;}
        public int PendingCount{get;private set;}
        internal LinkForm(UIDocument uidoc,LinkSettings s,IntPtr owner)
        {
            _uidoc=uidoc;_doc=uidoc.Document;_s=s;_views=ViewPicker.GraphicViews(_doc,true);
            _links=LinkService.ReadLinks(_doc,_s);
            _window=new FluentDialog(owner,"Настройки связанных файлов — "+VersionInfo.Full,1100,760,720,560);
            BuildUi();FillGroups();FillLinks();FillGroupLists();
            _window.Loaded+=(o,e)=>OfferExitReveal();
        }
        internal void ShowDialog()=>_window.ShowDialog();
        IntPtr Owner=>new WindowInteropHelper(_window).Handle;
        Button ActionButton(string text,Action action,bool primary=false)
        {
            var b=_window.MakeButton(text,primary);
            b.Click+=(o,e)=>{if(_applyingWorksets)return;try{action();}catch(Exception ex){CrashLog.Write(ex,"связанные файлы: окно");Log("ОШИБКА: "+ex.Message);}};
            return b;
        }
        StackPanel Section(string title)
        {
            var panel=new StackPanel();var heading=_window.Text(title,14);heading.FontWeight=FontWeights.SemiBold;
            heading.Margin=new Thickness(3,0,3,6);panel.Children.Add(heading);return panel;
        }
        Grid Split(UIElement left,UIElement right)
        {
            var grid=new Grid();grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.3,GridUnitType.Star)});
            grid.Children.Add(left);Grid.SetColumn(right,1);grid.Children.Add(right);return grid;
        }
        void BuildUi()
        {
            _body=new DockPanel();
            var tabs=new FluentChoice(_window,new[]{"Видимость на видах","Рабочие наборы","Разделы связей"},0);
            DockPanel.SetDock(tabs,Dock.Top);_body.Children.Add(tabs);
            var bottom=new StackPanel();DockPanel.SetDock(bottom,Dock.Bottom);_body.Children.Add(bottom);
            var log=Section("Журнал операций");_tbLog=_window.Edit("",int.MaxValue);_tbLog.IsReadOnly=true;_tbLog.AcceptsReturn=true;
            _tbLog.TextWrapping=TextWrapping.Wrap;_tbLog.Height=78;_tbLog.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            FluentTable.ThemeResources(_tbLog,_window);log.Children.Add(_tbLog);bottom.Children.Add(_window.Panel(log));
            var footer=new DockPanel{Margin=new Thickness(3)};
            var close=ActionButton("Закрыть",()=>_window.Close(),true);DockPanel.SetDock(close,Dock.Right);footer.Children.Add(close);
            _bar=new ProgressBar{Height=6,Minimum=0,Maximum=1,Foreground=_window.Accent,Background=_window.Alternate,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(5)};footer.Children.Add(_bar);bottom.Children.Add(footer);
            var pages=new[]{BuildViewTab(),BuildWsTab(),BuildGroupsTab()};
            var host=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch,Content=pages[0]};_body.Children.Add(host);
            tabs.Changed+=i=>{if(i!=2){SyncGroups();FillLinks();FillGroupLists();}else{FillLinks();}host.Content=pages[i];};
            _window.SetBody(_body);
            _window.Closing+=(o,e)=>{if(_applyingWorksets){e.Cancel=true;return;}SaveSettings();};
            _window.PreviewKeyDown+=(o,e)=>{if(e.Key==Key.Escape&&!_applyingWorksets){if(Keyboard.FocusedElement is ComboBox cb&&cb.IsDropDownOpen)return;e.Handled=true;_window.Close();}};
            Log($"Связанных файлов: {_links.Count}"+(_links.Any(l=>!l.Loaded)?$" (выгружено: {_links.Count(l=>!l.Loaded)})":"")+".");
        }
        FrameworkElement BuildViewTab()
        {
            var left=Section("Виды");
            _viewMode=new FluentChoice(_window,new[]{"Активный вид","Выбранные виды"},0);left.Children.Add(_viewMode);
            left.Children.Add(_window.Text(_doc.ActiveView?.Name??"—",12,_window.Muted));
            _btnViews=ActionButton("Выбрать виды…",()=>{
                if(ViewPicker.Show(Owner,_views,_viewSel,"Виды для настройки связей"))_viewMode.Select(_viewSel.Count>0?1:0);
                var names=_views.Where(v=>_viewSel.Contains(v.Id.Value)).Select(v=>v.Name).ToList();
                _btnViews.Content=names.Count==0?"Выбрать виды…":names.Count<=2?string.Join(", ",names):$"Выбрано видов: {names.Count}…";
            });left.Children.Add(_btnViews);
            left.Children.Add(ActionButton("Проверить виды",()=>ShowWarnings(LinkService.Check(_doc,TargetViews(),Chosen(),_links,LinkOp.ByHost),false)));
            left.Children.Add(_window.Text("Связи каких разделов",13));
            _lbGroups=new FluentCheckList(_window){MaxHeight=360,MinHeight=90};left.Children.Add(_lbGroups);
            var right=Section("Действия для выбранных разделов и видов");
            Row(right,"Связь целиком",("Скрыть",()=>Run(LinkOp.Hide)),("Показать",()=>Run(LinkOp.Show)));
            Row(right,"Полутона",("Включить",()=>Run(LinkOp.HalftoneOn)),("Выключить",()=>Run(LinkOp.HalftoneOff)));
            Row(right,"Режим",("По основному виду",()=>Run(LinkOp.ByHost)),("Сбросить всё",()=>Run(LinkOp.Reset)));
            right.Children.Add(_window.Text("По связанному виду — имя содержит:",12,_window.Muted));
            _tbPattern=_window.Edit(_s.LinkedViewPattern,int.MaxValue);right.Children.Add(_tbPattern);
            right.Children.Add(ActionButton("Применить",()=>Run(LinkOp.ByLinkView)));
            right.Children.Add(_window.Text("Категории в связях (оси, уровни, линии согласования…)",13));
            _lbCats=new FluentCheckList(_window){MaxHeight=170,MinHeight=80};
            foreach(var c in LinkService.Categories(_doc))_lbCats.Add(c,c.ToString(),_s.CheckedCategories.Contains(c.Name));right.Children.Add(_lbCats);
            Row(right,"Элементы",("Скрыть в связях",HideInLinks),("Показать скрытые",RevealHidden));
            _lblHidden=_window.Text("",12,_window.Muted);right.Children.Add(_lblHidden);
            right.Children.Add(ActionButton("Забыть список",ForgetHidden));
            right.Children.Add(_window.Text("Только активный вид. Скрываются элементы связей отмеченных разделов — основная модель не затрагивается. Окно закроется, и Revit выполнит «Скрыть в виде → Элементы». Видны только показанные на виде элементы (марки и тексты — лишь по связанному виду).",12,_window.Muted));
            UpdateHiddenLabel();return Split(_window.Panel(_window.Scroll(left)),_window.Panel(_window.Scroll(right)));
        }
        void Row(StackPanel parent,string caption,params (string text,Action act)[] actions)
        {
            parent.Children.Add(_window.Text(caption,12,_window.Muted));var row=new WrapPanel();
            foreach(var a in actions)row.Children.Add(ActionButton(a.text,a.act));parent.Children.Add(row);
        }
        FrameworkElement BuildWsTab()
        {
            var root=new DockPanel();
            var note=_window.Text("Рабочие наборы связей открываются и закрываются во всём проекте, не на отдельном виде. Связи перезагружаются; это может занять время.",12,_window.Muted);
            note.Margin=new Thickness(5,3,5,6);DockPanel.SetDock(note,Dock.Top);root.Children.Add(note);
            var left=new DockPanel();
            var read=ActionButton("Прочитать рабочие наборы",ReadWorksets);DockPanel.SetDock(read,Dock.Bottom);left.Children.Add(read);
            var title=_window.Text("Связи каких разделов");DockPanel.SetDock(title,Dock.Top);left.Children.Add(title);
            _lbWsGroups=new FluentCheckList(_window);left.Children.Add(_lbWsGroups);
            var right=new DockPanel();var head=_window.Text("Рабочие наборы (отмечено — открыт)");DockPanel.SetDock(head,Dock.Top);right.Children.Add(head);
            var bottom=new StackPanel();_lblWs=_window.Text("Отметьте разделы и нажмите «Прочитать рабочие наборы».",12,_window.Muted);bottom.Children.Add(_lblWs);
            var row=new WrapPanel();row.Children.Add(ActionButton("Все",()=>_lbWorksets.SetAll(true)));row.Children.Add(ActionButton("Снять",()=>_lbWorksets.SetAll(false)));
            row.Children.Add(ActionButton("Применить (перезагрузить связи)",ApplyWorksets,true));bottom.Children.Add(row);DockPanel.SetDock(bottom,Dock.Bottom);right.Children.Add(bottom);
            _lbWorksets=new FluentCheckList(_window);right.Children.Add(_lbWorksets);
            root.Children.Add(Split(_window.Panel(left),_window.Panel(right)));return root;
        }
        sealed class GroupDraft
        {
            public string Name{get;set;}
            public string Keywords{get;set;}
        }
        sealed class LinkDraft:INotifyPropertyChanged
        {
            internal LinkInfo Link;
            public string Name{get;set;}
            public string Automatic{get;set;}
            private string value;
            public string Override{get=>value;set{if(this.value==value)return;this.value=value;PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(Override)));}}
            public event PropertyChangedEventHandler PropertyChanged;
        }
        FrameworkElement BuildGroupsTab()
        {
            var left=new DockPanel();
            var title=_window.Text("Разделы и ключевые слова (отдельные слова имени файла)",12,_window.Muted);DockPanel.SetDock(title,Dock.Top);left.Children.Add(title);
            var actions=new WrapPanel();
            actions.Children.Add(ActionButton("Добавить раздел",()=>{SyncGroups();_groups.Add(new GroupDraft{Name="Новый",Keywords=""});SyncGroups();FillLinks();}));
            actions.Children.Add(ActionButton("Удалить",()=>{if(_gridGroups.SelectedItem is GroupDraft row){_groups.Remove(row);SyncGroups();FillLinks();}}));
            actions.Children.Add(ActionButton("Обновить распределение",()=>{SyncGroups();FillLinks();}));DockPanel.SetDock(actions,Dock.Bottom);left.Children.Add(actions);
            _gridGroups=FluentTable.Create(_window);_gridGroups.SelectionMode=DataGridSelectionMode.Single;_gridGroups.CanUserSortColumns=false;
            _gridGroups.Columns.Add(FluentTable.TextColumn(_window,"Раздел",nameof(GroupDraft.Name),1,false,80));_gridGroups.Columns.Add(FluentTable.TextColumn(_window,"Ключевые слова",nameof(GroupDraft.Keywords),2,false,140));
            _gridGroups.ItemsSource=_groups;left.Children.Add(_gridGroups);
            var right=new DockPanel();var label=_window.Text("Связанные файлы — распределение по разделам",12,_window.Muted);DockPanel.SetDock(label,Dock.Top);right.Children.Add(label);
            _gridLinks=FluentTable.Create(_window);_gridLinks.CanUserSortColumns=false;
            _gridLinks.Columns.Add(FluentTable.TextColumn(_window,"Связь",nameof(LinkDraft.Name),2,true,140));
            _gridLinks.Columns.Add(FluentTable.TextColumn(_window,"Авто",nameof(LinkDraft.Automatic),1,true,75));
            _gridLinks.Columns.Add(FluentTable.ComboColumn(_window,"Раздел",nameof(LinkDraft.Override),_choices,1.5,110));
            _gridLinks.ItemsSource=_assignments;right.Children.Add(_gridLinks);
            return Split(_window.Panel(left),_window.Panel(right));
        }
        static void Commit(DataGrid g){g.CommitEdit(DataGridEditingUnit.Cell,true);g.CommitEdit(DataGridEditingUnit.Row,true);}
        void FillGroups(){_groups.Clear();foreach(var g in _s.Groups)_groups.Add(new GroupDraft{Name=g.Name,Keywords=g.Keywords});}
        void SyncGroups()
        {
            Commit(_gridGroups);
            _s.Groups=_groups.Select(g=>new LinkGroup{Name=(g.Name??"").Trim(),Keywords=g.Keywords??""}).Where(g=>g.Name.Length>0).ToList();
            foreach(var l in _links)l.Group=_s.GroupOf(l.TypeName,l.Title);
        }
        void FillLinks()
        {
            _filling=true;
            try{
                _assignments.Clear();_choices.Clear();_choices.Add(Auto);
                foreach(var g in _s.Groups)if(!_choices.Contains(g.Name))_choices.Add(g.Name);
                if(!_choices.Contains(LinkSettings.NoGroup))_choices.Add(LinkSettings.NoGroup);
                foreach(var l in _links)
                {
                    string ov=_s.Overrides.TryGetValue(l.TypeName,out var o)&&_choices.Contains(o)?o:Auto;
                    var row=new LinkDraft{Link=l,Name=l.TypeName+(l.Loaded?"":"  (выгружена)"),Automatic=_s.AutoGroup(l.Title),Override=ov};
                    row.PropertyChanged+=(sender,e)=>{if(!_filling)SyncLinks();};_assignments.Add(row);
                }
            }finally{_filling=false;}
        }
        void SyncLinks()
        {
            if(_filling)return;
            foreach(var row in _assignments)
            {
                var l=row.Link;string v=row.Override;
                if(string.IsNullOrEmpty(v)||v==Auto)_s.Overrides.Remove(l.TypeName);else _s.Overrides[l.TypeName]=v;
                l.Group=_s.GroupOf(l.TypeName,l.Title);
            }
            // Reload may replace LinkInfo objects; derive from persisted overrides for current snapshot.
            foreach(var l in _links)l.Group=_s.GroupOf(l.TypeName,l.Title);
        }
        void FillGroupLists()
        {
            foreach(var lb in new[]{_lbGroups,_lbWsGroups})
            {
                var keep=new HashSet<string>(lb.CheckedItems.Cast<string>());if(lb.Count==0)keep.UnionWith(_s.CheckedGroups);
                lb.Clear();
                foreach(var name in _s.Groups.Select(g=>g.Name).Concat(new[]{LinkSettings.NoGroup}))
                {
                    int n=_links.Count(l=>l.Group==name);if(n==0&&name==LinkSettings.NoGroup)continue;
                    lb.Add(name,$"{name}  ({n})",keep.Contains(name));
                }
            }
        }
        void OfferExitReveal()
        {
            var v = _doc.ActiveView;
            bool reveal = false;
            try { reveal = v.IsInTemporaryViewMode(DB.TemporaryViewMode.RevealHiddenElements); } catch { }
            if (!reveal) return;
            if (MessageBox.Show(_window, "На виде включён режим «Показать скрытые элементы». Выключить его?", _window.Title,
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            try { v.DisableTemporaryViewMode(DB.TemporaryViewMode.RevealHiddenElements); }
            catch
            {
                try
                {
                    using (var t = new DB.Transaction(_doc, "Выключить показ скрытых"))
                    { t.Start(); v.DisableTemporaryViewMode(DB.TemporaryViewMode.RevealHiddenElements); t.Commit(); }
                }
                catch (Exception ex) { Log("Не удалось выключить режим: " + ex.Message); }
            }
        }


        List<LinkService.WsInfo> _ws = new List<LinkService.WsInfo>();

        List<LinkInfo> WsLinks()
        {
            var g = new HashSet<string>(_lbWsGroups.CheckedItems.Cast<string>());
            return _links.Where(l => g.Contains(l.Group)).ToList();
        }

        void ReadWorksets()
        {
            var links = WsLinks();
            if (links.Count == 0) { Log("Отметьте разделы со связями."); return; }
            _window.Cursor = Cursors.Wait;
            var log = new List<string>();
            try{_ws = LinkService.ReadWorksets(links, log);_readLinkNames=new HashSet<string>(links.Select(l=>l.TypeName));}
            finally{_window.Cursor = Cursors.Arrow;}
            foreach (var l in log) Log(l);
            _lbWorksets.Clear();
            foreach (var w in _ws)
                _lbWorksets.Add(w.Name,$"{w.Name}   (в связях: {w.Links}, открыт: {w.Open})", w.Open > 0);
            _lblWs.Text = $"Связей: {links.Count}, рабочих наборов: {_ws.Count}. Совпадающие имена объединены.";
        }

        void ApplyWorksets()
        {
            if (_applyingWorksets) return;
            var links = WsLinks();
            if (links.Count == 0 || _ws.Count == 0) { Log("Сначала прочитайте рабочие наборы."); return; }
            if(!_readLinkNames.SetEquals(links.Select(l=>l.TypeName))){Log("Состав связей изменился. Повторно прочитайте рабочие наборы.");return;}
            var open=new HashSet<string>(_lbWorksets.CheckedItems.Cast<string>());
            if (MessageBox.Show(_window, $"Перезагрузить {links.Count} связей, оставив открытыми {open.Count} рабочих наборов?\n" +
                                      "Изменение действует во всём проекте.", _window.Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            _applyingWorksets = true;
            try
            {
                _body.IsEnabled = false; _window.Cursor = Cursors.Wait;
                foreach (var l in LinkService.ApplyWorksets(links, open, this)) Log(l);
                _links = LinkService.ReadLinks(_doc, _s);
                ReadWorksets();
            }
            catch (Exception ex) { Log("ОШИБКА: " + ex.Message); }
            finally
            {
                _applyingWorksets = false;
                _body.IsEnabled=true;_window.Cursor=Cursors.Arrow;_bar.Value=0;
            }
        }


        // ------------------------------------------------------------ выполнение

        List<DB.View> TargetViews() =>
            _viewMode.SelectedIndex==1
                ? _views.Where(v => _viewSel.Contains(v.Id.Value)).ToList()
                : new List<DB.View> { _doc.ActiveView };

        List<LinkInfo> Chosen()
        {
            var g = new HashSet<string>(_lbGroups.CheckedItems.Cast<string>());
            return _links.Where(l => g.Contains(l.Group)).ToList();
        }

        void Run(LinkOp op)
        {
            var links = Chosen();
            var views = TargetViews();
            if (links.Count == 0) { Log("Отметьте разделы со связями."); return; }
            if (views.Count == 0 || views[0] == null || (_viewMode.SelectedIndex==1&&views.Count!=_viewSel.Count)) { Log("Выбранные виды отсутствуют или изменились. Выберите их заново."); return; }
            try{VfScopeGuard.Require(_doc,views);}catch(Exception ex){Log(ex.Message);return;}

            // предупреждения о предопределённых настройках связей
            var warnings = LinkService.Check(_doc, views, links, _links, op);
            warnings.Insert(0,$"Область: {views.Count} выбранных видов/шаблонов; {links.Count} типов, {links.Sum(l=>l.Instances.Count)} экземпляров связей. Настройки меняются у экземпляров на указанных видах, не у типов в модели.");
            warnings.Insert(1,"Виды: "+VfScopeGuard.Excerpt(views.Select(v=>(v.IsTemplate?"[шаблон] ":"")+v.Name),20));
            warnings.Insert(2,"Типы связей и число экземпляров: "+VfScopeGuard.Excerpt(links.Select(l=>l.TypeName+" — "+l.Instances.Count),20));
            if (!ShowWarnings(warnings, false)) return;

            _window.Cursor = Cursors.Wait;
            try
            {
                foreach (var line in LinkService.Apply(_doc, views, links, op, _tbPattern.Text.Trim()))
                    Log(line);
            }
            catch (Exception ex) { Log("ОШИБКА: " + ex.Message); }
            finally { _window.Cursor = Cursors.Arrow; }
        }

        // ------------------------------------------------------------ элементы категорий в связях

        List<HiddenRec> HiddenOnView() => LinkHiddenStore.Load(_doc.ActiveView);

        void UpdateHiddenLabel()
        {
            int n = HiddenOnView().Count;
            _lblHidden.Text = n == 0 ? "Записано скрытых на этом виде: нет" : $"Записано скрытых на этом виде: {n}";
        }

        bool ActiveViewOnlyNote()
        {
            if (_viewMode.SelectedIndex==1)
                return MessageBox.Show(_window, "Скрытие элементов связей пока работает только на активном виде.\nПрименить к активному виду?",
                    _window.Title, MessageBoxButton.OKCancel, MessageBoxImage.Information) == MessageBoxResult.OK;
            return true;
        }

        void HideInLinks()
        {
            var links = Chosen();
            var cats = _lbCats.CheckedItems.Cast<LinkCategory>().ToList();
            if (links.Count == 0) { Log("Отметьте разделы со связями."); return; }
            if (cats.Count == 0) { Log("Отметьте категории."); return; }
            if (!ActiveViewOnlyNote()) return;
            var v = _doc.ActiveView;
            try{VfScopeGuard.Require(_doc,new[]{v});}catch(Exception ex){Log(ex.Message);return;}

            var warnings = LinkService.Check(_doc, new List<DB.View> { v }, links, _links, LinkOp.HideInLinks);
            if (warnings.Count > 0 && !ShowWarnings(warnings, false)) return;

            _window.Cursor = Cursors.Wait;
            var log = new List<string>();
            List<(DB.Reference r, HiddenRec rec)> found;
            try { found = LinkElements.Collect(_doc, v, links, cats, log); }
            finally { _window.Cursor = Cursors.Arrow; }
            foreach (var l in log) Log(l);
            if (found.Count == 0) { Log("На активном виде не найдено видимых элементов отмеченных категорий в выбранных связях."); return; }

            try
            {
                // сначала запоминаем, что скрываем (в самом виде) — чтобы потом вернуть
                if(_doc.ActiveView?.Id!=v.Id)throw new InvalidOperationException("Активный вид изменился. Выберите элементы заново.");
                VfScopeGuard.Require(_doc,new[]{v});
                using (var t = new DB.Transaction(_doc, "Запомнить скрываемые элементы связей"))
                {
                    if(t.Start()!=DB.TransactionStatus.Started)throw new InvalidOperationException("Не удалось записать список скрываемых элементов.");
                    ModelEditSafety.Attach(t);
                    LinkHiddenStore.Save(v, HiddenOnView().Concat(found.Select(f => f.rec)));
                    if(t.Commit()!=DB.TransactionStatus.Committed)throw new InvalidOperationException("Revit отменил запись списка скрываемых элементов.");
                }
                _uidoc.Selection.SetReferences(found.Select(f => f.r).ToList());
            }
            catch (Exception ex) { Log("ОШИБКА: " + ex.Message); return; }

            Pending = PendingAction.HideInLinks;
            PendingCount = found.Count;
            _window.Close();
        }

        void RevealHidden()
        {
            var v = _doc.ActiveView;
            var recs = FilterRecs(HiddenOnView());
            if (recs.Count == 0) { Log("На этом виде нет элементов, скрытых плагином (с учётом отмеченных разделов и категорий)."); return; }
            var log = new List<string>();
            var refs = LinkElements.Rebuild(_doc, recs, log);
            foreach (var l in log) Log(l);
            if (refs.Count == 0) return;
            try
            {
                if (!v.IsInTemporaryViewMode(DB.TemporaryViewMode.RevealHiddenElements))
                {
                    try { v.EnableRevealHiddenMode(); }
                    catch
                    {
                        using (var t = new DB.Transaction(_doc, "Показать скрытые элементы"))
                        { t.Start(); v.EnableRevealHiddenMode(); t.Commit(); }
                    }
                }
                _uidoc.Selection.SetReferences(refs);
            }
            catch (Exception ex) { Log("ОШИБКА: " + ex.Message); return; }

            Pending = PendingAction.Reveal;
            PendingCount = refs.Count;
            _window.Close();
        }

        /// <summary>Записи по отмеченным разделам и категориям (если ничего не отмечено — все).</summary>
        List<HiddenRec> FilterRecs(List<HiddenRec> recs)
        {
            var linkNames = new HashSet<string>(Chosen().Select(l => l.TypeName));
            var catNames = new HashSet<string>(_lbCats.CheckedItems.Cast<LinkCategory>().Select(c => c.Name));
            return recs.Where(r => (linkNames.Count == 0 || linkNames.Contains(r.Link)) &&
                                   (catNames.Count == 0 || catNames.Contains(r.Category))).ToList();
        }

        void ForgetHidden()
        {
            var recs = HiddenOnView();
            var forget = new HashSet<string>(FilterRecs(recs).Select(r => r.Key));
            if (forget.Count == 0) { Log("Список пуст."); return; }
            if (MessageBox.Show(_window, $"Забыть {forget.Count} записей о скрытых элементах на этом виде?\nСами элементы останутся скрытыми.",
                    _window.Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            using (var t = new DB.Transaction(_doc, "Забыть скрытые элементы связей"))
            {
                t.Start();
                LinkHiddenStore.Save(_doc.ActiveView, recs.Where(r => !forget.Contains(r.Key)));
                t.Commit();
            }
            UpdateHiddenLabel();
            Log($"Забыто записей: {forget.Count}.");
        }


        bool ShowWarnings(List<string> warnings,bool offerConvert)
        {
            if(warnings.Count==0){Log("Предупреждений нет.");return true;}
            foreach(var w in warnings)Log("⚠ "+w);
            var d=new FluentDialog(Owner,$"Предупреждения ({warnings.Count})",760,460,420,300);
            var content=new StackPanel();
            foreach(var w in warnings){var t=d.Text("⚠ "+w);t.Margin=new Thickness(4,4,4,4);content.Children.Add(t);}
            d.SetBody(d.Panel(d.Scroll(content)));d.SetActions("Применить",()=>true);return d.ShowDialog()==true;
        }
        void SaveSettings()
        {
            SyncGroups();
            _s.CheckedGroups=new HashSet<string>(_lbGroups.CheckedItems.Cast<string>());
            _s.CheckedCategories=new HashSet<string>(_lbCats.CheckedItems.Cast<LinkCategory>().Select(c=>c.Name));
            _s.LinkedViewPattern=_tbPattern.Text.Trim();_s.Save();
        }
        void Log(string text){_tbLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {text}\r\n");_tbLog.ScrollToEnd();}
        public void Phase(string text,int total){_bar.Maximum=Math.Max(1,total);_bar.Value=0;Pump();}
        public void Report(int current){_bar.Value=Math.Max(0,Math.Min(current,_bar.Maximum));Pump();}
        void Pump()=>_window.Dispatcher.Invoke(DispatcherPriority.Background,new Action(()=>{}));
    }
}
