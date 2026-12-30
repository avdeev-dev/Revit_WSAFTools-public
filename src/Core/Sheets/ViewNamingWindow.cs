using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using UIApplication=Autodesk.Revit.UI.UIApplication;
using Autodesk.Revit.UI.Events;
using DB=Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    // One session per Revit process, including across hot Core versions. No document access from controls.
    internal sealed class ViewNamingWindow
    {
        const string Slot="VKiPT.ViewNamingWindow.Activate";
        const int MaxViews=200;
        readonly UIApplication app;
        readonly DB.Document document;
        readonly FluentDialog window;
        readonly TasksBridge bridge;
        readonly Action activate;
        readonly Dictionary<string,ViewNameDraft> drafts=new Dictionary<string,ViewNameDraft>(StringComparer.Ordinal);
        readonly string[] formulas=(string[])ViewNamingRules.Defaults.Clone();
        readonly string[] owners=new string[4], recipients=new string[4], assignments=new string[4];
        readonly DataGrid grid;
        readonly SheetNamingPane sheetPane;
        readonly ScrollViewer bottomCard;
        bool IsSheetTab=>tab==4;
        readonly TextBox formula,owner,recipient,assignment;
        readonly TextBlock status,context,tokenHelp;
        readonly StackPanel workFields,assignmentFields;
        readonly Button apply,refresh,analyze,reset,legacy;
        readonly FluentChoice tabs;
        ViewNameFacts[] facts=Array.Empty<ViewNameFacts>();
        (string id,string name)[] occupied=Array.Empty<(string,string)>();
        List<Row> rows=new List<Row>();
        bool closed,disposed,busy,building,activeDocument,ready;
        int tab;
        string signature=null;
        DB.ElementId selectionView=DB.ElementId.InvalidElementId;
        DateTime next=DateTime.MinValue;

        internal static void Open(UIApplication app)
        {
            if(AppDomain.CurrentDomain.GetData(Slot) is Action existing){existing();return;}
            var session=new ViewNamingWindow(app);
            try
            {
                AppDomain.CurrentDomain.SetData(Slot,session.activate);
                session.app.Idling+=session.OnIdle;
                session.ReadSelection(app,true,false);
                session.window.Show();
            }
            catch
            {
                session.window.Close();
                session.DisposeInApi();
                throw;
            }
        }

        ViewNamingWindow(UIApplication application)
        {
            app=application;
            document=app.ActiveUIDocument.Document;
            window=new FluentDialog(app.MainWindowHandle,"Переименование видов/листов — "+VersionInfo.Full,1180,720,680,550);
            activate=()=>{if(!closed){if(window.WindowState==WindowState.Minimized)window.WindowState=WindowState.Normal;window.Activate();}};
            var root=new DockPanel{LastChildFill=true};
            var top=new StackPanel();
            tabs=new FluentChoice(window,new[]{"1_Рабочие","2_Задания","3_Проверочные","4_Оформленные","Листы"},0);
            top.Children.Add(tabs);
            context=window.Text("Модель: "+document.Title,12,window.Muted);context.Margin=new Thickness(4);top.Children.Add(context);
            workFields=new StackPanel();owner=Field(workFields,"Владелец / подраздел / комплект (пусто — из старого имени)");
            top.Children.Add(workFields);
            assignmentFields=new StackPanel();recipient=Field(assignmentFields,"Отправитель-Получатель (например, ВК-АР)");
            assignment=Field(assignmentFields,"Элемент задания (пусто — из старого имени / анализа)");
            top.Children.Add(assignmentFields);
            var topCard=window.ScrollSection(window.Panel(top),root,0.35);DockPanel.SetDock(topCard,Dock.Top);root.Children.Add(topCard);
            var bottom=new StackPanel();
            formula=Field(bottom,"Формула наименования");
            var tokens=new WrapPanel{Margin=new Thickness(2,0,2,0)};
            foreach(string label in ViewNamingRules.TokenLabels)
            {
                var chip=window.MakeButton(label);
                chip.Margin=new Thickness(2,2,2,2);
                chip.Padding=new Thickness(8,3,8,3);
                chip.ToolTip="Вставить ["+label+"] в формулу";
                chip.Click+=(s,e)=>{
                    var value=ViewNamingRules.InsertToken(formula.Text,formula.SelectionStart,formula.SelectionLength,label,out int caret);
                    formula.Text=value;formula.Focus();formula.Select(caret,0);
                };
                tokens.Children.Add(chip);
            }
            bottom.Children.Add(tokens);
            tokenHelp=window.Text(Help,11,window.Muted);
            tokenHelp.Margin=new Thickness(4);bottom.Children.Add(tokenHelp);
            status=window.Text("",12,window.Muted);status.Margin=new Thickness(4);bottom.Children.Add(status);
            var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
            legacy=window.MakeButton("Прежний инструмент");refresh=window.MakeButton("Обновить выделение");
            analyze=window.MakeButton("Анализ задания");reset=window.MakeButton("Сбросить правки строк");
            apply=window.MakeButton("Переименовать",true);var close=window.MakeButton("Закрыть");
            foreach(var button in new[]{legacy,refresh,analyze,reset,apply,close})actions.Children.Add(button);
            bottom.Children.Add(actions);
            bottomCard=window.ScrollSection(window.Panel(bottom),root,0.42);DockPanel.SetDock(bottomCard,Dock.Bottom);root.Children.Add(bottomCard);
            grid=FluentTable.Create(window);grid.CanUserSortColumns=false;grid.SelectionMode=DataGridSelectionMode.Extended;
            grid.Columns.Add(FluentTable.CheckColumn(window,nameof(Row.Included)));
            grid.Columns.Add(FluentTable.TextColumn(window,"Текущее наименование",nameof(Row.Before),2,true,175));
            grid.Columns.Add(FluentTable.TextColumn(window,"Предлагаемое наименование",nameof(Row.After),2.6,false,235));
            grid.Columns.Add(FluentTable.TextColumn(window,"Статус",nameof(Row.Note),1.25,true,125));
            var tables=new Grid();tables.Children.Add(grid);
            sheetPane=new SheetNamingPane(window,()=>Request(ui=>ReadSelection(ui,true,false)),()=>window.Close(),ApplySheets);
            sheetPane.Visibility=Visibility.Collapsed;tables.Children.Add(sheetPane);root.Children.Add(tables);
            window.SetBody(root);
            window.Closed+=(s,e)=>{closed=true;if(ReferenceEquals(AppDomain.CurrentDomain.GetData(Slot),activate))AppDomain.CurrentDomain.SetData(Slot,null);};
            tabs.Changed+=i=>{
                if(!ready||building)return;
                bool wasSheet=IsSheetTab;CommitEditor();tab=i;ShowTab();
                if(wasSheet||IsSheetTab){signature=null;Request(ui=>ReadSelection(ui,true,false));}
                else Rebuild();
            };
            foreach(var input in new[]{formula,owner,recipient,assignment})input.TextChanged+=(s,e)=>{
                if(building||!ready||IsSheetTab)return;formulas[tab]=formula.Text;owners[tab]=owner.Text;recipients[tab]=recipient.Text;assignments[tab]=assignment.Text;Recompute();
            };
            refresh.Click+=(s,e)=>{CommitEditor();Request(ui=>ReadSelection(ui,true,false));};
            analyze.Click+=(s,e)=>{CommitEditor();Request(ui=>ReadSelection(ui,true,true));};
            legacy.Click+=(s,e)=>{CommitEditor();Request(ui=>{RequireDocument(ui);RenameViewsCommand.Legacy(ui);ReadSelection(ui,true,false);});};
            reset.Click+=(s,e)=>{
                CommitEditor();var selected=grid.SelectedItems.Cast<Row>().ToArray();
                if(selected.Length==0){status.Text="Выделите строки, ручные правки которых нужно сбросить.";return;}
                foreach(var r in selected)r.Draft.Manual=null;Recompute();
            };
            apply.Click+=(s,e)=>Apply();
            close.Click+=(s,e)=>window.Close();
            ShowTab();ready=true;SetControls();
            bridge=TasksBridge.Create();
        }

        TextBox Field(Panel panel,string title)
        {
            var label=window.Text(title,12,window.Muted);label.Margin=new Thickness(4,2,4,0);panel.Children.Add(label);
            var t=window.Edit("",1500);t.Margin=new Thickness(4,2,4,4);panel.Children.Add(t);return t;
        }

        void ShowTab()
        {
            building=true;
            try
            {
                grid.Visibility=bottomCard.Visibility=IsSheetTab?Visibility.Collapsed:Visibility.Visible;
                sheetPane.Visibility=IsSheetTab?Visibility.Visible:Visibility.Collapsed;
                if(IsSheetTab){workFields.Visibility=assignmentFields.Visibility=Visibility.Collapsed;sheetPane.Enable(activeDocument,busy);return;}
                formula.Text=formulas[tab]??"";owner.Text=owners[tab]??"";recipient.Text=recipients[tab]??"";assignment.Text=assignments[tab]??"";
                workFields.Visibility=tab==0?Visibility.Visible:Visibility.Collapsed;
                assignmentFields.Visibility=tab==1?Visibility.Visible:Visibility.Collapsed;
                tokenHelp.Text=tab>=2?"Для этого раздела стандарт ещё не утверждён. Введите собственную формулу или правьте предложения. "+Help:Help;
            }
            finally{building=false;}
        }
        const string Help="Нажмите на нужное поле, чтобы вставить его в позицию курсора. Разделители, например _ или пробел, вводятся вручную. Поля в квадратных скобках заменяются значениями вида.";

        void OnIdle(object sender,IdlingEventArgs e)
        {
            try
            {
                if(closed){if(!busy)DisposeInApi();return;}
                if(!document.IsValidObject){window.Close();if(!busy)DisposeInApi();return;}
                if(busy||DateTime.UtcNow<next)return;
                next=DateTime.UtcNow.AddMilliseconds(350);
                var ui=sender as UIApplication??app;
                bool same=IsDocument(ui);
                if(!same){if(activeDocument||facts.Length>0){CommitEditor();activeDocument=false;facts=Array.Empty<ViewNameFacts>();occupied=Array.Empty<(string,string)>();signature=null;if(IsSheetTab){sheetPane.Snapshot(Array.Empty<SheetNameFacts>(),Array.Empty<(string,string)>());sheetPane.Enable(false,false);}else Rebuild();}SetStatus("Переключитесь обратно в исходную модель или закройте окно.");return;}
                // Do not replace the table while the user is editing within the WPF window.
                if(!window.IsActive||!activeDocument)ReadSelection(ui,false,false);
            }
            catch(Exception ex){if(!closed){activeDocument=false;facts=Array.Empty<ViewNameFacts>();signature=null;if(IsSheetTab){sheetPane.Snapshot(Array.Empty<SheetNameFacts>(),Array.Empty<(string,string)>());sheetPane.Enable(false,false);}else Rebuild();SetStatus("Выделение недоступно: "+ex.Message);}CrashLog.Write(ex,"наименование видов: Idling");}
        }

        bool IsDocument(UIApplication ui)=>document.IsValidObject&&ui.ActiveUIDocument?.Document!=null&&ui.ActiveUIDocument.Document.Equals(document);
        void RequireDocument(UIApplication ui)
        {
            if(closed||!IsDocument(ui))throw new InvalidOperationException("Исходный документ недоступен.");
        }
        void DisposeInApi()
        {
            if(disposed)return;disposed=true;
            try{app.Idling-=OnIdle;}finally{bridge.Dispose();}
        }

        void Request(Action<UIApplication> action)
        {
            if(closed||busy)return;
            busy=true;SetControls();SetStatus("Ожидание Revit…");
            if(!bridge.TryRun(ui=>{
                try{if(!closed){RequireDocument(ui);action(ui);}}
                catch(Exception ex){if(!closed)SetStatus(ex.Message);CrashLog.Write(ex,"наименование видов: ExternalEvent");}
                finally{busy=false;if(!closed)SetControls();}
            },out string error)){busy=false;SetControls();SetStatus(error);}
        }

        void ReadSelection(UIApplication ui,bool force,bool inspect)
        {
            RequireDocument(ui);activeDocument=true;
            var ids=ui.ActiveUIDocument.Selection.GetElementIds();
            var activeView=ui.ActiveUIDocument.ActiveView.Id;
            string key=activeView.ToString()+":"+(ids.Count>MaxViews?"over-limit":string.Join(",",ids.Select(i=>i.ToString()).OrderBy(x=>x,StringComparer.Ordinal)));
            if(!force&&key==signature)return;
            selectionView=activeView;
            signature=null;CommitEditor();
            if(IsSheetTab)
            {
                if(ids.Count>MaxViews){sheetPane.Snapshot(Array.Empty<SheetNameFacts>(),Array.Empty<(string,string)>());sheetPane.Enable(true,busy);signature=key;SetStatus("Выберите не более "+MaxViews+" элементов.");return;}
                try
                {
                    var selected=SheetNamingService.Selected(ui.ActiveUIDocument);
                    var numbers=selected.Length==0?Array.Empty<(string id,string number)>():SheetNamingService.All(document).Select(x=>(x.id,x.number)).ToArray();
                    sheetPane.Snapshot(selected,numbers);sheetPane.Enable(true,busy);signature=key;
                }
                catch
                {
                    activeDocument=false;sheetPane.Snapshot(Array.Empty<SheetNameFacts>(),Array.Empty<(string,string)>());sheetPane.Enable(false,busy);throw;
                }
                return;
            }
            if(ids.Count>MaxViews){facts=Array.Empty<ViewNameFacts>();occupied=Array.Empty<(string,string)>();signature=key;Rebuild();status.Text="Выберите не более "+MaxViews+" элементов.";return;}
            var views=SheetsService.SelectedViews(ui.ActiveUIDocument);
            var prior=facts.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            var result=new List<ViewNameFacts>();
            foreach(var view in views)
            {
                var f=ReadFacts(view);
                if(prior.TryGetValue(f.Id,out var old)&&old.Name==f.Name){f.AssignmentEvidence=old.AssignmentEvidence;f.ContentLimited=old.ContentLimited;}
                if(inspect)
                {
                    if(result.Count<20)ReadEvidence(view,f);
                    else{f.AssignmentEvidence="";f.ContentLimited=true;}
                }
                result.Add(f);
            }
            occupied=result.Count==0?Array.Empty<(string,string)>():AllNames(document);
            facts=result.ToArray();signature=key;Rebuild();
            if(inspect)status.Text+=" Анализ: не более 20 видов и 800 семейств на вид; связи не анализируются.";
        }

        static (string id,string name)[] AllNames(DB.Document doc)=>new DB.FilteredElementCollector(doc).OfClass(typeof(DB.View)).Cast<DB.View>()
            .Where(v=>v.ViewType!=DB.ViewType.ProjectBrowser&&v.ViewType!=DB.ViewType.SystemBrowser&&v.ViewType!=DB.ViewType.Internal)
            .Select(v=>(v.UniqueId,v.Name)).ToArray();

        static ViewNameFacts ReadFacts(DB.View v)
        {
            var f=new ViewNameFacts{Id=v.UniqueId,Name=v.Name,Type=TypeName(v),ModelLevel="",Elevation="",Sheet="",Scale=""};
            if(v is DB.ViewPlan plan&&plan.GenLevel!=null)
            {
                var level=plan.GenLevel;f.ModelLevel=level.Name;
                f.Elevation=(level.ProjectElevation*0.3048).ToString("+0.000;-0.000;0.000",CultureInfo.GetCultureInfo("ru-RU"));
            }
            try{f.Sheet=v.get_Parameter(DB.BuiltInParameter.VIEWER_SHEET_NUMBER)?.AsString()??"";}catch{}
            try{if(v.Scale>0)f.Scale="1-"+v.Scale;}catch{}
            return f;
        }
        static string TypeName(DB.View v)
        {
            switch(v.ViewType)
            {
                case DB.ViewType.FloorPlan:case DB.ViewType.EngineeringPlan:return "План";
                case DB.ViewType.CeilingPlan:return "План потолка";
                case DB.ViewType.Section:return "Разрез";
                case DB.ViewType.Elevation:return "Фасад";
                case DB.ViewType.ThreeD:return "3D";
                case DB.ViewType.DraftingView:return "Чертёжный вид";
                case DB.ViewType.Legend:return "Легенда";
                case DB.ViewType.Schedule:return "Спецификация";
                case DB.ViewType.Detail:return "Узел";
                default:return v.ViewType.ToString();
            }
        }
        static void ReadEvidence(DB.View v,ViewNameFacts facts)
        {
            var set=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            facts.ContentLimited=false;
            try
            {
                int count=0;
                foreach(var e in new DB.FilteredElementCollector(v.Document,v.Id).OfClass(typeof(DB.FamilyInstance)).WhereElementIsNotElementType())
                {
                    if(++count>800){facts.ContentLimited=true;break;}
                    if(e is DB.FamilyInstance fi)
                        foreach(var hit in ViewNamingRules.Evidence((fi.Symbol?.Family?.Name??"")+" "+(fi.Symbol?.Name??"")))set.Add(hit);
                }
            }
            catch{facts.ContentLimited=true;}
            facts.AssignmentEvidence=string.Join("|",set.OrderBy(x=>x,StringComparer.Ordinal));
        }

        void CommitEditor(){if(IsSheetTab)sheetPane.CommitEditor();else{grid.CommitEdit(DataGridEditingUnit.Cell,true);grid.CommitEdit(DataGridEditingUnit.Row,true);}}
        void SetStatus(string text){if(IsSheetTab)sheetPane.SetStatus(text);else status.Text=text;}
        void Rebuild()
        {
            building=true;
            try
            {
                rows=new List<Row>();
                foreach(var f in facts)
                {
                    string key=tab+":"+f.Id;
                    if(!drafts.TryGetValue(key,out var draft)||draft.Source!=f.Name)
                    {draft=new ViewNameDraft{Source=f.Name};drafts[key]=draft;}
                    rows.Add(new Row(f,draft,ValidateRows));
                }
                // Bound the selection-draft history without dropping current entries.
                if(drafts.Count>4000)
                {
                    var current=new HashSet<string>(Enumerable.Range(0,4).SelectMany(i=>facts.Select(f=>i+":"+f.Id)));
                    foreach(var k in drafts.Keys.Where(k=>!current.Contains(k)).Take(drafts.Count-4000).ToArray())drafts.Remove(k);
                }
                grid.ItemsSource=rows;
            }
            finally{building=false;}
            Recompute();
        }
        void Recompute()
        {
            if(building)return;building=true;
            try{for(int i=0;i<rows.Count;i++)rows[i].Update(ViewNamingRules.Propose(rows[i].Facts,tab,formulas[tab],owners[tab],recipients[tab],assignments[tab],i+1));}
            finally{building=false;}
            ValidateRows();
        }
        void ValidateRows()
        {
            if(building||closed)return;
            var chosen=rows.Where(r=>r.Included).Select(r=>(r.Facts.Id,r.After)).ToArray();
            var errors=ViewNamingRules.Validate(chosen,occupied);
            foreach(var r in rows)r.SetError(errors.TryGetValue(r.Facts.Id,out string err)?err:"");
            int changes=rows.Count(r=>r.Included&&r.Before!=r.After);
            status.Text=rows.Count==0?"Выберите виды в диспетчере проекта (Ctrl/Shift). Листы и шаблоны исключены.":
                $"Видов: {rows.Count}; отмечено: {chosen.Length}; изменений: {changes}; ошибок: {errors.Count}. Двойной щелчок по предлагаемому имени — правка.";
            apply.IsEnabled=activeDocument&&!busy&&changes>0&&errors.Count==0;
            refresh.IsEnabled=legacy.IsEnabled=!busy&&activeDocument;
            analyze.IsEnabled=!busy&&activeDocument&&tab==1&&facts.Length>0;
            reset.IsEnabled=!busy&&rows.Count>0;
        }
        void SetControls()
        {
            tabs.IsEnabled=!busy;grid.IsEnabled=!busy;
            string sheetStatus=sheetPane.Status;sheetPane.Enable(activeDocument,busy);if(IsSheetTab){sheetPane.SetStatus(sheetStatus);return;}
            formula.IsEnabled=owner.IsEnabled=recipient.IsEnabled=assignment.IsEnabled=!busy;
            refresh.IsEnabled=legacy.IsEnabled=!busy&&activeDocument;
            analyze.IsEnabled=!busy&&activeDocument&&tab==1&&facts.Length>0;
            if(!closed){string previous=status.Text;ValidateRows();status.Text=previous;}
        }

        void ApplySheets(SheetNameFacts[] scope,SheetRenameRequest[] approved)
        {
            if(!IsSheetTab||busy||!activeDocument)return;
            var activeView=selectionView;
            Request(ui=>{
                int count=SheetNamingService.Apply(ui,document,activeView,scope,approved);
                var selected=SheetNamingService.Selected(ui.ActiveUIDocument);
                var numbers=SheetNamingService.All(document).Select(x=>(x.id,x.number)).ToArray();
                sheetPane.Snapshot(selected,numbers,true);
                signature=null;SetStatus($"Изменено листов: {count}. Проверьте номера и печать PDF.");
            });
        }

        void Apply()
        {
            CommitEditor();ValidateRows();if(!apply.IsEnabled)return;
            var plan=rows.Where(r=>r.Included).Select(r=>(id:r.Facts.Id,source:r.Before,name:r.After)).ToArray();
            var scope=facts.Select(f=>(f.Id,f.Name)).ToArray();
            var activeView=selectionView;
            int changes=plan.Count(x=>x.source!=x.name);
            if(MessageBox.Show(window,$"Переименовать {changes} вид(ов)? Будут использованы ровно показанные имена, включая ручные правки.","Переименование видов",MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK)return;
            Request(ui=>{
                RequireDocument(ui);
                SheetsService.RequireScope(ui,document,activeView,scope);
                if(document.IsReadOnly)throw new InvalidOperationException("Документ доступен только для чтения.");
                var resolved=new List<(DB.View v,string name)>();
                foreach(var p in plan)
                {
                    var v=document.GetElement(p.id) as DB.View;
                    if(v==null||v.IsTemplate||v is DB.ViewSheet||v.Name!=p.source)
                        throw new InvalidOperationException("Выделенные виды изменились. Обновите список и проверьте предложения.");
                    if(p.source!=p.name)resolved.Add((v,p.name));
                }
                var errors=ViewNamingRules.Validate(plan.Select(x=>(x.id,x.name)),AllNames(document));
                if(errors.Count>0)throw new InvalidOperationException("Обнаружен конфликт имён. Обновите список и исправьте предложения.");
                // Two-pass transaction permits swapping names; exact proposed names are never silently sanitized.
                RenameExact(document,resolved);
                foreach(var p in plan.Where(x=>x.source!=x.name))
                {
                    bool manual=drafts.TryGetValue(tab+":"+p.id,out var previous)&&previous.Manual!=null;
                    foreach(int i in Enumerable.Range(0,4))drafts.Remove(i+":"+p.id);
                    if(manual)drafts[tab+":"+p.id]=new ViewNameDraft{Source=p.name,Manual=p.name};
                }
                ReadSelection(ui,true,false);status.Text=$"Переименовано: {resolved.Count} вид(ов).";
            });
        }

        static void RenameExact(DB.Document doc,List<(DB.View v,string name)> resolved)
        {
            if(resolved.Count==0)return;
            using(var group=new DB.TransactionGroup(doc,"Переименование видов"))
            {
                if(group.Start()!=DB.TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать переименование.");
                using(var t=new DB.Transaction(doc,"Переименование видов"))
                {
                    if(t.Start()!=DB.TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать переименование.");
                    ModelEditSafety.Attach(t);
                    foreach(var x in resolved)x.v.Name="WFAS_TMP_"+Guid.NewGuid().ToString("N");
                    foreach(var x in resolved)x.v.Name=x.name;
                    if(resolved.Any(x=>x.v.Name!=x.name))throw new InvalidOperationException("Не подтверждены новые имена.");
                    if(t.Commit()!=DB.TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил переименование.");
                }
                if(resolved.Any(x=>!x.v.IsValidObject||x.v.Name!=x.name))
                    throw new InvalidOperationException("Не подтверждены новые имена после транзакции.");
                if(group.Assimilate()!=DB.TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил переименование.");
            }
        }

        public sealed class Row:INotifyPropertyChanged
        {
            internal readonly ViewNameFacts Facts;
            internal readonly ViewNameDraft Draft;
            readonly Action changed;
            string auto="",note="",error="";
            internal Row(ViewNameFacts facts,ViewNameDraft draft,Action changed){Facts=facts;Draft=draft;this.changed=changed;}
            public string Before=>Facts.Name;
            public string After{get=>Draft.Result(auto);set{if(value==After)return;Draft.Manual=value??"";Notify(nameof(After));Notify(nameof(Note));changed();}}
            public bool Included{get=>Draft.Included;set{if(Draft.Included==value)return;Draft.Included=value;Notify(nameof(Included));Notify(nameof(Note));changed();}}
            public string Note=>!Included?"Пропущено":error.Length>0?error:Draft.Manual!=null?"Ручная правка":note;
            internal void Update(ViewNameProposal proposal){auto=proposal.Name??"";note=proposal.Note??"";Notify(nameof(After));Notify(nameof(Note));}
            internal void SetError(string value){if(error==value)return;error=value;Notify(nameof(Note));}
            public event PropertyChangedEventHandler PropertyChanged;
            void Notify(string property)=>PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(property));
        }
    }
}
