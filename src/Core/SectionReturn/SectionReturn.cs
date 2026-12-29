using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using System.Windows;
using System.Windows.Controls;
using WpfTextBox = System.Windows.Controls.TextBox;
using WpfComboBox = System.Windows.Controls.ComboBox;
using WpfGrid = System.Windows.Controls.Grid;
using View = Autodesk.Revit.DB.View;

namespace VKiPT.Utilities
{
    /// <summary>Четыре кнопки: назначение хранится только для своей модели по UniqueId вида.</summary>
    public class SectionReturnOptions
    {
        public const int Count = SectionReturnPolicy.Count;
        internal SectionReturnPolicy.Binding[] Bindings = SectionReturnPolicy.Empty();
        internal string Key = "";
        static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities");
        static string LegacyPath => Path.Combine(Folder,"section_return.ini");
        static string ScopedPath(string key)=>Path.Combine(Folder,"SectionReturn",key+".ini");

        internal static string ModelKey(Document doc)
        {
            if(doc==null||!doc.IsValidObject||doc.IsFamilyDocument||doc.IsDetached||doc.IsLinked)return "";
            string uid=doc.ProjectInformation?.UniqueId;
            // A central/cloud path is common to local workshared copies. A copied
            // non-workshared project has a different path even if its UID survives.
            if(doc.IsModelInCloud)
            {
                var cloud=doc.GetCloudModelPath();
                var project=cloud.GetProjectGUID();var model=cloud.GetModelGUID();
                if(project==Guid.Empty||model==Guid.Empty)return "";
                return SectionReturnPolicy.ProjectKey("cloud",project.ToString("D")+"/"+model.ToString("D"),uid);
            }
            if(doc.IsWorkshared)
            {
                var central=doc.GetWorksharingCentralModelPath();
                if(central==null)return ""; // do not silently bind to an unrelated local copy
                return SectionReturnPolicy.ProjectKey("central",ModelPathUtils.ConvertModelPathToUserVisiblePath(central),uid);
            }
            return SectionReturnPolicy.ProjectKey("file",doc.PathName,uid);
        }

        internal static SectionReturnOptions Load(Document doc)
        {
            var o=new SectionReturnOptions{Key=ModelKey(doc)};
            if(string.IsNullOrEmpty(o.Key))return o;
            string path=ScopedPath(o.Key);
            if(File.Exists(path))o.Bindings=SectionReturnPolicy.ReadScoped(o.Key,File.ReadAllLines(path,Encoding.UTF8));
            else if(File.Exists(LegacyPath))o.Bindings=SectionReturnPolicy.ReadLegacy(File.ReadAllLines(LegacyPath,Encoding.UTF8));
            return o;
        }

        internal void Save(Document doc)
        {
            if(string.IsNullOrEmpty(Key)||ModelKey(doc)!=Key)throw new InvalidOperationException("Сохраните проект и откройте его настройки разрезов заново.");
            string path=ScopedPath(Key);Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                File.WriteAllLines(temp,SectionReturnPolicy.WriteScoped(Key,Bindings),new UTF8Encoding(false));
                if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
            }
            finally { if(File.Exists(temp))File.Delete(temp); }
        }
    }

    public static class SectionReturnService
    {
        const string Tab = "ВКиПТ Утилиты";
        static int? ribbonDocument;
        static string ribbonPath;
        static bool ribbonKnown;
        static long nextRibbonCheck;

        // The existing Revit Idling pump calls this; do not register another
        // app/view event or continuously read settings on every idle tick.
        internal static void RefreshRibbonForActiveDocument(UIApplication app)
        {
            long now=System.Diagnostics.Stopwatch.GetTimestamp();
            if(now<nextRibbonCheck)return;
            nextRibbonCheck=now+Math.Max(1,System.Diagnostics.Stopwatch.Frequency/3);
            int? id=null;string path="";
            try
            {
                var doc=app.ActiveUIDocument?.Document;
                if(doc!=null&&doc.IsValidObject){id=doc.GetHashCode();path=doc.PathName??"";}
            }
            catch{ }
            if(ribbonKnown&&ribbonDocument==id&&ribbonPath==path)return;
            ribbonKnown=true;ribbonDocument=id;ribbonPath=path;
            UpdateRibbon(app);
        }

        /// <summary>Подписи кнопок на ленте — по настройкам (в контексте Revit API).</summary>
        public static void UpdateRibbon(UIApplication app)
        {
            try
            {
                SectionReturnOptions o;
                try{o=SectionReturnOptions.Load(app.ActiveUIDocument?.Document);}
                catch(Exception ex){CrashLog.Write(ex,"вернуть разрез: настройки подписи");o=new SectionReturnOptions();}
                foreach (var p in app.GetRibbonPanels(Tab))
                    foreach (var it in p.GetItems().SelectMany(x => x is PulldownButton pd ? new RibbonItem[] { x }.Concat(pd.GetItems()) : new[] { x }))
                        for (int i = 0; i < SectionReturnOptions.Count; i++)
                            if (it.Name == "VKiPT_SecBack" + (i + 1))
                            {
                                try { it.ItemText = o.Bindings[i].Caption; } catch { }
                                try { it.ToolTip = "Перенести назначенный текущему проекту разрез в указанную точку плана. Назначение — в «Настройках разрезов»."; }
                                catch { }
                            }
            }
            catch { }
        }

        internal static bool IsSection(ViewSection v)=>v!=null&&v.IsValidObject&&!v.IsTemplate&&v.ViewType==ViewType.Section;

        // Display-name matches are candidates only. A Revit dependency from the
        // viewer to the target section proves the association; never guess IDs or
        // take the first match. If Revit cannot expose that dependency, abstain.
        static Element Marker(Document doc, ViewSection v)
        {
            var candidates=new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Viewers).WhereElementIsNotElementType()
                .Where(e=>e.Id!=v.Id&&e.Name==v.Name).ToList();
            var evidence=new List<SectionReturnPolicy.MarkerEvidence>();
            foreach(var c in candidates)
            {
                var item=new SectionReturnPolicy.MarkerEvidence{Id=c.Id.Value};
                try
                {
                    var dependent=c.GetDependentElements(null);
                    if(dependent!=null)
                    {
                        var related=dependent.Select(id=>doc.GetElement(id)).OfType<View>().Select(view=>view.Id).Distinct().ToArray();
                        bool containsTarget=related.Contains(v.Id);
                        // A mark controlling several views would be an ambiguous edit.
                        item.DependsOnSection=containsTarget&&related.Length==1;
                        item.Examined=!containsTarget||related.Length==1;
                    }
                }
                catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
                catch(Exception ex){CrashLog.Write(ex,"вернуть разрез: проверка назначения метки");}
                evidence.Add(item);
            }
            var id=SectionReturnPolicy.ResolveMarker(evidence);
            return id.HasValue?doc.GetElement(new ElementId(id.Value)):null;
        }

        static XYZ LineMid(ViewSection sec)
        {
            var bb=sec.CropBox;
            if(bb==null)throw new InvalidOperationException("Не удалось определить габариты назначенного разреза.");
            return bb.Transform.OfPoint(new XYZ((bb.Min.X+bb.Max.X)/2,(bb.Min.Y+bb.Max.Y)/2,bb.Max.Z));
        }

        static void VerifyMoved(Document doc,string sectionUid,XYZ expected)
        {
            var section=doc.GetElement(sectionUid) as ViewSection;
            if(!IsSection(section)||LineMid(section).DistanceTo(expected)>U.Mm(1))
                throw new InvalidOperationException("Revit не подтвердил перенос именно назначенного разреза в ожидаемое положение; операция будет отменена.");
        }

        public static Result Run(UIDocument uidoc, int index, ref string message)
        {
            const string title="Вернуть разрез";
            var doc=uidoc.Document;
            if(index<0||index>=SectionReturnOptions.Count||doc==null||!doc.IsValidObject||doc.IsFamilyDocument||uidoc.Application.ActiveUIDocument?.Document!=doc)return Result.Cancelled;
            var o=SectionReturnOptions.Load(doc);
            if(string.IsNullOrEmpty(o.Key)){TaskDialog.Show(title,"Сохраните текущий проект перед назначением разрезов.");return Result.Cancelled;}
            var binding=o.Bindings[index];
            if(string.IsNullOrEmpty(binding.UniqueId))
            {
                TaskDialog.Show(title,string.IsNullOrWhiteSpace(binding.Name)?"Для текущего проекта разрез не задан. Выберите его в «Настройках разрезов».":
                    $"Найдена старая настройка «{binding.Name}», но она не привязана к модели. Подтвердите её в «Настройках разрезов».");
                return Result.Cancelled;
            }
            if(!(doc.ActiveView is ViewPlan plan)||plan.GenLevel==null||plan.IsTemplate||doc.IsReadOnly||doc.IsModifiable)
            {TaskDialog.Show(title,"Откройте редактируемый план этажа; разрез переносится на его уровень.");return Result.Cancelled;}
            var sec=doc.GetElement(binding.UniqueId) as ViewSection;
            if(!IsSection(sec)){TaskDialog.Show(title,$"Назначенный разрез «{binding.Name}» больше недоступен. Выберите его заново в настройках текущего проекта.");return Result.Cancelled;}
            string name=sec.Name;var marker=Marker(doc,sec);
            if(marker==null||!marker.IsValidObject){TaskDialog.Show(title,$"Нельзя однозначно подтвердить обозначение разреза «{name}» в модели. Ничего не перемещено.");return Result.Cancelled;}
            if(marker.Pinned){TaskDialog.Show(title,$"Обозначение разреза «{name}» закреплено. Ничего не перемещено.");return Result.Cancelled;}
            string markerUid=marker.UniqueId;var planId=plan.Id;

            XYZ click;
            try { click=uidoc.Selection.PickPoint($"Укажите место для разреза «{name}»"); }
            catch(Autodesk.Revit.Exceptions.OperationCanceledException){return Result.Cancelled;}
            if(!doc.IsValidObject||doc.IsReadOnly||doc.IsModifiable||uidoc.Application.ActiveUIDocument?.Document!=doc||SectionReturnOptions.ModelKey(doc)!=o.Key||
                !(doc.ActiveView is ViewPlan currentPlan)||currentPlan.Id!=planId||currentPlan.GenLevel==null||currentPlan.IsTemplate)
                throw new InvalidOperationException("Текущий документ или план изменился. Повторите команду.");
            sec=doc.GetElement(binding.UniqueId) as ViewSection;
            if(!IsSection(sec))throw new InvalidOperationException("Назначенный разрез изменён или удалён. Повторите команду.");
            marker=Marker(doc,sec);
            if(marker==null||!marker.IsValidObject||marker.UniqueId!=markerUid||marker.Pinned)
                throw new InvalidOperationException("Обозначение разреза изменилось, закреплено или неоднозначно. Ничего не перемещено.");

            // Preserve the established section-center and level-offset algorithm.
            XYZ lineMid=LineMid(sec);
            var levels=new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l=>l.ProjectElevation).ToList();
            var oldLevel=levels.LastOrDefault(l=>l.ProjectElevation<=lineMid.Z+1e-6)??levels.FirstOrDefault();
            double dz=oldLevel==null?0:currentPlan.GenLevel.ProjectElevation-oldLevel.ProjectElevation;
            var delta=new XYZ(click.X-lineMid.X,click.Y-lineMid.Y,dz);
            if(delta.GetLength()<1e-6)return Result.Succeeded;
            XYZ expected=lineMid+delta;
            using(var group=new TransactionGroup(doc,title))
            {
                if(group.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать перенос разреза.");
                using(var tr=new Transaction(doc,title))
                {
                    if(tr.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать транзакцию переноса.");
                    var guard=ModelEditSafety.Attach(tr);
                    ElementTransformUtils.MoveElement(doc,marker.Id,delta);
                    doc.Regenerate();VerifyMoved(doc,binding.UniqueId,expected);
                    if(tr.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit отменил перенос разреза. "+guard.Reason);
                }
                VerifyMoved(doc,binding.UniqueId,expected);
                if(group.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Не удалось завершить перенос разреза.");
            }
            return Result.Succeeded;
        }
    }

    public abstract class SectionReturnCommand : IExternalCommand
    {
        protected abstract int Index { get; }
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var uidoc = data.Application.ActiveUIDocument;
            if (uidoc?.Document == null) return Result.Cancelled;
            try { return SectionReturnService.Run(uidoc, Index, ref message); }
            catch (Exception ex) { message = ex.Message; CrashLog.Write(ex,"вернуть разрез"); TaskDialog.Show("Вернуть разрез — ошибка", ex.Message); return Result.Failed; }
        }
    }

    [Transaction(TransactionMode.Manual)] public class SectionReturn1Command : SectionReturnCommand { protected override int Index => 0; }
    [Transaction(TransactionMode.Manual)] public class SectionReturn2Command : SectionReturnCommand { protected override int Index => 1; }
    [Transaction(TransactionMode.Manual)] public class SectionReturn3Command : SectionReturnCommand { protected override int Index => 2; }
    [Transaction(TransactionMode.Manual)] public class SectionReturn4Command : SectionReturnCommand { protected override int Index => 3; }

    /// <summary>Настройки: подпись каждой кнопки и разрез, который она возвращает.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class SectionReturnSettingsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            try
            {
                var doc=data.Application.ActiveUIDocument?.Document;
                var o=SectionReturnOptions.Load(doc);
                if(string.IsNullOrEmpty(o.Key)){TaskDialog.Show("Вернуть разрез","Откройте и сохраните проект для назначения разрезов.");return Result.Cancelled;}
                var sections=new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>().Where(SectionReturnService.IsSection)
                    .Select(v=>new Choice(v.Name,v.UniqueId)).OrderBy(v=>v.Name,NaturalComparer.Instance).ToList();
                var dialog=new FluentDialog(data.Application.MainWindowHandle,"Вернуть разрез — настройки",760,560,580,420);
                var body=new StackPanel();
                body.Children.Add(dialog.Text("Назначения сохраняются только для текущего проекта. Переименование назначенного разреза не меняет его привязку.",13,dialog.Muted));
                var names=new WpfTextBox[SectionReturnOptions.Count];
                var combos=new WpfComboBox[SectionReturnOptions.Count];
                for(int i=0;i<SectionReturnOptions.Count;i++)
                {
                    var saved=o.Bindings[i];
                    var row=new WpfGrid{Margin=new Thickness(3,6,3,6)};
                    row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2,GridUnitType.Star)});
                    row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(3,GridUnitType.Star)});
                    var left=new StackPanel();left.Children.Add(dialog.Text("Подпись кнопки "+(i+1),12,dialog.Muted));
                    names[i]=dialog.Edit(saved.Caption,128);left.Children.Add(names[i]);row.Children.Add(left);
                    var right=new StackPanel();right.Children.Add(dialog.Text("Разрез",12,dialog.Muted));
                    var choices=new List<Choice>{new Choice("<не задан>","")};
                    choices.AddRange(sections);
                    var selected=string.IsNullOrEmpty(saved.UniqueId)?null:sections.FirstOrDefault(v=>v.UniqueId==saved.UniqueId);
                    if(selected==null&&(!string.IsNullOrEmpty(saved.UniqueId)||!string.IsNullOrWhiteSpace(saved.Name)))
                    {
                        string label=string.IsNullOrEmpty(saved.UniqueId)?"Старая настройка (выберите заново): ":"Разрез недоступен (выберите заново): ";
                        selected=new Choice(label+saved.Name,saved.UniqueId,true,saved.Name);choices.Insert(1,selected);
                    }
                    combos[i]=FluentTable.Combo(dialog,choices);
                    combos[i].SelectedItem=selected??choices[0];
                    right.Children.Add(combos[i]);WpfGrid.SetColumn(right,1);row.Children.Add(right);
                    body.Children.Add(dialog.Panel(row));
                }
                body.Children.Add(dialog.Text("Старые имена показаны для справки и не активируются автоматически. Для привязки выберите фактический разрез из списка. При нажатии кнопки разрез переносится на указанный план и его уровень.",12,dialog.Muted));
                dialog.SetBody(dialog.Scroll(body));
                dialog.SetActions("Сохранить",()=>{
                    try
                    {
                        if(data.Application.ActiveUIDocument?.Document!=doc||SectionReturnOptions.ModelKey(doc)!=o.Key)
                            throw new InvalidOperationException("Текущий проект изменился. Откройте настройки заново.");
                        for(int i=0;i<SectionReturnOptions.Count;i++)
                        {
                            var c=combos[i].SelectedItem as Choice;
                            if(c==null)throw new InvalidOperationException("Выберите разрез или «не задан».");
                            var saved=o.Bindings[i];
                            saved.Caption=string.IsNullOrWhiteSpace(names[i].Text)?SectionReturnPolicy.DefaultLabel(i):names[i].Text.Trim();
                            if(!c.Unresolved)
                            {
                                if(!string.IsNullOrEmpty(c.UniqueId)&&!SectionReturnService.IsSection(doc.GetElement(c.UniqueId) as ViewSection))
                                    throw new InvalidOperationException("Выбранный разрез больше недоступен. Откройте настройки заново.");
                                saved.UniqueId=c.UniqueId;saved.Name=string.IsNullOrEmpty(c.UniqueId)?"":c.Name;
                            }
                            // Keeping an unresolved placeholder retains only its previous
                            // assignment; a legacy name never becomes a UID on save.
                        }
                        o.Save(doc);SectionReturnService.UpdateRibbon(data.Application);return true;
                    }
                    catch(Exception ex){TaskDialog.Show("Вернуть разрез — настройки","Не удалось сохранить: "+ex.Message);return false;}
                });
                return dialog.ShowDialog()==true?Result.Succeeded:Result.Cancelled;
            }
            catch(Exception ex){message=ex.Message;CrashLog.Write(ex,"вернуть разрез: настройки");TaskDialog.Show("Вернуть разрез — настройки",ex.Message);return Result.Failed;}
        }

        sealed class Choice
        {
            internal readonly string Name,UniqueId;
            internal readonly bool Unresolved;
            readonly string label;
            internal Choice(string label,string id,bool unresolved=false,string name=null)
            {this.label=label;Name=name??label;UniqueId=id??"";Unresolved=unresolved;}
            public override string ToString()=>label;
        }
    }
}
