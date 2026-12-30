using System;
using System.Collections.Generic;
using System.Linq;
using DB=Autodesk.Revit.DB;
using UIApplication=Autodesk.Revit.UI.UIApplication;

namespace VKiPT.Utilities
{
    // All model reads/writes are called only by the existing Idling/ExternalEvent
    // session. The WPF pane receives plain immutable-by-convention strings.
    internal static class SheetNamingService
    {
        internal static SheetNameFacts[] Selected(Autodesk.Revit.UI.UIDocument ui)
        {
            var ids=ui.Selection.GetElementIds();
            if(ids.Count>200)throw new InvalidOperationException("Выберите не более 200 элементов.");
            return ids.Select(ui.Document.GetElement).OfType<DB.ViewSheet>()
                .Select(Facts).OrderBy(f=>SheetNamingRules.Visible(f.Number),NaturalComparer.Instance).ThenBy(f=>f.Id,StringComparer.Ordinal).ToArray();
        }
        internal static (string id,string number,string name)[] All(DB.Document doc)
            =>new DB.FilteredElementCollector(doc).OfClass(typeof(DB.ViewSheet)).Cast<DB.ViewSheet>()
                .Select(s=>(s.UniqueId,s.SheetNumber,s.Name)).ToArray();
        static SheetNameFacts Facts(DB.ViewSheet sheet)
        {
            var f=new SheetNameFacts{Id=sheet.UniqueId,Number=sheet.SheetNumber,Name=sheet.Name,Placeholder=sheet.IsPlaceholder,Kit="",Revision="",KitError="",RevisionError=""};
            try
            {
                // Prefer the actual WFAS project convention; fall back only to
                // the exact localized parameter if the conventional one is absent.
                var ps=sheet.GetParameters("SMNX_Комплект").GroupBy(p=>p.Id).Select(g=>g.First()).ToArray();
                if(ps.Length==0)ps=sheet.GetParameters("Комплект").GroupBy(p=>p.Id).Select(g=>g.First()).ToArray();
                if(ps.Length!=1)f.KitError=ps.Length==0?"Нет параметра комплекта":"Параметр комплекта неоднозначен";
                else
                {
                    var p=ps[0];f.Kit=(p.StorageType==DB.StorageType.String?p.AsString():p.AsValueString())??"";
                    if(string.IsNullOrWhiteSpace(f.Kit))f.KitError="Комплект не заполнен";
                }
            }
            catch{f.KitError="Не удалось прочитать комплект";}
            try
            {
                var current=sheet.GetCurrentRevision();
                f.Revision=current==DB.ElementId.InvalidElementId?"":sheet.GetRevisionNumberOnSheet(current)??"";
            }
            catch{f.RevisionError="Не удалось прочитать номер изменения листа";}
            return f;
        }
        internal static int Apply(UIApplication ui,DB.Document doc,DB.ElementId activeView,SheetNameFacts[] scope,SheetRenameRequest[] approved)
        {
            var uidoc=ui.ActiveUIDocument;
            if(doc==null||!doc.IsValidObject||doc.IsReadOnly||uidoc?.Document==null||!uidoc.Document.Equals(doc)||uidoc.ActiveView?.Id!=activeView||
               !SheetNamingRules.SameScope(scope,Selected(uidoc)))throw new InvalidOperationException("Документ, активный вид, листы или их данные изменились. Обновите выделение.");
            var current=All(doc);var index=scope.ToDictionary(x=>x.Id,StringComparer.Ordinal);
            if(approved.Length==0||approved.Select(x=>x.Source.Id).Distinct(StringComparer.Ordinal).Count()!=approved.Length||approved.Any(x=>!index.TryGetValue(x.Source.Id,out var f)||!f.Same(x.Source)))
                throw new InvalidOperationException("Некорректная область переименования.");
            var numbers=SheetNamingRules.PlanNumbers(approved.Select(x=>new SheetNumberRequest{Id=x.Source.Id,Original=x.Source.Number,Wanted=x.WantedNumber}),current.Select(x=>(x.id,x.number)));
            if(approved.Any(x=>numbers[x.Source.Id].Error.Length>0||numbers[x.Source.Id].Exact!=x.ExactNumber||
               (x.Name!=x.Source.Name&&ViewNamingRules.NameError(x.Name).Length>0)))
                throw new InvalidOperationException("Новые конфликты номеров или имён. Обновите выделение и проверьте предпросмотр.");
            var changed=approved.Where(x=>x.Source.Number!=x.ExactNumber||x.Source.Name!=x.Name).ToArray();
            if(changed.Length==0)return 0;
            var desired=current.ToDictionary(x=>x.id,x=>(x.number,x.name),StringComparer.Ordinal);
            foreach(var x in changed)desired[x.Source.Id]=(x.ExactNumber,x.Name);
            var resolved=changed.Select(x=>{
                var sheet=doc.GetElement(x.Source.Id) as DB.ViewSheet;
                if(sheet==null||!sheet.IsValidObject||!Facts(sheet).Same(x.Source))throw new InvalidOperationException("Лист изменился: "+SheetNamingRules.Visible(x.Source.Number));
                return (sheet,x);
            }).ToArray();
            var reserved=new HashSet<string>(current.Select(x=>x.number).Concat(changed.Select(x=>x.ExactNumber)),StringComparer.OrdinalIgnoreCase);
            void Verify()
            {
                var actual=All(doc);
                if(actual.Length!=desired.Count||actual.Select(x=>x.id).Distinct(StringComparer.Ordinal).Count()!=actual.Length||actual.Any(x=>!desired.TryGetValue(x.id,out var v)||v.number!=x.number||v.name!=x.name))
                    throw new InvalidOperationException("Revit не подтвердил точные номера и имена листов. Операция отменена.");
            }
            using(var group=new DB.TransactionGroup(doc,"Переименование и нумерация листов"))
            {
                if(group.Start()!=DB.TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать изменение листов.");
                try
                {
                    using(var t=new DB.Transaction(doc,"Переименование и нумерация листов"))
                    {
                        if(t.Start()!=DB.TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать изменение листов.");
                        ModelEditSafety.Attach(t);
                        // Release all moving numbers before assignment; swaps do not
                        // create unnecessary hidden characters. Never touch other sheets.
                        foreach(var p in resolved.Where(p=>p.x.Source.Number!=p.x.ExactNumber))
                        {
                            string temp=null;
                            for(int i=0;i<8;i++){string candidate="WFAS_TMP_"+Guid.NewGuid().ToString("N");if(reserved.Add(candidate)){temp=candidate;break;}}
                            if(temp==null)throw new InvalidOperationException("Не удалось подобрать временный номер.");
                            p.sheet.SheetNumber=temp;
                            if(p.sheet.SheetNumber!=temp)throw new InvalidOperationException("Не подтверждён временный номер.");
                        }
                        foreach(var p in resolved)
                        {
                            if(p.x.Source.Number!=p.x.ExactNumber)p.sheet.SheetNumber=p.x.ExactNumber;
                            if(p.x.Source.Name!=p.x.Name)p.sheet.Name=p.x.Name;
                            if(p.sheet.SheetNumber!=p.x.ExactNumber||p.sheet.Name!=p.x.Name)
                                throw new InvalidOperationException("Revit не сохранил точный номер или имя (возможно, невидимый символ не поддержан).");
                        }
                        Verify();
                        if(t.Commit()!=DB.TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил изменение листов.");
                    }
                    Verify();
                    if(group.Assimilate()!=DB.TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил изменение листов.");
                }
                catch
                {
                    if(group.GetStatus()==DB.TransactionStatus.Started&&group.RollBack()!=DB.TransactionStatus.RolledBack)
                        throw new InvalidOperationException("Revit не подтвердил откат изменения листов. Проверьте модель.");
                    throw;
                }
            }
            return changed.Length;
        }
    }
}
