using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    // Read-only, bounded presentation. Counts include the entire traversal; only
    // the first 200 rows are retained for the preview table. A write is a candidate,
    // not a prediction that Revit will accept Set/SetValueString or a transaction.
    internal sealed class ParameterPreview
    {
        internal const int Limit=200;
        internal readonly List<PreviewRow> Rows=new List<PreviewRow>();
        internal readonly List<string> Notes=new List<string>();
        readonly HashSet<long> sources=new HashSet<long>();
        readonly HashSet<long> types=new HashSet<long>();
        readonly HashSet<(long,long)> typeTargets=new HashSet<(long,long)>();
        readonly Dictionary<(long,long),string> writes=new Dictionary<(long,long),string>();
        ulong fingerprint=14695981039346656037UL;
        internal int Candidates,Same,NotEmpty,Issues,Repeated,Conflicts,RepeatedDifferent,TypeInstances,OutsideInstances;
        internal int Total=>Candidates+Same+NotEmpty+Issues;
        internal int TypeCount=>types.Count;
        internal int SourceCount=>sources.Count;
        internal bool HasTypeWrites=>types.Count>0;
        internal bool ApprovedType(long owner,long parameter)=>typeTargets.Contains((owner,parameter));
        internal bool Matches(ParameterPreview other)=>other!=null&&fingerprint==other.fingerprint&&Total==other.Total&&
            Candidates==other.Candidates&&TypeCount==other.TypeCount&&TypeInstances==other.TypeInstances&&
            OutsideInstances==other.OutsideInstances&&Conflicts==other.Conflicts&&RepeatedDifferent==other.RepeatedDifferent&&SourceCount==other.SourceCount;
        internal void Consider(Element e){sources.Add(e.Id.Value);Hash(e.Id.Value.ToString());}
        // Stable fingerprint of the full traversal is a staleness guard, not security authentication.
        void Hash(string value)
        {
            unchecked
            {
                fingerprint^=(ulong)(value?.Length??-1);fingerprint*=1099511628211UL;
                if(value!=null)foreach(char c in value){fingerprint^=c;fingerprint*=1099511628211UL;}
            }
        }
        void Record(long source,long owner,long param,string name,string current,string proposed,string status,bool type,int kind)
        {
            sources.Add(source);
            Hash(source.ToString());Hash(owner.ToString());Hash(param.ToString());Hash(name);Hash(current);Hash(proposed);Hash(status);
            switch(kind)
            {
                case 0:
                    Candidates++;
                    var key=(owner,param);
                    if(writes.TryGetValue(key,out string previous)){Repeated++;if(previous!=proposed)RepeatedDifferent++;}
                    writes[key]=proposed;break;
                case 1:Same++;break;
                case 2:NotEmpty++;break;
                default:Issues++;break;
            }
            if(Rows.Count<Limit)Rows.Add(new PreviewRow{Source=source,Owner=owner,Scope=type?"Тип":"Экземпляр",Name=name,
                Current=string.IsNullOrEmpty(current)?"<пусто>":current,Proposed=proposed==null?"<не определено>":proposed.Length==0?"<очистить>":proposed,Status=status});
        }
        static string Current(Parameter p)=>p.StorageType==StorageType.String?p.AsString():p.AsValueString();
        internal void Manual(Parameter p,Element owner,Element source,string value,string name,bool onlyEmpty)
        {
            var type=owner is ElementType;long sourceId=source.Id.Value,ownerId=owner.Id.Value;
            if(p==null){Record(sourceId,ownerId,0,name,null,value,"Нет параметра",type,3);return;}
            long param=p.Id.Value;
            // Even a currently equal or nonempty type can be revisited after earlier
            // changes/formulas. Require conservative approval for all actual type targets.
            if(type){types.Add(ownerId);typeTargets.Add((ownerId,param));}
            string current=Current(p);
            if(p.IsReadOnly){Record(sourceId,ownerId,param,name,current,value,"Только чтение",type,3);return;}
            if(onlyEmpty&&!string.IsNullOrEmpty(current)){Record(sourceId,ownerId,param,name,current,value,"Непустое — пропуск",type,2);return;}
            if(current==value&&!writes.ContainsKey((ownerId,param))){Record(sourceId,ownerId,param,name,current,value,"Без изменений",type,1);return;}
            if(p.StorageType!=StorageType.String&&p.StorageType!=StorageType.Integer&&p.StorageType!=StorageType.Double)
            {Record(sourceId,ownerId,param,name,current,value,"Тип данных не поддерживается",type,3);return;}
            Record(sourceId,ownerId,param,name,current,value,writes.ContainsKey((ownerId,param))?"Повторное обращение — условный кандидат":"Кандидат записи",type,0);
        }
        internal void Text(Parameter p,Element e,string name,string value)
        {
            string current=p==null?null:Current(p);long id=e.Id.Value,param=p?.Id.Value??0;
            if(value==null){Record(id,id,param,name,current,null,"Значение не определено",false,3);return;}
            if(p==null||p.IsReadOnly||p.StorageType!=StorageType.String)
            {Record(id,id,param,name,current,value,p==null?"Нет однозначного параметра":p.IsReadOnly?"Только чтение":"Ожидался текст",false,3);return;}
            bool same=(current??"")==value&&!writes.ContainsKey((id,param));
            Record(id,id,param,name,current,value,same?"Без изменений":"Кандидат записи",false,same?1:0);
        }
        internal void Diameter(Parameter p,Element e,string name,double? mm)
        {
            string proposed=mm.HasValue?LoiRules.NumberText(mm.Value)+" мм":"<очистить>";
            string current=p==null?null:Current(p);long id=e.Id.Value,param=p?.Id.Value??0;
            if(p==null||p.IsReadOnly||p.StorageType!=StorageType.String&&p.StorageType!=StorageType.Integer&&p.StorageType!=StorageType.Double)
            {Record(id,id,param,name,current,proposed,p==null?"Нет однозначного параметра":p.IsReadOnly?"Только чтение":"Тип данных не поддерживается",false,3);return;}
            if(p.StorageType==StorageType.String){Text(p,e,name,mm.HasValue?LoiRules.NumberText(mm.Value):"");return;}
            // Numeric equality and clearability are resolved by the existing typed setter.
            Record(id,id,param,name,current,proposed,"Кандидат (проверка Revit при записи)",false,0);
        }
        internal void AddUnresolved(IEnumerable<FpError> errors)
        {
            foreach(var e in errors)Record(e.Id,e.Id,0,e.What,null,null,e.Reason,false,3);
        }
        internal void AddUnlistedIssues(int count)
        {
            if(count<=0)return;
            Issues+=count;Hash(count.ToString());
        }
        internal void CountTypeImpact(Document doc)
        {
            if(types.Count==0)return;
            using(var all=new FilteredElementCollector(doc).WhereElementIsNotElementType())
                foreach(var e in all)
                {
                    var id=e.GetTypeId();
                    if(id==ElementId.InvalidElementId||!types.Contains(id.Value))continue;
                    TypeInstances++;
                    if(!sources.Contains(e.Id.Value))OutsideInstances++;
                }
        }
    }
    public sealed class PreviewRow
    {
        public long Source{get;set;}
        public long Owner{get;set;}
        public string Scope{get;set;}
        public string Name{get;set;}
        public string Current{get;set;}
        public string Proposed{get;set;}
        public string Status{get;set;}
    }
}
