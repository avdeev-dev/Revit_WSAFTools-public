using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace VKiPT.Utilities
{
    // Modeless, owned WPF editor. All model access remains in TkApp/TasksBridge.
    internal sealed class TkEditorForm
    {
        static readonly string[] Priorities={"Без приоритета","Низкий","Средний","Высокий"};
        static readonly int[] RemCodes={0,180,120,60,30};
        static readonly string[] RemTexts={"Утром в день срока (в 9:00)","За 3 часа","За 2 часа","За 1 час","За 30 минут"};
        readonly TkApp _app;
        readonly string _path;
        readonly bool _shared,_isNew;
        readonly TaskItem _t;
        readonly Action _saved;
        readonly List<string> _users;
        readonly FluentDialog _window;
        bool _closed,_linkPending;
        TextBox _tbTitle,_tbNotes,_tbDate,_tbTags,_tbNewSub,_tbTime,_tbAssignee;
        ComboBox _cmbPri;
        TextBlock _hint,_link,_meta;
        CheckBox[] _rem;
        StackPanel _subs;
        internal event Action Closed;

        internal TkEditorForm(TkApp app,string path,bool shared,TaskItem task,IEnumerable<string> users,Action saved,IntPtr owner)
        {
            _app=app;_path=path;_shared=shared;_saved=saved;_isNew=task==null;
            _t=task?.Clone()??new TaskItem{Title="",Author=app.User,Created=TaskItem.Now(),Assignee=shared?app.User:"",
                Due=DateTime.Today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),Reminders=new List<int>{0}};
            _users=(users??Enumerable.Empty<string>()).Concat(new[]{app.User}).Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x=>x).ToList();
            _window=new FluentDialog(owner,_isNew?"Новая задача":"Задача",570,760,430,440,FluentPaletteFactory.Make(TkSkin.Dark));
            Build();Fill();
            _window.Closed+=(o,e)=>{_closed=true;Closed?.Invoke();};
            _window.Loaded+=(o,e)=>{_tbTitle.Focus();_tbTitle.SelectAll();};
            _window.PreviewKeyDown+=(o,e)=>{if(e.Key==Key.Escape){if(Keyboard.FocusedElement is ComboBox cb&&cb.IsDropDownOpen)return;e.Handled=true;_window.Close();}};
        }
        internal void Show(){_window.Show();_window.Activate();}
        internal void Close(){if(!_closed)_window.Close();}
        Button Button(string text,Action action,bool primary=false)
        {
            var b=_window.MakeButton(text,primary);b.Click+=(o,e)=>{if(!_closed)CrashLog.Safe(action,"задачи: редактор");};return b;
        }
        StackPanel Section(StackPanel body,string caption)
        {
            var panel=new StackPanel();var title=_window.Text(caption,14);title.FontWeight=FontWeights.SemiBold;title.Margin=new Thickness(3,0,3,5);panel.Children.Add(title);
            body.Children.Add(_window.Panel(panel));return panel;
        }
        TextBox Field(StackPanel body,string caption)
        {
            var text=_window.Text(caption,12,_window.Muted);text.Margin=new Thickness(3,6,3,2);body.Children.Add(text);
            var box=_window.Edit("",int.MaxValue);box.Margin=new Thickness(3);body.Children.Add(box);return box;
        }
        void Presets(StackPanel body,TextBox target,IEnumerable<string> values,string caption)
        {
            var combo=FluentTable.Combo(_window,new[]{caption}.Concat(values).ToArray());combo.SelectedIndex=0;
            combo.SelectionChanged+=(o,e)=>{if(combo.SelectedIndex>0){target.Text=(string)combo.SelectedItem;combo.SelectedIndex=0;}};
            body.Children.Add(combo);
        }
        void Build()
        {
            var root=new DockPanel();var footer=new StackPanel();
            _meta=_window.Text("",11,_window.Muted);_meta.Margin=new Thickness(6,2,6,4);footer.Children.Add(_meta);
            var buttons=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
            if(!_isNew){buttons.Children.Add(Button(_t.Done?"Вернуть в работу":"Выполнено",()=>Save(true)));buttons.Children.Add(Button("Удалить",Delete));}
            buttons.Children.Add(Button("Отмена",Close));buttons.Children.Add(Button("Сохранить",()=>Save(false),true));footer.Children.Add(buttons);
            DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
            var body=new StackPanel();
            var main=Section(body,"Основное");
            _tbTitle=Field(main,"Задача");_tbTitle.FontWeight=FontWeights.SemiBold;
            _tbNotes=Field(main,"Описание");_tbNotes.AcceptsReturn=true;_tbNotes.TextWrapping=TextWrapping.Wrap;_tbNotes.Height=90;
            _tbNotes.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;FluentTable.ThemeResources(_tbNotes,_window);
            var dates=Section(body,"Срок");
            _tbDate=Field(dates,"Дата (дд.мм.гггг)");
            var quick=new WrapPanel();quick.Children.Add(Button("◀",()=>ShiftDay(-1)));quick.Children.Add(Button("▶",()=>ShiftDay(1)));
            quick.Children.Add(Button("Сегодня",()=>SetDate(DateTime.Today)));quick.Children.Add(Button("Завтра",()=>SetDate(DateTime.Today.AddDays(1))));
            quick.Children.Add(Button("Пятница",()=>SetDate(NextFriday())));quick.Children.Add(Button("+7 дней",()=>SetDate(DateTime.Today.AddDays(7))));
            quick.Children.Add(Button("Без срока",()=>{_tbDate.Text="";_tbTime.Text="";}));dates.Children.Add(quick);
            _tbTime=Field(dates,"Время (ЧЧ:ММ, необязательно)");
            var times=new List<string>{""};for(int m=7*60;m<=22*60;m+=30)times.Add($"{m/60:00}:{m%60:00}");
            Presets(dates,_tbTime,times,"Выбрать время…");
            _hint=_window.Text("",12,_window.Muted);dates.Children.Add(_hint);
            var reminders=Section(body,"Напоминания");_rem=new CheckBox[RemCodes.Length];
            for(int i=0;i<_rem.Length;i++){_rem[i]=_window.Check(RemTexts[i],false);reminders.Children.Add(_rem[i]);}
            _tbDate.TextChanged+=(o,e)=>UpdateHints();_tbTime.TextChanged+=(o,e)=>UpdateHints();
            var details=Section(body,"Параметры задачи");
            details.Children.Add(_window.Text("Приоритет",12,_window.Muted));_cmbPri=FluentTable.Combo(_window,Priorities);details.Children.Add(_cmbPri);
            if(_shared){_tbAssignee=Field(details,"Исполнитель");Presets(details,_tbAssignee,_users,"Выбрать исполнителя…");}
            _tbTags=Field(details,"Теги (через запятую)");
            var model=Section(body,"Привязка к модели Revit");_link=_window.Text("");model.Children.Add(_link);
            var links=new WrapPanel();links.Children.Add(Button("Привязать текущий вид",()=>LinkCurrent(false)));
            links.Children.Add(Button("+ выделенные элементы",()=>LinkCurrent(true)));
            links.Children.Add(Button("Перейти",()=>{if(_t.Link!=null)_app.GoTo(_t.Link);}));
            links.Children.Add(Button("Снять привязку",()=>{if(!_linkPending){_t.Link=null;ShowLink();}}));model.Children.Add(links);
            var subs=Section(body,"Подзадачи");_subs=new StackPanel();subs.Children.Add(_subs);
            _tbNewSub=Field(subs,"Новая подзадача");_tbNewSub.KeyDown+=(o,e)=>{if(e.Key==Key.Enter){e.Handled=true;AddSub();}};
            subs.Children.Add(Button("Добавить",AddSub));
            root.Children.Add(_window.Scroll(body));_window.SetBody(root);
        }
        void Fill()
        {
            _tbTitle.Text=_t.Title;_tbNotes.Text=_t.Notes;_tbDate.Text=_t.DueDate?.ToString("dd.MM.yyyy",CultureInfo.InvariantCulture)??"";
            _tbTime.Text=_t.DueTime;
            for(int i=0;i<_rem.Length;i++)_rem[i].IsChecked=_t.Reminders.Contains(RemCodes[i]);
            _cmbPri.SelectedIndex=Math.Max(0,Math.Min(3,_t.Priority));if(_tbAssignee!=null)_tbAssignee.Text=_t.Assignee;
            _tbTags.Text=_t.Tags;FillSubs();ShowLink();UpdateHints();
            _meta.Text=_isNew?"":$"Автор: {_t.Author}. Создано: {Pretty(_t.Created)}. Изменено: {Pretty(_t.Modified)}"+(_t.Done?$". Выполнено: {Pretty(_t.DoneAt)}":"")+".";
        }

        static string Pretty(string iso) =>
            DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("dd.MM.yyyy HH:mm") : "—";

        static DateTime NextFriday()
        {
            var d = DateTime.Today;
            int add = ((int)DayOfWeek.Friday - (int)d.DayOfWeek + 7) % 7;
            return d.AddDays(add == 0 ? 7 : add);
        }

        DateTime? ParseDate()=>TaskEditorInput.ParseDate(_tbDate.Text);

        /// <summary>Время ЧЧ:ММ; "" — не задано; null — не распознано.</summary>
        string ParseTime()=>TaskEditorInput.ParseTime(_tbTime.Text);

        void SetDate(DateTime d) => _tbDate.Text = d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        void ShiftDay(int k) => SetDate((ParseDate() ?? DateTime.Today).AddDays(k));

        static string DayName(DateTime d) => d.ToString("dddd", CultureInfo.GetCultureInfo("ru-RU"));

        void UpdateHints()
        {
            var d = ParseDate();
            string tm = ParseTime();
            bool dateOk = _tbDate.Text.Trim().Length == 0 || d.HasValue;
            bool hasTime = !string.IsNullOrEmpty(tm);
            for (int i = 0; i < _rem.Length; i++) _rem[i].IsEnabled = d.HasValue && (RemCodes[i] == 0 || hasTime);
            _hint.Text = !dateOk ? "⚠ Дата не распознана — введите в виде дд.мм.гггг."
                       : tm == null ? "⚠ Время не распознано — введите ЧЧ:ММ."
                       : !d.HasValue ? "Без срока — напоминаний нет."
                       : !hasTime ? $"Срок: {d.Value:dd.MM.yyyy} ({DayName(d.Value)}), в течение дня. Напоминания «за N часов» — после выбора времени."
                       : $"Срок: {d.Value:dd.MM.yyyy} ({DayName(d.Value)}) к {tm}. В момент срока тоже придёт напоминание.";
        }

        void FillSubs()
        {
            _subs.Children.Clear();
            foreach(var st in _t.Subtasks)
            {
                var row=new DockPanel();
                var remove=_window.MakeButton("×");remove.MinWidth=32;remove.Width=32;remove.Padding=new Thickness(0);
                remove.ToolTip="Удалить подзадачу";remove.Click+=(o,e)=>{_t.Subtasks.Remove(st);FillSubs();};
                DockPanel.SetDock(remove,Dock.Right);row.Children.Add(remove);
                var check=_window.Check("",st.Done);
                check.Content=new TextBlock{Text=st.Text,TextWrapping=TextWrapping.Wrap};
                check.Checked+=(o,e)=>st.Done=true;check.Unchecked+=(o,e)=>st.Done=false;
                row.Children.Add(check);_subs.Children.Add(row);
            }
        }

        void AddSub()
        {
            if (string.IsNullOrWhiteSpace(_tbNewSub.Text)) return;
            _t.Subtasks.Add(new SubTask { Text = _tbNewSub.Text.Trim() });
            _tbNewSub.Text = "";
            FillSubs();
        }

        void ShowLink()
        {
            var l = _t.Link;
            _link.Text = l == null ? "— не привязана" :
                $"{(l.IsSheet ? "Лист" : "Вид")}: {l.ViewName}\nМодель: {l.DocTitle}" + (l.ElementUids.Count > 0 ? $"\nЭлементов: {l.ElementUids.Count}" : "");
        }

        /// <summary>Привязать вид, открытый сейчас в Revit (и выделенные элементы).</summary>
        public void LinkCurrent(bool withSelection)
        {
            if(_closed||_linkPending)return;
            _linkPending=true;
            _app.CurrentLink(withSelection, r =>
            {
                _linkPending=false;
                if (_closed) return;
                if (r.Error != null) { MessageBox.Show(_window, r.Error, "Задачи ВКиПТ", MessageBoxButton.OK, MessageBoxImage.Information); return; }
                if(r.Link==null)return;
                if (withSelection && _t.Link != null && _t.Link.ViewUid == r.Link.ViewUid)
                    _t.Link.ElementUids = _t.Link.ElementUids.Union(r.Link.ElementUids).ToList();
                else _t.Link = r.Link;
                ShowLink();
            });
        }

        bool Read()
        {
            _t.Title = _tbTitle.Text.Trim();
            if (_t.Title.Length == 0) { MessageBox.Show(_window, "Введите название задачи.", "Задачи ВКиПТ"); return false; }
            var d = ParseDate();
            if (_tbDate.Text.Trim().Length > 0 && !d.HasValue) { MessageBox.Show(_window, "Дата не распознана: введите дд.мм.гггг.", "Задачи ВКиПТ"); return false; }
            string tm = ParseTime();
            if (tm == null) { MessageBox.Show(_window, "Время не распознано: введите ЧЧ:ММ.", "Задачи ВКиПТ"); return false; }
            _t.Due = d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
            _t.DueTime = d.HasValue ? tm : "";
            _t.Reminders = Enumerable.Range(0, _rem.Length).Where(i => _rem[i].IsEnabled && (_rem[i].IsChecked==true)).Select(i => RemCodes[i]).ToList();
            _t.Notes = _tbNotes.Text;
            _t.Priority = Math.Max(0, _cmbPri.SelectedIndex);
            _t.Tags = _tbTags.Text.Trim();
            if (_tbAssignee != null) _t.Assignee = (_tbAssignee.Text ?? "").Trim();
            return true;
        }

        void Save(bool toggleDone)
        {
            if(_linkPending){_hint.Text="Дождитесь получения привязки к модели.";return;}
            if (!Read()) return;
            if (toggleDone) { _t.Done = !_t.Done; _t.DoneAt = _t.Done ? TaskItem.Now() : ""; }
            Persist();
        }

        void Delete()
        {
            if (MessageBox.Show(_window, $"Удалить задачу «{_t.Title}»?", "Задачи ВКиПТ", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            _t.Deleted = true;
            Persist();
        }

        void Persist()
        {
            _t.Modified = TaskItem.Now();
            try
            {
                TaskStore.Save(_path, new[] { _t });
                _saved?.Invoke();
                _window.Close();
            }
            catch (Exception ex)
            {
                CrashLog.Write(ex, "задачи");
                MessageBox.Show(_window, "Не удалось сохранить задачу:\n" + ex.Message, "Задачи ВКиПТ");
            }
        }
    }
}
