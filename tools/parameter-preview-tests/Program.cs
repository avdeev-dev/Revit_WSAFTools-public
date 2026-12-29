using Autodesk.Revit.DB;
using VKiPT.Utilities;

void Pass(bool ok,string text){if(!ok)throw new InvalidOperationException(text);Console.WriteLine("PASS: "+text);}
ElementId Id(long id)=>new ElementId(id);
var instance=new Element{Id=Id(1),TypeId=Id(100)};
var second=new Element{Id=Id(2),TypeId=Id(100)};
var outside=new Element{Id=Id(3),TypeId=Id(100)};
var foreign=new Element{Id=Id(4),TypeId=Id(200)};
var type=new ElementType{Id=Id(100)};
var doc=new Document();doc.Elements.AddRange(new[]{instance,second,outside,foreign,type});
Parameter P(string value,int id=8,bool readOnly=false,StorageType storage=StorageType.String)=>new Parameter{Id=Id(id),StorageType=storage,IsReadOnly=readOnly,Value=value};
var pv=new ParameterPreview();pv.Consider(instance);pv.Consider(second);
pv.Manual(P("old"),type,instance,"new","P [тип]",false);pv.CountTypeImpact(doc);
Pass(pv.Candidates==1&&pv.TypeCount==1&&pv.HasTypeWrites,"type write requires explicit approval");
Pass(pv.TypeInstances==3&&pv.OutsideInstances==1&&pv.SourceCount==2,"impact includes all project instances of the type, excluding unrelated types");
var skip=new ParameterPreview();skip.Manual(P("old"),type,instance,"new","P",true);skip.CountTypeImpact(doc);
Pass(skip.NotEmpty==1&&skip.Candidates==0&&skip.HasTypeWrites&&skip.TypeInstances==3,"only-empty skips current nonempty type; conservative type scope still requires confirmation");
var repeat=new ParameterPreview();var p=P("old");repeat.Manual(p,type,instance,"new","P",false);repeat.Manual(p,type,instance,"old","P",false);
Pass(repeat.Repeated==1&&repeat.RepeatedDifferent==1&&repeat.Candidates==2&&repeat.Same==0,"later write of original value is conditional, not incorrectly unchanged after prior candidate");
Pass(p.Value=="old","preview never sets parameter values");
Pass(repeat.ApprovedType(100,8)&&!repeat.ApprovedType(100,9)&&!repeat.ApprovedType(200,8),"approval is bound to the exact type and parameter identity");
var issues=new ParameterPreview();issues.Manual(null,instance,instance,"x","missing",false);issues.Manual(P("x",readOnly:true),instance,instance,"y","readonly",false);issues.Manual(P("x",storage:StorageType.ElementId),instance,instance,"y","unsupported",false);
Pass(issues.Issues==3&&issues.Candidates==0,"missing/read-only/unsupported parameter classified without writes");
var unchanged=new ParameterPreview();unchanged.Manual(P("x"),instance,instance,"x","P",false);unchanged.Text(P(null),instance,"LOI","");
Pass(unchanged.Same==2,"manual and LOI equality follow established string semantics");
var loi=new ParameterPreview();loi.Text(P("a"),instance,"LOI",null);loi.Diameter(P("12",storage:StorageType.Double),instance,"D",30);
Pass(loi.Issues==1&&loi.Candidates==1&&loi.TypeCount==0,"LOI unresolved text preserved, numeric candidate marked for native validation, no type writes");
ParameterPreview Many(bool changed){var v=new ParameterPreview();for(int i=0;i<220;i++)v.Manual(P("old",i+10),instance,instance,changed&&i==219?"changed":"new","P",false);return v;}
var many=Many(false);many.Conflicts=0;Pass(many.Rows.Count==200&&many.Candidates==220,"sample capped; full counts retained");
Pass(many.Matches(Many(false))&&!many.Matches(Many(true)),"full traversal fingerprint detects changes beyond the displayed sample");
