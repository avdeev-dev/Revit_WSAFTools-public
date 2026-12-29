using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities
{
    internal sealed class LoiOptions
    {
        internal FpScope Scope;
        internal bool System,Floor,Location,Kit,Diameter,Size;
        internal string KitValue;
        internal long LinkId;
    }
    internal sealed class LoiLinkChoice
    {
        internal long Id;
        internal string Label;
        public override string ToString()=>Label;
    }
    internal sealed class LoiOutcome
    {
        internal FpResult Result=new FpResult();
        internal int Issues,Elements;
        internal bool Cancelled;
        internal List<string> Notes=new List<string>();
        internal void Issue(Element e,string param,string reason)
        {
            Issues++;
            if(Result.Errors.Count>=10000)return;
            Result.Errors.Add(new FpError{Id=e.Id.Value,Family=FamilyParamFiller.FamilyName(e.Document,e),
                Type=e.Document.GetElement(e.GetTypeId())?.Name??"",Where=e is FamilyInstance fi&&fi.SuperComponent!=null?"Вложенное семейство":"Элемент",
                What=param,Reason=reason});
        }
    }
    internal static class LoiFillService
    {
        internal const string System="SMNX_Имя системы",Floor="SMNX_Этаж",Building="SMNX_Номер корпуса",
            Section="SMNX_Номер секции",Kit="SMNX_Комплект",Diameter="SMNX_Диаметр_Число",Size="SMNX_Размер";
        private sealed class Item
        {
            internal Element Element;
            internal bool Nested;
            internal long Root;
            internal string FloorName,BuildingCode,SectionCode,SizeText;
            internal double? DiameterMm;
            internal bool DiameterRule,SizeRule;
        }
        internal static List<LoiLinkChoice> Links(Document doc)=>
            new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>()
                .Where(x=>x.GetLinkDocument()!=null).OrderBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase)
                .Select(x=>new LoiLinkChoice{Id=x.Id.Value,Label=x.Name+" [ID "+x.Id.Value+"]"}).ToList();
        private static IEnumerable<FamilyInstance> Descendants(Document doc,FamilyInstance parent,HashSet<ElementId> seen)
        {
            // Iterate instead of recursion to handle shared families of any
            // depth and guard malformed/cyclic subcomponent sets.
            var queue=new Queue<FamilyInstance>();queue.Enqueue(parent);
            seen.Add(parent.Id);
            while(queue.Count>0)
            {
                var node=queue.Dequeue();
                foreach(var id in node.GetSubComponentIds())
                    if(seen.Add(id)&&doc.GetElement(id) is FamilyInstance sub)
                    {
                        queue.Enqueue(sub);
                        if(FamilyParamFiller.IsLoiCategory(sub))yield return sub;
                    }
            }
        }
        internal static List<Element> Roots(UIDocument uidoc,FpScope scope)
        {
            var items=FamilyParamFiller.Collect(uidoc,scope);
            var ids=new HashSet<ElementId>(items.Select(e=>e.Id));
            return items.Where(e=>{
                Element parent=(e as FamilyInstance)?.SuperComponent;
                while(parent!=null)
                {
                    if(ids.Contains(parent.Id))return false;
                    parent=(parent as FamilyInstance)?.SuperComponent;
                }
                return true;
            }).ToList();
        }
        private static List<Item> Items(Document doc,List<Element> roots)
        {
            var result=new List<Item>();var seen=new HashSet<ElementId>();
            foreach(var e in roots)
            {
                if(seen.Contains(e.Id))continue;
                result.Add(new Item{Element=e,Root=e.Id.Value});
                if(e is FamilyInstance f)
                    foreach(var sub in Descendants(doc,f,seen))result.Add(new Item{Element=sub,Root=e.Id.Value,Nested=true});
                else seen.Add(e.Id);
            }
            return result;
        }
        private static string RawSystem(Element e)
        {
            var p=e.get_Parameter(BuiltInParameter.RBS_SYSTEM_ABBREVIATION_PARAM);
            return p?.AsString()??LoiParameterAccess.Exact(e,InsulationData.ParamAbbrev)?.AsString()??"";
        }
        private static double?[] FittingDiameters(Element e)=>new[]{1,2,3}.Select(i=>LoiParameterAccess.DiameterMm(LoiParameterAccess.Source(e,"SMNX_Диаметр_"+i))).ToArray();
        private static bool Cat(Element e,BuiltInCategory category)=>e.Category!=null&&e.Category.Id.Value==(long)category;
        // Choice dialog is called before opening the transaction. If cancelled,
        // none of the six rules is partially applied. Ambiguous systems are written last.
        internal static LoiOutcome Fill(UIDocument uidoc,LoiOptions options,Func<List<LoiSystemChoice>,(bool accepted,bool remember)> choose,IProgressSink progress,Func<ParameterPreview,bool> confirm)
        {
            var doc=uidoc.Document;var report=new LoiOutcome();
            if(options.Kit&&string.IsNullOrWhiteSpace(options.KitValue))throw new InvalidOperationException("Введите значение SMNX_Комплект.");
            var roots=Roots(uidoc,options.Scope);
            var items=Items(doc,roots);report.Elements=items.Count;
            if(items.Count==0)return report;
            LoiSpatialForms forms=null;
            if(options.Location)
            {
                forms=new LoiSpatialForms(doc.GetElement(new ElementId(options.LinkId)) as RevitLinkInstance);
                report.Notes.Add($"Форм КФП с кодами: {forms.Count}; без кодов: {forms.MissingCodes}; без достоверной геометрии: {forms.InvalidGeometry}.");
                if(forms.Count==0||forms.InvalidGeometry>0)
                    report.Notes.Add("Корпус и секция не изменены: нет полного набора пригодных форм КФП.");
            }
            var levels=options.Floor?new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
                .Select(l=>(l.ProjectElevation,LoiRules.FloorName(l.Name))).Where(x=>x.Item2!=null).ToArray():Array.Empty<(double,string)>();
            if(options.Floor&&levels.Length==0)report.Notes.Add("Не найдено уровней с именем «Этаж …» или «Кровля».");
            var resolved=new Dictionary<long,string>();
            var ambiguous=new HashSet<long>();var choices=new List<LoiSystemChoice>();
            var memory=new LoiChoiceStore();bool remember=false;
            if(options.System)
            {
                string project=doc.ProjectInformation.UniqueId;
                var bySource=new Dictionary<long,(Element parent,List<Element> roots)>();
                foreach(var root in roots)
                {
                    Element source=root;
                    while(source is FamilyInstance f&&f.SuperComponent!=null)source=f.SuperComponent;
                    if(!bySource.TryGetValue(source.Id.Value,out var group))
                        bySource[source.Id.Value]=group=(source,new List<Element>());
                    group.roots.Add(root);
                }
                var pending=new Dictionary<long,List<Element>>();
                foreach(var group in bySource.Values)
                {
                    var source=group.parent;string raw=RawSystem(source);var values=LoiRules.SystemChoices(raw);
                    if(values.Length==0){foreach(var root in group.roots)report.Issue(root,System,"Параметр «Сокращение для системы» не заполнен.");continue;}
                    if(values.Length==1){foreach(var root in group.roots)resolved[root.Id.Value]=values[0];continue;}
                    foreach(var root in group.roots)ambiguous.Add(root.Id.Value);
                    var row=new LoiSystemChoice{Id=source.Id.Value,Family=FamilyParamFiller.FamilyName(doc,source),
                        Type=doc.GetElement(source.GetTypeId())?.Name??"",Source=raw,Options=values,Key=project+"|"+source.UniqueId};
                    row.Selected=memory.Find(row);
                    if(row.Selected==null){choices.Add(row);pending[row.Id]=group.roots;}
                    else foreach(var root in group.roots)resolved[root.Id.Value]=row.Selected;
                }
                if(choices.Count>0)
                {
                    var decision=choose(choices);if(!decision.accepted){report.Cancelled=true;return report;}
                    remember=decision.remember;
                    foreach(var row in choices)
                    {
                        if(!row.Options.Contains(row.Selected,StringComparer.Ordinal))throw new InvalidOperationException("Не выбран код системы для ID "+row.Id);
                        foreach(var root in pending[row.Id])resolved[root.Id.Value]=row.Selected;
                    }
                }
            }

            // Prepare geometric and dimensional values before changing the model.
            progress.Phase("Анализ расположения и размеров",items.Count);
            int index=0;
            foreach(var item in items)
            {
                var e=item.Element;progress.Report(++index);
                if(options.Floor||options.Location)
                {
                    try
                    {
                        if(options.Floor)
                        {
                            var floorPoint=LoiSpatialForms.FloorPosition(e);
                            if(floorPoint!=null)item.FloorName=LoiRules.FloorAt(floorPoint.Z,levels,0.001);
                        }
                        var point=options.Location?LoiSpatialForms.Position(e):null;
                        if(options.Location&&point!=null&&forms.Count>0&&forms.InvalidGeometry==0)
                        {
                            var r=forms.Locate(point);
                            if(r.HasValue){item.BuildingCode=r.Value.building;item.SectionCode=r.Value.section;}
                        }
                    }
                    catch(Exception ex){report.Issue(e,options.Floor?Floor:Building,"Не удалось проверить геометрию: "+ex.Message);}
                }
                if(Cat(e,BuiltInCategory.OST_PipeCurves)&&options.Diameter)
                {
                    item.DiameterRule=true;
                    item.DiameterMm=LoiParameterAccess.DiameterMm(e.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM));
                }
                else if(Cat(e,BuiltInCategory.OST_PipeFitting)&&(options.Diameter||options.Size))
                {
                    var values=FittingDiameters(e);
                    if(options.Diameter){item.DiameterRule=true;item.DiameterMm=LoiRules.FittingDiameter(values);}
                    if(options.Size)
                    {
                        item.SizeRule=true;
                        item.SizeText=LoiRules.FittingSize(FamilyParamFiller.FamilyName(doc,e),
                            InsulationData.Size(e),values);
                    }
                }
            }
            void Text(Item x,string name,string value,Parameter parameter=null)
            {
                if(value==null){report.Issue(x.Element,name,"Не удалось однозначно определить значение; прежнее значение сохранено.");return;}
                Write(x,name,()=>LoiParameterAccess.SetText(parameter??LoiParameterAccess.Exact(x.Element,name),value,out bool same,out string error)?(true,same,null):(false,false,error),report);
            }
            void SystemValue(Item x)
            {
                if(!resolved.TryGetValue(x.Root,out string value))return;
                Write(x,System,()=>LoiParameterAccess.SetText(LoiParameterAccess.SystemDestination(x.Element),value,out bool same,out string error)?(true,same,null):(false,false,error),report);
            }
            // All geometry and choices are resolved by the established algorithm above.
            // No setter is invoked while displaying the proposed instance values.
            ParameterPreview Preview()
            {
                var preview=new ParameterPreview();
                preview.AddUnresolved(report.Result.Errors);
                preview.AddUnlistedIssues(report.Issues-report.Result.Errors.Count);
                preview.Notes.AddRange(report.Notes);
                foreach(var item in items)
                {
                    preview.Consider(item.Element);
                    if(options.System&&resolved.TryGetValue(item.Root,out string code))
                        preview.Text(LoiParameterAccess.SystemDestination(item.Element),item.Element,System,code);
                    if(options.Floor)preview.Text(LoiParameterAccess.Exact(item.Element,Floor),item.Element,Floor,item.FloorName);
                    if(options.Location&&forms.Count>0&&forms.InvalidGeometry==0)
                    {
                        preview.Text(LoiParameterAccess.Exact(item.Element,Building),item.Element,Building,item.BuildingCode);
                        preview.Text(LoiParameterAccess.Exact(item.Element,Section),item.Element,Section,item.SectionCode);
                    }
                    if(options.Kit)preview.Text(LoiParameterAccess.Exact(item.Element,Kit),item.Element,Kit,options.KitValue.Trim());
                    if(item.DiameterRule)preview.Diameter(LoiParameterAccess.Exact(item.Element,Diameter),item.Element,Diameter,item.DiameterMm);
                    if(item.SizeRule)preview.Text(LoiParameterAccess.Exact(item.Element,Size),item.Element,Size,string.IsNullOrWhiteSpace(item.SizeText)?null:item.SizeText);
                }
                return preview;
            }
            var viewId=doc.ActiveView.Id;
            var initialIds=new HashSet<ElementId>(roots.Select(x=>x.Id));
            var preflight=Preview();
            if(!confirm(preflight)){report.Cancelled=true;return report;}
            progress.Phase("Заполнение LOI ОПР",items.Count);
            if(!doc.IsValidObject||doc.IsReadOnly||doc.IsModifiable||uidoc.Application.ActiveUIDocument?.Document!=doc||(options.Scope==FpScope.ActiveView&&doc.ActiveView.Id!=viewId)||
                !initialIds.SetEquals(Roots(uidoc,options.Scope).Select(x=>x.Id))||!preflight.Matches(Preview()))
                throw new InvalidOperationException("Модель или область изменилась после предпросмотра. Повторите заполнение LOI.");
            using(var t=new Transaction(doc,"Заполнение LOI ОПР"))
            {
                if(t.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать транзакцию.");
                var guard=ModelEditSafety.Attach(t);
                index=0;
                foreach(var item in items)
                {
                    progress.Report(++index);
                    if(options.System&&!ambiguous.Contains(item.Root))SystemValue(item);
                    if(options.Floor)Text(item,Floor,item.FloorName);
                    if(options.Location&&forms.Count>0&&forms.InvalidGeometry==0)
                    {Text(item,Building,item.BuildingCode);Text(item,Section,item.SectionCode);}
                    if(options.Kit)Text(item,Kit,options.KitValue.Trim());
                    if(item.DiameterRule)
                        Write(item,Diameter,()=>LoiParameterAccess.SetDiameter(LoiParameterAccess.Exact(item.Element,Diameter),item.DiameterMm,out bool same,out string error)?(true,same,null):(false,false,error),report);
                    if(item.SizeRule)
                        Text(item,Size,string.IsNullOrWhiteSpace(item.SizeText)?null:item.SizeText);
                }
                if(options.System)
                    foreach(var item in items.Where(x=>ambiguous.Contains(x.Root)))SystemValue(item);
                if(t.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил запись LOI. "+guard.Reason);
            }
            if(choices.Count>0)memory.SaveChoices(choices,remember);
            return report;
        }
        private static void Write(Item item,string name,Func<(bool ok,bool same,string error)> action,LoiOutcome report)
        {
            try
            {
                var r=action();
                if(!r.ok)report.Issue(item.Element,name,r.error);
                else if(r.same)report.Result.Same++;
                else if(item.Nested)report.Result.NestedSet++;
                else report.Result.Set++;
            }
            catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
            catch(Autodesk.Revit.Exceptions.OperationCanceledException){throw;}
            catch(OperationCanceledException){throw;}
            catch(Exception ex){report.Issue(item.Element,name,ex.Message);}
        }
        // Only selected parent families. Parameter list is taken from the live
        // selection, not from stale manual grouping rows. Type sources may be read;
        // never modify a nested type (would affect instances outside selection).
        internal static List<FpParam> TransferChoices(IEnumerable<Element> roots)
        {
            var dict=new Dictionary<string,FpParam>(StringComparer.Ordinal);
            foreach(var e in roots.OfType<FamilyInstance>())
            {
                void Add(Element owner,bool type)
                {
                    if(owner==null)return;
                    foreach(Parameter p in owner.Parameters)
                        if(p.Definition!=null&&p.HasValue&&(p.StorageType==StorageType.String||p.StorageType==StorageType.Double||p.StorageType==StorageType.Integer))
                        {
                            var x=new FpParam{Name=p.Definition.Name,IsType=type};dict[x.Display]=x;
                        }
                }
                Add(e,false);Add(e.Symbol,true);
            }
            return dict.Values.OrderBy(x=>x.IsType).ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        internal static LoiOutcome Transfer(UIDocument uidoc,List<Element> roots,List<FpParam> selected,IProgressSink progress)
        {
            var report=new LoiOutcome();var doc=uidoc.Document;
            if(selected.Count==0)return report;
            var seen=new HashSet<ElementId>();
            using(var t=new Transaction(doc,"Перенести параметры во вложенные семейства"))
            {
                if(t.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать транзакцию.");
                int done=0;progress.Phase("Перенос параметров",roots.Count);
                foreach(var root in roots.OfType<FamilyInstance>())
                {
                    progress.Report(++done);
                    var parameters=selected.Select(p=>(param:p,source:LoiParameterAccess.Exact(p.IsType?(Element)root.Symbol:root,p.Name))).ToArray();
                    foreach(var sub in Descendants(doc,root,seen))
                    {
                        report.Elements++;
                        var item=new Item{Element=sub,Nested=true,Root=root.Id.Value};
                        foreach(var p in parameters)
                        {
                            var source=p.source;
                            Parameter target=source!=null&&source.IsShared?sub.get_Parameter(source.GUID):LoiParameterAccess.Exact(sub,p.param.Name);
                            Write(item,p.param.Display,()=>LoiParameterAccess.Copy(source,target,out bool same,out string error)?(true,same,null):(false,false,error),report);
                        }
                    }
                }
                if(t.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил перенос параметров.");
            }
            return report;
        }
    }
}
