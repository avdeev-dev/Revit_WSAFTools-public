using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using DB=Autodesk.Revit.DB;
using PipeType=Autodesk.Revit.DB.Plumbing.PipeType;

namespace VKiPT.Utilities
{
    // Rule priority is the physical source order, never a sorted grid view.
    internal sealed class AutoInsulationForm
    {
        readonly DB.Document _doc;
        readonly List<PipeType> _pipeTypes;
        readonly ObservableCollection<AutoInsDraftRow> _rows=new ObservableCollection<AutoInsDraftRow>();
        readonly ObservableCollection<string> _systemChoices=new ObservableCollection<string>();
        readonly ObservableCollection<string> _typeChoices=new ObservableCollection<string>();
        readonly ObservableCollection<string> _insChoices=new ObservableCollection<string>();
        readonly FluentDialog _window;
        readonly DataGrid _grid;
        readonly CheckBox _cbEnabled,_cbFittings,_cbUpdate;
        readonly ComboBox _cmbSizesType;
        readonly TextBlock _notice,_counter;
        public bool EnabledResult=>_cbEnabled.IsChecked==true;
        public AutoInsRules Result{get;private set;}
        public bool ApplyExistingRequested{get;private set;}

        internal AutoInsulationForm(DB.Document doc,bool enabled,string status,IntPtr owner)
        {
            _doc=doc;
            var rules=AutoInsRules.Load(doc);
            _pipeTypes=new DB.FilteredElementCollector(doc).OfClass(typeof(PipeType)).Cast<PipeType>().OrderBy(t=>t.Name,NaturalComparer.Instance).ToList();
            var insTypes=InsulationData.InsulationTypes(doc).Select(t=>t.Name).OrderBy(n=>n,NaturalComparer.Instance).ToList();
            var abbrevs=ModelSystemAbbreviations(doc);
            _systemChoices.Add("");
            foreach(var a in abbrevs)if(!_systemChoices.Contains(a))_systemChoices.Add(a);
            // Keep already saved values (including legacy multi-system rules) selectable.
            foreach(var a in rules.Rules.Select(r=>(r.System??"").Trim()).Where(a=>a.Length>0).Distinct(StringComparer.CurrentCultureIgnoreCase))
                if(!_systemChoices.Contains(a))_systemChoices.Add(a);
            _typeChoices.Add(AutoInsDraftRow.AnyType);
            foreach(var t in _pipeTypes)if(!_typeChoices.Contains(t.Name))_typeChoices.Add(t.Name);
            _insChoices.Add(AutoInsDraftRow.NoIns);
            foreach(var n in insTypes)if(!_insChoices.Contains(n))_insChoices.Add(n);

            _window=new FluentDialog(owner,"Автоизоляция труб — "+VersionInfo.Full,1100,750,720,560);
            var root=new DockPanel{LastChildFill=true};
            var options=new StackPanel();
            options.Children.Add(_window.Text("Работа",14));
            _cbEnabled=_window.Check("Автоизоляция включена на этом компьютере",enabled);
            _cbFittings=_window.Check("Также фитинги и арматура (по всем подключённым системам)",rules.Fittings);
            _cbUpdate=_window.Check("Обновлять неизменённую автоизоляцию при смене диаметра, типа или системы",rules.Update);
            options.Children.Add(_cbEnabled);
            var sessionStatus=_window.Text(status,12,_window.Muted);
            if(AutoInsulation.Session.Details.Count>0)
                sessionStatus.ToolTip="Первые конфликты/ошибки обработчика за сеанс:\n"+string.Join("\n",AutoInsulation.Session.Details);
            options.Children.Add(sessionStatus);
            options.Children.Add(_cbFittings);options.Children.Add(_cbUpdate);
            options.Children.Add(_window.Text("Новая труба получает изоляцию в той же операции (Ctrl+Z отменяет вместе). Ручная, ранее созданная и изменённая по типу/толщине изоляция сохраняется. Правило «без изоляции» не удаляет существующую.",12,_window.Muted));
            var optionsPanel=_window.ScrollSection(_window.Panel(options),root,0.42);DockPanel.SetDock(optionsPanel,Dock.Top);root.Children.Add(optionsPanel);
            var bottom=new StackPanel();
            _notice=_window.Text("",12,_window.Muted);_notice.Margin=new Thickness(6,4,6,4);bottom.Children.Add(_notice);
            var footer=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
            var apply=_window.MakeButton("Применить к трубам без изоляции");
            apply.Click+=(o,e)=>{if(Collect()){ApplyExistingRequested=true;_window.DialogResult=true;}};
            var cancel=_window.MakeButton("Отмена");cancel.IsCancel=true;
            var save=_window.MakeButton("Сохранить",true);save.IsDefault=true;save.Click+=(o,e)=>{if(Collect())_window.DialogResult=true;};
            footer.Children.Add(apply);footer.Children.Add(cancel);footer.Children.Add(save);bottom.Children.Add(footer);
            DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
            var panel=new DockPanel();
            var header=new StackPanel();
            header.Children.Add(_window.Text("Правила автоизоляции",14));
            header.Children.Add(_window.Text("Первое подходящее правило сверху имеет приоритет. При неоднозначных системах/типах с разными результатами элемент пропускается.",12,_window.Muted));
            _counter=_window.Text("",12,_window.Muted);header.Children.Add(_counter);
            var actions=new WrapPanel();
            void ActionButton(string title,Action action)
            {
                var button=_window.MakeButton(title);button.Click+=(o,e)=>{try{action();}catch(Exception ex){CrashLog.Write(ex,"автоизоляция: окно");_notice.Text=ex.Message;}};actions.Children.Add(button);
            }
            ActionButton("Добавить правило",()=>{Commit();AddRow(new AutoInsRule());Select(_rows.Last());});
            ActionButton("Удалить",()=>{Commit();if(_grid.SelectedItem is AutoInsDraftRow row)_rows.Remove(row);});
            ActionButton("↑ Выше",()=>MoveRow(-1));ActionButton("↓ Ниже",()=>MoveRow(1));
            header.Children.Add(actions);
            var sizes=new WrapPanel();
            sizes.Children.Add(_window.Text("Строки по диаметрам типа:",12,_window.Muted));
            _cmbSizesType=FluentTable.Combo(_window,_pipeTypes.Select(t=>t.Name).ToArray());_cmbSizesType.Width=280;
            if(_pipeTypes.Count>0)_cmbSizesType.SelectedIndex=0;
            sizes.Children.Add(_cmbSizesType);
            var addSizes=_window.MakeButton("Добавить по диаметрам");addSizes.Click+=(o,e)=>{try{AddSizes();}catch(Exception ex){CrashLog.Write(ex,"автоизоляция: диаметры");_notice.Text=ex.Message;}};sizes.Children.Add(addSizes);
            header.Children.Add(sizes);
            DockPanel.SetDock(header,Dock.Top);panel.Children.Add(header);
            _grid=FluentTable.Create(_window);
            _grid.SelectionMode=DataGridSelectionMode.Single;
            _grid.CanUserSortColumns=false;_grid.ItemsSource=_rows;
            var sys=FluentTable.ComboColumn(_window,"Система",nameof(AutoInsDraftRow.System),_systemChoices,1.5,110);
            sys.Header=new TextBlock{Text="Система",ToolTip="Значения берутся из параметра Revit «Сокращение для системы» у труб, фитингов и арматуры текущей модели. Пустое значение — любая система. Для нескольких систем создайте отдельные правила."};
            _grid.Columns.Add(sys);
            _grid.Columns.Add(FluentTable.ComboColumn(_window,"Тип трубы",nameof(AutoInsDraftRow.PipeType),_typeChoices,2.4,150));
            _grid.Columns.Add(FluentTable.TextColumn(_window,"Ø от, мм",nameof(AutoInsDraftRow.Min),0.8,false,75));
            _grid.Columns.Add(FluentTable.TextColumn(_window,"Ø до, мм",nameof(AutoInsDraftRow.Max),0.8,false,75));
            _grid.Columns.Add(FluentTable.ComboColumn(_window,"Тип изоляции",nameof(AutoInsDraftRow.Insulation),_insChoices,2.4,150));
            _grid.Columns.Add(FluentTable.TextColumn(_window,"Толщина, мм",nameof(AutoInsDraftRow.Thickness),1,false,95));
            foreach(var column in _grid.Columns)column.CanUserSort=false;
            panel.Children.Add(_grid);root.Children.Add(_window.Panel(panel));
            _rows.CollectionChanged+=(o,e)=>_counter.Text="Правил: "+_rows.Count;
            foreach(var r in rules.Rules)AddRow(r);
            _counter.Text="Правил: "+_rows.Count;
            _window.SetBody(root);
        }

        static List<string> ModelSystemAbbreviations(DB.Document doc)
        {
            var filter=new DB.ElementMulticategoryFilter(new List<DB.BuiltInCategory>{
                DB.BuiltInCategory.OST_PipeCurves,
                DB.BuiltInCategory.OST_PipeFitting,
                DB.BuiltInCategory.OST_PipeAccessory
            });
            return new DB.FilteredElementCollector(doc).WherePasses(filter).WhereElementIsNotElementType()
                .SelectMany(InsulationData.RuleAbbrevs)
                .Where(a=>!string.IsNullOrWhiteSpace(a)).Select(a=>a.Trim())
                .Distinct(InsulationPolicy.Names).OrderBy(a=>a,NaturalComparer.Instance).ToList();
        }
        internal bool ShowDialog()=>_window.ShowDialog()==true;
        void Commit(){_grid.CommitEdit(DataGridEditingUnit.Cell,true);_grid.CommitEdit(DataGridEditingUnit.Row,true);}
        void Select(AutoInsDraftRow row)
        {
            _grid.SelectedItem=row;_grid.ScrollIntoView(row);
            _grid.CurrentCell=new DataGridCellInfo(row,_grid.Columns[0]);
        }
        void AddRow(AutoInsRule r)
        {
            string type=string.IsNullOrWhiteSpace(r.PipeType)?AutoInsDraftRow.AnyType:r.PipeType;
            string ins=r.None?AutoInsDraftRow.NoIns:r.Insulation;
            string system=(r.System??"").Trim();
            if(system.Length>0&&!_systemChoices.Contains(system))_systemChoices.Add(system);
            // Keep names of types missing in the current model, as the original dialog did.
            if(!_typeChoices.Contains(type))_typeChoices.Add(type);
            if(!_insChoices.Contains(ins))_insChoices.Add(ins);
            _rows.Add(new AutoInsDraftRow{System=system,PipeType=type,Min=AutoInsDraftRow.Format(r.DMin),
                Max=r.DMax>=10000?"":AutoInsDraftRow.Format(r.DMax),Insulation=ins,Thickness=r.ThickMm>0?AutoInsDraftRow.Format(r.ThickMm):""});
        }
        void MoveRow(int dir)
        {
            Commit();
            if(!(_grid.SelectedItem is AutoInsDraftRow row))return;
            int i=_rows.IndexOf(row),j=i+dir;if(i<0||j<0||j>=_rows.Count)return;
            _rows.Move(i,j);Select(row);
        }
        void AddSizes()
        {
            Commit();_notice.Text="";
            var pt=_pipeTypes.FirstOrDefault(t=>t.Name==(_cmbSizesType.SelectedItem as string));if(pt==null)return;
            var sizes=AutoInsulation.PipeTypeSizes(_doc,pt);
            if(sizes.Count==0){_notice.Text="У этого типа трубы не найдены диаметры в настройках трассировки.";return;}
            foreach(var d in sizes)AddRow(new AutoInsRule{PipeType=pt.Name,DMin=d,DMax=d});
        }
        bool Collect()
        {
            Commit();_notice.Text="";
            var res=new AutoInsRules{Fittings=_cbFittings.IsChecked==true,Update=_cbUpdate.IsChecked==true};
            for(int i=0;i<_rows.Count;i++)
            {
                var row=_rows[i];
                if(!row.TryRead(out double dmin,out double dmax,out double th,out int col,out string error))
                {
                    _notice.Text=$"Строка {i+1}: {error}";Select(row);
                    _grid.CurrentCell=new DataGridCellInfo(row,_grid.Columns[col]);_grid.Focus();return false;
                }
                string type=row.PipeType??AutoInsDraftRow.AnyType,ins=row.Insulation??AutoInsDraftRow.NoIns;
                res.Rules.Add(new AutoInsRule{System=(row.System??"").Trim(),PipeType=type==AutoInsDraftRow.AnyType?"":type,
                    DMin=dmin,DMax=dmax,Insulation=ins==AutoInsDraftRow.NoIns?"":ins,ThickMm=th});
            }
            var overlaps=InsulationPolicy.Overlaps(res.Rules);
            if(overlaps.Count>0)
            {
                string pairs=string.Join(", ",overlaps.Select(p=>p.first+" → "+p.later));
                string extra=overlaps.Count==20?" (показано до 20)":"";
                if(MessageBox.Show(_window,"Пересекающиеся правила с разными результатами: "+pairs+extra+
                    ".\nПри совпадении условий действует первая строка. Проверьте порядок. Сохранить такой приоритет?",
                    _window.Title,MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)
                { _notice.Text="Проверьте приоритет пересекающихся правил: "+pairs+extra; return false; }
            }
            Result=res;return true;
        }
    }
}
