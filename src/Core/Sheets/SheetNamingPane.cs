using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace VKiPT.Utilities
{
    // Only strings and preview DTOs here; all Revit access remains in ViewNamingWindow's bridge.
    internal sealed class SheetNamingPane:DockPanel
    {
        readonly FluentDialog window;
        readonly DataGrid grid;
        readonly TextBox mask,prefix,start,step,digits;
        readonly TextBlock status;
        readonly Button apply,sequence,reset,refresh;
        readonly WrapPanel chips;
        readonly Action<SheetNameFacts[],SheetRenameRequest[]> submit;
        SheetNameFacts[] scope=Array.Empty<SheetNameFacts>();
        (string id,string number)[] occupied=Array.Empty<(string,string)>();
        List<Row> rows=new List<Row>();
        bool building,available,busy;
        internal SheetNamingPane(FluentDialog window,Action refreshAction,Action close,Action<SheetNameFacts[],SheetRenameRequest[]> submit)
        {
            this.window=window;this.submit=submit;LastChildFill=true;
            var bottom=new StackPanel();
            mask=Field(bottom,"Формула имени листа",SheetNamingRules.DefaultMask,1500);
            chips=new WrapPanel();
            foreach(var label in SheetNamingRules.Labels)
            {
                var button=window.MakeButton(label);button.Margin=new Thickness(2);button.ToolTip="Вставить ["+label+"]";
                button.Click+=(s,e)=>{string value=SheetNamingRules.Insert(mask.Text,mask.SelectionStart,mask.SelectionLength,label,out int caret);mask.Text=value;mask.Focus();mask.Select(caret,0);};chips.Children.Add(button);
            }
            bottom.Children.Add(chips);
            Label(bottom,"Комплект — SMNX_Комплект (или Комплект); Изм — текущий номер изменения именно на листе. Номер в маске берётся из предлагаемой нумерации без невидимых символов.");
            Label(bottom,"Нумерация отмеченных листов по порядку строк (либо редактируйте номер вручную):");
            var numbering=new WrapPanel{Margin=new Thickness(2)};
            TextBox NumberField(string title,string value,int width,int max)
            {
                var panel=new StackPanel{Width=width,Margin=new Thickness(2)};var field=Field(panel,title,value,max);numbering.Children.Add(panel);return field;
            }
            prefix=NumberField("Префикс","",120,80);start=NumberField("Начальный номер","1",108,10);step=NumberField("Шаг","1",66,10);digits=NumberField("Разрядность","1",92,2);
            sequence=window.MakeButton("Заполнить номера");sequence.VerticalAlignment=VerticalAlignment.Bottom;sequence.Margin=new Thickness(4);sequence.Click+=(s,e)=>NumberSequence();numbering.Children.Add(sequence);bottom.Children.Add(numbering);
            status=window.Text("",12,window.Muted);status.Margin=new Thickness(4);bottom.Children.Add(status);
            var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
            refresh=window.MakeButton("Обновить выделение");refresh.Click+=(s,e)=>{CommitEditor();refreshAction();};
            reset=window.MakeButton("Сбросить правки строк");reset.Click+=(s,e)=>ResetRows();
            apply=window.MakeButton("Применить к листам",true);apply.Click+=(s,e)=>Apply();
            var closeButton=window.MakeButton("Закрыть");closeButton.Click+=(s,e)=>close();
            foreach(var button in new[]{refresh,reset,apply,closeButton})actions.Children.Add(button);
            bottom.Children.Add(actions);
            var bottomCard=window.ScrollSection(window.Panel(bottom),this,0.54);SetDock(bottomCard,Dock.Bottom);Children.Add(bottomCard);
            grid=FluentTable.Create(window);grid.CanUserSortColumns=false;grid.SelectionMode=DataGridSelectionMode.Extended;grid.RowHeight=double.NaN;grid.MinRowHeight=30;
            FluentTable.WrapHeaders(grid);
            grid.Columns.Add(FluentTable.CheckColumn(window,nameof(Row.Included)));
            grid.Columns.Add(FluentTable.TextColumn(window,"Текущий номер",nameof(Row.BeforeNumber),0.85,true,82));
            grid.Columns.Add(FluentTable.TextColumn(window,"Новый номер",nameof(Row.AfterNumber),0.85,false,88));
            grid.Columns.Add(FluentTable.TextColumn(window,"Текущее имя листа",nameof(Row.BeforeName),1.6,true,130,true));
            grid.Columns.Add(FluentTable.TextColumn(window,"Новое имя листа",nameof(Row.AfterName),1.7,false,145,true));
            grid.Columns.Add(FluentTable.TextColumn(window,"Комплект / Изм",nameof(Row.Fields),1,true,100,true));
            grid.Columns.Add(FluentTable.TextColumn(window,"Статус",nameof(Row.Note),1.4,true,125,true));
            Children.Add(grid);
            mask.TextChanged+=(s,e)=>{foreach(var row in rows)row.ReleaseHold();Recompute();};Enable(false,false);
        }
        TextBox Field(Panel panel,string title,string value,int limit)
        {
            Label(panel,title);var edit=window.Edit(value,limit);edit.Margin=new Thickness(4,2,4,4);panel.Children.Add(edit);return edit;
        }
        void Label(Panel panel,string value)
        {
            var text=window.Text(value,12,window.Muted);text.Margin=new Thickness(4,2,4,0);text.TextWrapping=TextWrapping.Wrap;panel.Children.Add(text);
        }
        internal void CommitEditor(){grid.CommitEdit(DataGridEditingUnit.Cell,true);grid.CommitEdit(DataGridEditingUnit.Row,true);}
        internal void SetStatus(string text)=>status.Text=text;
        internal string Status=>status.Text;
        internal void Enable(bool active,bool pending)
        {
            available=active;busy=pending;grid.IsEnabled=mask.IsEnabled=prefix.IsEnabled=start.IsEnabled=step.IsEnabled=digits.IsEnabled=chips.IsEnabled=active&&!pending;
            refresh.IsEnabled=active&&!pending;Recompute();
        }
        internal void Snapshot(SheetNameFacts[] selected,(string id,string number)[] numbers,bool clearDrafts=false)
        {
            CommitEditor();building=true;
            try
            {
                var previous=rows.ToDictionary(x=>x.Facts.Id,StringComparer.Ordinal);
                scope=selected;occupied=numbers;
                rows=selected.Select(f=>!clearDrafts&&previous.TryGetValue(f.Id,out var prior)&&f.Same(prior.Facts)?prior:new Row(f,Recompute)).ToList();
                // After a successful batch, retain the formula for another selection
                // but don't propose a second automatic rename of the same rows.
                if(clearDrafts)foreach(var row in rows)row.HoldAfterApply();
                grid.ItemsSource=rows;
            }
            finally{building=false;}Recompute();
        }
        void ResetRows()
        {
            CommitEditor();var selected=grid.SelectedItems.Cast<Row>().ToArray();
            if(selected.Length==0){status.Text="Выделите строки, ручные правки которых нужно сбросить.";return;}
            building=true;try{foreach(var r in selected){r.Reset();}}finally{building=false;}Recompute();
        }
        void NumberSequence()
        {
            CommitEditor();var selected=rows.Where(r=>r.Included).ToArray();
            try
            {
                if(!int.TryParse(start.Text,NumberStyles.None,CultureInfo.InvariantCulture,out int first)||!int.TryParse(step.Text,NumberStyles.None,CultureInfo.InvariantCulture,out int jump)||!int.TryParse(digits.Text,NumberStyles.None,CultureInfo.InvariantCulture,out int width))throw new ArgumentException("Введите целые неотрицательные числа.");
                var values=SheetNamingRules.Sequence(prefix.Text,first,jump,width,selected.Length);
                building=true;try{for(int i=0;i<selected.Length;i++)selected[i].AfterNumber=values[i];}finally{building=false;}Recompute();
            }
            catch(Exception ex){status.Text=ex.Message;}
        }
        void Recompute()
        {
            if(building)return;building=true;
            try
            {
                var included=rows.Where(r=>r.Included).ToArray();
                var plans=SheetNamingRules.PlanNumbers(included.Select(r=>new SheetNumberRequest{Id=r.Facts.Id,Original=r.Facts.Number,Wanted=r.AfterNumber}),occupied);
                foreach(var r in rows)
                {
                    string result=SheetNamingRules.Name(r.Facts,mask.Text,r.AfterNumber,out string nameError);
                    if(r.ManualName!=null)nameError=r.ManualName==r.Facts.Name?"":ViewNamingRules.NameError(r.ManualName);
                    r.Update(result,nameError,plans.TryGetValue(r.Facts.Id,out var proposal)?proposal:null);
                }
                int errors=included.Count(r=>r.Error.Length>0),changes=included.Count(r=>r.Changed),hidden=included.Count(r=>r.AddedSuffix);
                status.Text=rows.Count==0?"Выберите листы в диспетчере проекта (Ctrl/Shift) и обновите выделение.":$"Листов: {rows.Count}; отмечено: {included.Length}; изменений: {changes}; конфликтов с невидимым символом: {hidden}; ошибок: {errors}. Двойной щелчок — правка имени или номера.";
                apply.IsEnabled=available&&!busy&&changes>0&&errors==0;sequence.IsEnabled=available&&!busy&&included.Length>0;reset.IsEnabled=available&&!busy&&rows.Count>0;
            }
            catch(Exception ex){apply.IsEnabled=false;sequence.IsEnabled=false;status.Text=ex.Message;}
            finally{building=false;}
        }
        void Apply()
        {
            CommitEditor();Recompute();if(!apply.IsEnabled)return;
            var chosen=rows.Where(r=>r.Included).ToArray();var changes=chosen.Count(r=>r.Changed);var hidden=chosen.Count(r=>r.AddedSuffix);
            var note=hidden>0?$"\nУ {hidden} лист(ов) будут одинаковые видимые номера; Revit получит уникальные номера с U+200B. Проверьте PDF перед выпуском.":"";
            if(MessageBox.Show(window,$"Изменить {changes} лист(ов)? Будут использованы ровно показанные имена и номера."+note,"Листы",MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK)return;
            submit(scope.ToArray(),chosen.Select(r=>new SheetRenameRequest{Source=r.Facts,WantedNumber=r.AfterNumber,ExactNumber=r.ExactNumber,Name=r.AfterName}).ToArray());
        }
        public sealed class Row:INotifyPropertyChanged
        {
            internal readonly SheetNameFacts Facts;
            readonly Action changed;
            string number,automatic="",note="";
            bool included=true,hold;
            internal string ManualName,ExactNumber,Error="";
            internal bool AddedSuffix=>ExactNumber!=Facts.Number&&SheetNamingRules.Suffix(ExactNumber)>0;
            internal bool Changed=>ExactNumber!=Facts.Number||AfterName!=Facts.Name;
            internal Row(SheetNameFacts facts,Action changed){Facts=facts;this.changed=changed;number=SheetNamingRules.Visible(Facts.Number);ExactNumber=Facts.Number;automatic=Facts.Name;}
            public string BeforeNumber=>SheetNamingRules.Visible(Facts.Number);
            public string BeforeName=>Facts.Name;
            public string AfterNumber{get=>number;set{if(value==number)return;number=value??"";ReleaseHold();Notify(nameof(AfterNumber));changed();}}
            public string AfterName{get=>ManualName??automatic;set{if(value==AfterName)return;hold=false;ManualName=value??"";Notify(nameof(AfterName));changed();}}
            public bool Included{get=>included;set{if(value==included)return;included=value;Notify(nameof(Included));changed();}}
            public string Fields=>(string.IsNullOrEmpty(Facts.KitError)?Facts.Kit:"—")+" / "+(string.IsNullOrEmpty(Facts.RevisionError)?(string.IsNullOrEmpty(Facts.Revision)?"—":Facts.Revision):"?");
            public string Note=>!Included?"Пропущено":Error.Length>0?Error:note;
            internal void HoldAfterApply(){hold=true;ManualName=Facts.Name;}
            internal void ReleaseHold(){if(hold){hold=false;ManualName=null;}}
            internal void Reset(){number=BeforeNumber;hold=false;ManualName=null;Notify(nameof(AfterNumber));Notify(nameof(AfterName));}
            internal void Update(string name,string nameError,SheetNumberProposal numberPlan)
            {
                automatic=name;ExactNumber=numberPlan?.Exact??Facts.Number;
                Error=numberPlan!=null&&!string.IsNullOrEmpty(numberPlan.Error)?numberPlan.Error:nameError??"";
                int suffix=SheetNamingRules.Suffix(ExactNumber);
                note=AddedSuffix?$"Номер занят — невидимый символ ×{suffix}":suffix>0?$"Сохранён невидимый символ ×{suffix}":Changed?"К изменению":"Без изменений";
                if(Facts.Placeholder)note+=" · лист-заполнитель";
                Notify(nameof(AfterName));Notify(nameof(Note));
            }
            public event PropertyChangedEventHandler PropertyChanged;
            void Notify(string property)=>PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(property));
        }
    }
}
