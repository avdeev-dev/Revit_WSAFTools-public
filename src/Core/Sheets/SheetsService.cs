using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using VKiPT.Utilities.Documentation;

namespace VKiPT.Utilities
{
    public class SheetOptions
    {
        public ElementId TitleBlockTypeId = ElementId.InvalidElementId;
        public string NumberStart = "1";
        public string NameMask = "{view}";
        public bool OnePerView, AutoSplit, RepeatMultiPlace;
        public string GroupParam = "SMNX_Группа вида", GroupValue = "", SetParam = "SMNX_Комплект", SetValue = "";
        public ElementId ViewportTypeId = ElementId.InvalidElementId;
        public bool Open = true;
        // отступы рабочей области внутри рамки, мм бумаги
        public double MarginLeft = 25, MarginRight = 10, MarginTop = 10, MarginBottom = 60, Gap = 10;
    }

    public static class SheetsService
    {
        /// <summary>Виды, выделенные в диспетчере проекта (без шаблонов и листов).</summary>
        public static List<View> SelectedViews(UIDocument uidoc, bool includeSheets = false) =>
            uidoc.Selection.GetElementIds().Select(uidoc.Document.GetElement).OfType<View>()
                .Where(v => !v.IsTemplate && (includeSheets || !(v is ViewSheet)) &&
                            v.ViewType != ViewType.ProjectBrowser && v.ViewType != ViewType.SystemBrowser && v.ViewType != ViewType.Internal)
                .OrderBy(v => v.Name, NaturalComparer.Instance).ToList();

        internal static Parameter UniqueParameter(Element element,string name)
        {
            if(string.IsNullOrWhiteSpace(name))return null;
            var parameters=element.GetParameters(name.Trim()).GroupBy(p=>p.Id).Select(g=>g.First()).ToArray();
            return parameters.Length==1?parameters[0]:null;
        }

        internal static void RequireScope(UIApplication app,Document doc,ElementId activeView,
            IEnumerable<(string id,string name)> before,bool includeSheets=false)
        {
            var ui=app.ActiveUIDocument;
            if(doc==null||!doc.IsValidObject||doc.IsReadOnly||ui?.Document==null||!ui.Document.Equals(doc)||
                ui.ActiveView?.Id!=activeView||
                !SheetPlacementPolicy.SameScope(before,SelectedViews(ui,includeSheets).Select(v=>(v.UniqueId,v.Name))))
                throw new InvalidOperationException("Документ, активный вид или выделение изменились. Запустите проверку снова.");
        }

        static readonly char[] Bad = "\\:{}[]|;<>?`~".ToCharArray();
        public static string Clean(string s)
        {
            foreach (char c in Bad) s = s.Replace(c, '_');
            return s.Trim();
        }

        /// <summary>Следующий номер листа: «префикс + число + 1» от самого большого номера с тем же префиксом.</summary>
        public static string NextNumber(Document doc, string start)
        {
            return NextNumber(new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Select(s=>s.SheetNumber),StringComparer.OrdinalIgnoreCase),start);
        }

        static string NextNumber(HashSet<string> taken,string start)
        {
            string n = string.IsNullOrWhiteSpace(start) ? "1" : start.Trim();
            for (int k = 0; k < 10000 && taken.Contains(n); k++) n = Increment(n);
            if(taken.Contains(n))throw new InvalidOperationException("Не удалось подобрать свободный номер листа.");
            return n;
        }

        static readonly Regex Tail = new Regex(@"^(.*?)(\d+)$");
        public static string Increment(string number)
        {
            var m = Tail.Match(number);
            if (!m.Success) return number + ".1";
            string digits = m.Groups[2].Value;
            var chars=digits.ToCharArray();
            for(int i=chars.Length-1;i>=0;i--)
            {
                if(chars[i]<'0'||chars[i]>'9')return number+".1";
                if(chars[i]=='9'){chars[i]='0';continue;}
                chars[i]++;
                return m.Groups[1].Value+new string(chars);
            }
            return m.Groups[1].Value+"1"+new string(chars);
        }

        public static string SuggestStart(Document doc)
        {
            var nums = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                .Select(s => s.SheetNumber).Where(s => Tail.IsMatch(s)).ToList();
            if (nums.Count == 0) return "1";
            var last = nums.OrderBy(s => s, NaturalComparer.Instance).Last();
            return NextNumber(doc, Increment(last));
        }

        // ------------------------------------------------------------ размещение на новых листах

        public static List<string> Place(Document doc, List<View> views, SheetOptions o, out ViewSheet first)
        {
            if(views==null||views.Count==0||views.Count>200)throw new InvalidOperationException("Выберите от 1 до 200 видов.");
            if(new[]{o.MarginLeft,o.MarginRight,o.MarginTop,o.MarginBottom,o.Gap}.Any(v=>v<0||double.IsNaN(v)||double.IsInfinity(v)))throw new InvalidOperationException("Недопустимые отступы.");
            if(doc==null||!doc.IsValidObject||doc.IsReadOnly||views.Any(v=>v==null||!v.IsValidObject||!doc.Equals(v.Document)||v.IsTemplate||v is ViewSheet)||
                views.Select(v=>v.Id).Distinct().Count()!=views.Count)
                throw new InvalidOperationException("Выбранные виды или документ недоступны.");
            int requested=views.Count;
            var log=new List<string>();
            first=null;
            int placed=0,skipped=0,sheets=0,index=0;
            var existing=new Dictionary<ElementId,HashSet<string>>();
            void Record(ElementId viewId,ElementId sheetId)
            {
                if(!existing.TryGetValue(viewId,out var destinations))existing[viewId]=destinations=new HashSet<string>();
                destinations.Add((doc.GetElement(sheetId) as ViewSheet)?.SheetNumber??sheetId.ToString());
            }
            foreach(var vp in new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>())
                Record(vp.ViewId,vp.SheetId);
            foreach(var schedule in new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
                if(!schedule.IsTitleblockRevisionSchedule)Record(schedule.ScheduleId,schedule.OwnerViewId);
            var candidates=new List<View>();
            foreach(var v in views)
            {
                bool wasPlaced=existing.TryGetValue(v.Id,out var destinations);
                // Revit also reports partial placements (e.g. split schedule segments).
                var status=v.GetPlacementOnSheetStatus();
                wasPlaced=wasPlaced||status==ViewPlacementOnSheetStatus.CompletelyPlaced||
                    status==ViewPlacementOnSheetStatus.PartiallyPlaced;
                if(status==ViewPlacementOnSheetStatus.NotApplicable)
                {
                    skipped++;
                    log.Add($"«{v.Name}»: Revit не допускает размещение на листе.");
                }
                else if(v is ViewSchedule filtered&&filtered.Definition.IsFilteredBySheet&&!wasPlaced&&!o.RepeatMultiPlace)
                {
                    // Autodesk documents that a sheet-filtered primary schedule has no instances of its own.
                    // Do not infer absence of all derived placements from the primary schedule alone.
                    skipped++;
                    log.Add($"«{v.Name}»: фильтрация по листу; отсутствие производных размещений не подтверждено. Разрешите размещение явно.");
                }
                else if(!SheetPlacementPolicy.CanPlace(wasPlaced,v is ViewSchedule||v.ViewType==ViewType.Legend,o.RepeatMultiPlace))
                {
                    skipped++;
                    string numbers=destinations==null?" (номер листа не определён)":" на листах "+string.Join(", ",destinations.OrderBy(x=>x));
                    log.Add($"«{v.Name}»: уже размещён полностью или частично{numbers}.");
                }
                else candidates.Add(v);
            }
            views=candidates;
            var expected=new List<(ElementId sheet,string number,string name,List<(ElementId id,ElementId view)> placements,List<(ElementId id,string value)> text)>();
            string number=o.NumberStart;
            var taken=new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Select(s=>s.SheetNumber),StringComparer.OrdinalIgnoreCase);
            using(var t=new Transaction(doc,"Виды на новый лист"))
            {
                if(t.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать создание листов.");
                ModelEditSafety.Attach(t);
                while(index<views.Count)
                {
                    using(var page=new SubTransaction(doc))
                    {
                        if(page.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать лист.");
                        var sheet=ViewSheet.Create(doc,o.TitleBlockTypeId);
                        string candidate=NextNumber(taken,number);
                        sheet.SheetNumber=candidate;
                        doc.Regenerate();
                        var area=WorkingArea(doc,sheet,o);
                        var packing=new SheetPacking(area,U.Mm(o.Gap),U.Mm(0.1));
                        var onPage=new List<View>();
                        var accepted=new List<(ElementId id,View view)>();
                        int begin=index;
                        while(index<views.Count)
                        {
                            var v=views[index];
                            var result=TryPlace(doc,sheet,v,o,packing,out var why,out var placedId);
                            if(result==PlaceState.Full&&o.AutoSplit&&packing.Count>0)break;
                            index++;
                            if(result==PlaceState.Placed){onPage.Add(v);accepted.Add((placedId,v));}
                            else{skipped++;log.Add($"«{v.Name}»: {why}");}
                            if(o.OnePerView)break;
                        }
                        if(index==begin)throw new InvalidOperationException("Не удалось продолжить раскладку.");
                        if(onPage.Count==0)
                        {
                            if(page.RollBack()!=TransactionStatus.RolledBack)throw new InvalidOperationException("Не удалось отменить пустой лист.");
                            continue;
                        }
                        string name=(o.NameMask??"{view}").Replace("{view}",onPage[0].Name).Replace("{n}",candidate)
                            .Replace("{count}",onPage.Count.ToString(CultureInfo.InvariantCulture));
                        sheet.Name=string.IsNullOrWhiteSpace(Clean(name))?"Лист":Clean(name);
                        string sheetName=sheet.Name;
                        var expectedText=new List<(ElementId id,string value)>();
                        SetText(sheet,o.GroupParam,o.GroupValue,log,expectedText);
                        SetText(sheet,o.SetParam,o.SetValue,log,expectedText);
                        // Name and parameters can change title block geometry. Verify again after regeneration.
                        doc.Regenerate();
                        // Filter-by-sheet schedules create a derived schedule on placement in Revit 2024.
                        // Record the actual ID of the instance returned by Create and verify that identity.
                        var placementIds=accepted.Select(x=>(x.id,view:PlacedViewId(doc,x.id,x.view))).ToList();
                        VerifySheet(doc,sheet.Id,candidate,sheetName,placementIds,expectedText,o);
                        if(page.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил создание листа.");
                        if(first==null)first=sheet;
                        expected.Add((sheet.Id,candidate,sheetName,placementIds,expectedText));
                        sheets++;placed+=onPage.Count;taken.Add(candidate);number=Increment(candidate);

                    }
                    if(!o.AutoSplit&&!o.OnePerView)break;
                }
                for(;index<views.Count;index++)
                {
                    skipped++;
                    log.Add($"«{views[index].Name}»: не обработан в режиме одного листа.");
                }
                if(!SheetPlacementPolicy.Complete(requested,placed,skipped))
                    throw new InvalidOperationException("Не подтверждён полный учёт выбранных видов.");
                if(placed==0)
                {
                    if(t.RollBack()!=TransactionStatus.RolledBack)throw new InvalidOperationException("Не удалось отменить пустой результат.");
                    first=null;
                }
                else if(t.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил раскладку листов.");
            }
            // The caller owns a TransactionGroup: a post-commit mismatch rolls back the entire run.
            foreach(var item in expected)
            {
                var finalArea=VerifySheet(doc,item.sheet,item.number,item.name,item.placements,item.text,o);
                log.Add($"Лист {item.number}: {item.placements.Count} вид(ов), рабочая зона {U.ToMm(finalArea.W):0} × {U.ToMm(finalArea.H):0} мм.");
            }
            log.Insert(0,$"Листов: {sheets}; выбрано видов: {requested}; размещено: {placed}; пропущено: {skipped}.");
            return log;
        }

        enum PlaceState { Placed, Full, Rejected }

        static SheetRect WorkingArea(Document doc,ViewSheet sheet,SheetOptions o)
        {
            var tb=new FilteredElementCollector(doc,sheet.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().FirstElement();
            if(tb==null||!Bounds(tb,sheet,out var frame))throw new InvalidOperationException("Не определены габариты рамки.");
            var paper=sheet.Outline;
            if(paper==null)throw new InvalidOperationException("Не определён формат листа.");
            var r=new SheetRect(Math.Max(frame.L,paper.Min.U)+U.Mm(o.MarginLeft),
                Math.Max(frame.B,paper.Min.V)+U.Mm(o.MarginBottom),
                Math.Min(frame.R,paper.Max.U)-U.Mm(o.MarginRight),
                Math.Min(frame.T,paper.Max.V)-U.Mm(o.MarginTop));
            if(!r.Valid)throw new InvalidOperationException("Отступы или габариты рамки не оставляют рабочую область.");
            return r;
        }

        static bool Bounds(Element e,ViewSheet sheet,out SheetRect r)
        {
            r=default(SheetRect);
            if(e is Viewport vp)
            {
                var b=vp.GetBoxOutline();
                if(b==null)return false;
                r=new SheetRect(b.MinimumPoint.X,b.MinimumPoint.Y,b.MaximumPoint.X,b.MaximumPoint.Y);
                if(!r.Valid)return false;
                var label=vp.GetLabelOutline();
                if(label!=null)
                {
                    var lr=new SheetRect(label.MinimumPoint.X,label.MinimumPoint.Y,label.MaximumPoint.X,label.MaximumPoint.Y);
                    if(lr.Valid)r=r.Union(lr);
                }
                return r.Valid;
            }
            var box=e.get_BoundingBox(sheet);
            if(box==null)return false;
            double l=double.PositiveInfinity,bottom=double.PositiveInfinity,right=double.NegativeInfinity,top=double.NegativeInfinity;
            foreach(double x in new[]{box.Min.X,box.Max.X})
            foreach(double y in new[]{box.Min.Y,box.Max.Y})
            foreach(double z in new[]{box.Min.Z,box.Max.Z})
            {
                var p=box.Transform.OfPoint(new XYZ(x,y,z));
                l=Math.Min(l,p.X);bottom=Math.Min(bottom,p.Y);right=Math.Max(right,p.X);top=Math.Max(top,p.Y);
            }
            r=new SheetRect(l,bottom,right,top);return r.Valid;
        }

        static PlaceState TryPlace(Document doc,ViewSheet sheet,View v,SheetOptions o,SheetPacking packing,out string reason,out ElementId placedId)
        {
            placedId=ElementId.InvalidElementId;
            reason="";
            using(var sub=new SubTransaction(doc))
            {
                if(sub.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать размещение вида.");
                Element e=null;
                SheetRect actual=default(SheetRect);
                var state=PlaceState.Rejected;
                try
                {
                    if(v is ViewSchedule vs)e=ScheduleSheetInstance.Create(doc,sheet.Id,vs.Id,XYZ.Zero);
                    else if(Viewport.CanAddViewToSheet(doc,sheet.Id,v.Id))
                    {
                        var vp=Viewport.Create(doc,sheet.Id,v.Id,XYZ.Zero);
                        if(o.ViewportTypeId!=ElementId.InvalidElementId)
                        {
                            var replacement=vp.ChangeTypeId(o.ViewportTypeId);
                            if(replacement!=ElementId.InvalidElementId)vp=doc.GetElement(replacement) as Viewport;
                        }
                        e=vp;
                    }
                    if(e==null)reason="вид уже размещён или не поддерживается.";
                    else
                    {
                        doc.Regenerate();
                        if(!Bounds(e,sheet,out var before))reason="не определены габариты.";
                        else if(!packing.Find(before.W,before.H,out var desired))
                        {state=PlaceState.Full;reason="не помещается в рабочую область выбранного формата.";}
                        else
                        {
                            var delta=new XYZ(desired.L-before.L,desired.T-before.T,0);
                            if(e is Viewport vp)vp.SetBoxCenter(vp.GetBoxCenter()+delta);
                            else ElementTransformUtils.MoveElement(doc,e.Id,delta);
                            doc.Regenerate();
                            if(Bounds(e,sheet,out actual)&&packing.Accepts(actual))state=PlaceState.Placed;
                            else reason="фактические габариты после перемещения не прошли проверку.";
                        }
                    }
                }
                catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
                catch(Autodesk.Revit.Exceptions.OperationCanceledException){throw;}
                catch(Autodesk.Revit.Exceptions.ArgumentException ex){reason=ex.Message;}
                catch(Autodesk.Revit.Exceptions.InvalidOperationException ex){reason=ex.Message;}
                catch(System.ArgumentException ex){reason=ex.Message;}
                catch(System.InvalidOperationException ex){reason=ex.Message;}
                if(state==PlaceState.Placed)
                {
                    placedId=e.Id;
                    if(sub.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил размещение вида.");
                    packing.Add(actual);
                    return state;
                }
                if(sub.RollBack()!=TransactionStatus.RolledBack)throw new InvalidOperationException("Не удалось отменить размещение вида.");
                return state;
            }
        }

        static ElementId PlacedViewId(Document doc,ElementId id,View requested)
        {
            if(doc.GetElement(id) is ScheduleSheetInstance sc&&requested is ViewSchedule schedule&&schedule.Definition.IsFilteredBySheet)
            {
                if(doc.GetElement(sc.ScheduleId) is ViewSchedule)return sc.ScheduleId;
                throw new InvalidOperationException($"Не подтверждена производная спецификация «{requested.Name}».");
            }
            return requested.Id;
        }

        static SheetRect VerifySheet(Document doc,ElementId id,string number,string name,
            IReadOnlyList<(ElementId id,ElementId view)> placements,IEnumerable<(ElementId id,string value)> text,SheetOptions options)
        {
            var sheet=doc.GetElement(id) as ViewSheet;
            if(sheet==null||sheet.SheetNumber!=number||sheet.Name!=name)
                throw new InvalidOperationException($"Лист {number}: номер или имя изменились, компоновка отменена.");
            // The Revit API lists viewport IDs separately from the schedule sheet instances.
            // Exclude the titleblock's automatic revision schedules, not user-placed schedules.
            var actualIds=sheet.GetAllViewports().Concat(
                new FilteredElementCollector(doc).OwnedByView(id).OfClass(typeof(ScheduleSheetInstance))
                    .Cast<ScheduleSheetInstance>().Where(sc=>!sc.IsTitleblockRevisionSchedule).Select(sc=>sc.Id));
            if(!SheetPlacementPolicy.ExactInstances(placements.Select(x=>x.id.Value),actualIds.Select(x=>x.Value)))
                throw new InvalidOperationException($"Лист {number}: состав размещений не соответствует плану. Компоновка отменена.");
            var area=WorkingArea(doc,sheet,options);
            var finalPacking=new SheetPacking(area,U.Mm(options.Gap),U.Mm(0.1));
            foreach(var item in placements)
            {
                var e=doc.GetElement(item.id);
                bool valid=e is Viewport vp&&vp.SheetId==id&&vp.ViewId==item.view||
                    e is ScheduleSheetInstance sc&&sc.OwnerViewId==id&&sc.ScheduleId==item.view;
                if(!valid)throw new InvalidOperationException($"Лист {number}: не подтверждено размещение вида {item.view}.");
                if(!Bounds(e,sheet,out var actual)||!finalPacking.Accepts(actual))
                    throw new InvalidOperationException($"Лист {number}: габариты вида {item.view} после обновления рамки не подтверждены. Компоновка отменена.");
                finalPacking.Add(actual);
            }
            foreach(var item in text)
            {
                var p=sheet.Parameters.Cast<Parameter>().SingleOrDefault(x=>x.Id==item.id);
                if(p==null||p.StorageType!=StorageType.String||!SheetPlacementPolicy.SameText(p.AsString(),item.value))
                    throw new InvalidOperationException($"Лист {number}: не подтверждено значение параметра {item.id}.");
            }
            return area;
        }

        static void SetText(ViewSheet e,string param,string value,List<string> log,List<(ElementId id,string value)> expected)
        {
            if(string.IsNullOrWhiteSpace(param))return;
            string prefix=$"Лист {e.SheetNumber}, параметр «{param}»: ";
            var matches=e.GetParameters(param.Trim()).GroupBy(p=>p.Id).Select(g=>g.First()).ToArray();
            if(matches.Length==0){log.Add(prefix+"отсутствует, пропущен.");return;}
            if(matches.Length!=1){log.Add(prefix+"несколько одноимённых параметров, пропущен.");return;}
            var p=matches[0];
            if(p.Id.Value==(long)BuiltInParameter.SHEET_NUMBER||p.Id.Value==(long)BuiltInParameter.SHEET_NAME)
            {log.Add(prefix+"номер и имя листа задаются отдельными полями, пропущен.");return;}
            if(p.StorageType!=StorageType.String||p.IsReadOnly)
            {log.Add(prefix+"не текстовый или только для чтения, пропущен.");return;}
            value=value??"";
            if(expected.Any(x=>x.id==p.Id))
            {
                if(expected.Any(x=>x.id==p.Id&&x.value!=value))
                    throw new InvalidOperationException(prefix+"группа и комплект задают разные значения одному параметру.");
                return;
            }
            if(!SheetPlacementPolicy.SameText(p.AsString(),value)&&!p.Set(value))
                throw new InvalidOperationException(prefix+"Revit не принял значение. Компоновка отменена.");
            if(!SheetPlacementPolicy.SameText(p.AsString(),value))
                throw new InvalidOperationException(prefix+"значение после записи не совпадает. Компоновка отменена.");
            expected.Add((p.Id,value));
        }

        // ------------------------------------------------------------ переименование по маске

        public class RenameRule
        {
            public string Mask = "{name}", Find = "", Replace = "";
            public int Start = 1, Digits = 2, Sort;   // Sort: 0 — по имени, 1 — по уровню, 2 — по номеру листа
        }

        static string TypeName(View v)
        {
            switch (v.ViewType)
            {
                case ViewType.FloorPlan: return "План";
                case ViewType.CeilingPlan: return "План потолка";
                case ViewType.EngineeringPlan: return "План несущих";
                case ViewType.Section: return "Разрез";
                case ViewType.Elevation: return "Фасад";
                case ViewType.ThreeD: return "3D";
                case ViewType.DraftingView: return "Чертёжный вид";
                case ViewType.Legend: return "Легенда";
                case ViewType.Schedule: return "Спецификация";
                case ViewType.DrawingSheet: return "Лист";
                case ViewType.Detail: return "Узел";
                default: return v.ViewType.ToString();
            }
        }

        static string SheetOf(View v) =>
            v is ViewSheet vs ? vs.SheetNumber : (v.get_Parameter(BuiltInParameter.VIEWER_SHEET_NUMBER)?.AsString() ?? "");

        static readonly Regex ParamToken = new Regex(@"\{p:([^}]+)\}");

        public static List<View> Ordered(List<View> views, int sort)
        {
            switch (sort)
            {
                case 1: return views.OrderBy(v => (v as ViewPlan)?.GenLevel?.ProjectElevation ?? double.MaxValue).ThenBy(v => v.Name, NaturalComparer.Instance).ToList();
                case 2: return views.OrderBy(v => SheetOf(v), NaturalComparer.Instance).ThenBy(v => v.Name, NaturalComparer.Instance).ToList();
                default: return views.OrderBy(v => v.Name, NaturalComparer.Instance).ToList();
            }
        }

        /// <summary>Новые имена (предпросмотр). Повторы в пределах набора и с другими видами получают « (2)».</summary>
        public static List<(View v, string newName, string note)> Preview(Document doc, List<View> views, RenameRule r)
        {
            var ordered = Ordered(views, r.Sort);
            var ids = new HashSet<ElementId>(views.Select(v => v.Id));
            var taken = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                .Where(v => !ids.Contains(v.Id) && !v.IsTemplate).Select(v => v.Name), StringComparer.CurrentCultureIgnoreCase);
            var res = new List<(View, string, string)>();
            int n = r.Start;
            foreach (var v in ordered)
            {
                string s = (r.Mask ?? "{name}")
                    .Replace("{name}", v.Name)
                    .Replace("{n}", n.ToString(CultureInfo.InvariantCulture).PadLeft(Math.Max(1, r.Digits), '0'))
                    .Replace("{level}", (v as ViewPlan)?.GenLevel?.Name ?? "")
                    .Replace("{type}", TypeName(v))
                    .Replace("{scale}", v.Scale > 0 && !(v is ViewSheet) ? "1-" + v.Scale : "")
                    .Replace("{sheet}", SheetOf(v));
                s = ParamToken.Replace(s, m =>
                {
                    string param=m.Groups[1].Value;
                    var matches=v.GetParameters(param).GroupBy(p=>p.Id).Select(g=>g.First()).ToArray();
                    if(matches.Length>1)throw new InvalidOperationException($"«{v.Name}»: параметр «{param}» неоднозначен.");
                    var p = matches.SingleOrDefault();
                    return p == null ? "" : (p.StorageType == StorageType.String ? p.AsString() : p.AsValueString()) ?? "";
                });
                if (!string.IsNullOrEmpty(r.Find)) s = s.Replace(r.Find, r.Replace ?? "");
                s = Regex.Replace(Clean(s), @"\s{2,}", " ");
                string note = "";
                if (s.Length == 0) { s = v.Name; note = "пустое имя — оставлено прежнее"; }
                string baseName = s; int k = 2;
                while (taken.Contains(s)) { s = $"{baseName} ({k++})"; note = "имя занято — добавлен номер"; }
                taken.Add(s);
                res.Add((v, s, note));
                n++;
            }
            return res;
        }

        /// <summary>Переименование в два шага (временные имена), чтобы можно было менять имена местами.</summary>
        public static List<string> Rename(Document doc, List<(View v, string newName, string note)> plan)
        {
            var log = new List<string>();
            var changed=plan.Where(p=>p.v.Name!=p.newName).ToList();
            if(changed.Count==0){log.Add("Нет изменений.");return log;}
            using(var group=new TransactionGroup(doc,"Переименование видов по маске"))
            {
                if(group.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать переименование.");
                using(var t=new Transaction(doc,"Переименование видов по маске"))
                {
                    if(t.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать переименование.");
                    ModelEditSafety.Attach(t);
                    foreach(var p in changed)p.v.Name="VK_TMP_"+Guid.NewGuid().ToString("N");
                    foreach(var p in changed)p.v.Name=p.newName;
                    if(changed.Any(p=>p.v.Name!=p.newName))throw new InvalidOperationException("Не подтверждены новые имена.");
                    if(t.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил переименование.");
                }
                if(changed.Any(p=>!p.v.IsValidObject||p.v.Name!=p.newName))
                    throw new InvalidOperationException("Не подтверждены новые имена после транзакции.");
                if(group.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил переименование.");
            }
            log.Insert(0,$"Переименовано: {changed.Count} из {plan.Count}.");
            return log;
        }
    }
}
