using VKiPT.Utilities;
int count=0;
void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);count++;}
MeasurePoint P(double x,double y,double z)=>new MeasurePoint(x,y,z);
var d=MeasurementMath.Distance(P(100,50,-7),P(103,54,5));
Check(d.Dx==3&&d.Dy==4&&d.Dz==12&&Math.Abs(d.Horizontal-5)<1e-10&&Math.Abs(d.Spatial-13)<1e-10,"3D and horizontal/vertical measure exact");
var reverse=MeasurementMath.Distance(P(103,54,5),P(100,50,-7));Check(reverse.Dz==-12&&reverse.Spatial==d.Spatial,"reverse sign of vertical but same distance");
Check(MeasurementMath.Distance(P(1,2,3),P(1,2,3)).Spatial==0,"coincident points exact zero");
Check(MeasurementMath.Distance(P(0,0,0),P(0,0,1)).Horizontal==0,"vertical only");
Check(MeasurementMath.Mm(1)=="304.8 мм"&&MeasurementMath.Mm(-1,true)=="-304.8 мм"&&MeasurementMath.Mm(1,true)=="+304.8 мм","feet to millimetres and signed format");
Check(MeasurementMath.Mm(-0.00001,true)=="0 мм","no negative zero");
try{MeasurementMath.Distance(P(double.NaN,0,0),P(0,0,0));throw new Exception("invalid accepted");}catch(ArgumentException){Check(true,"non-finite point rejected");}
try{MeasurementMath.Distance(P(-double.MaxValue,0,0),P(double.MaxValue,0,0));throw new Exception("overflow accepted");}catch(ArgumentException){Check(true,"overflow rejected");}
var bounds=new MeasureBounds();bounds.Add(P(-4,1,9));bounds.Add(P(6,-2,3));bounds.Add(P(0,8,2));var ext=bounds.Extents;
Check(ext.Dx==10&&ext.Dy==10&&ext.Dz==7&&bounds.Min.Z==2&&bounds.Max.Z==9,"mesh extrema in one host coordinate system");
try{new MeasureBounds().Extents.ToString();throw new Exception("empty accepted");}catch(InvalidOperationException){Check(true,"empty geometry denied");}
var registry=VKiPT.Utilities.Shared.ToolsRegistryCatalog.Create(new[]{"VKiPT.Utilities.Measurement3DCommand"});
var key=VKiPT.Utilities.Shared.FeatureKeys.Normalize("VKiPT.Utilities.Measurement3DCommand");
Check(key=="Measurement3D"&&registry.TryGetKind(key,out var kind)&&kind==WFAS.ToolsRegistry.ToolKind.Experimental,"canonical experimental measurement key");
Check(registry.IsVisible(key,WFAS.ToolsRegistry.ToolMode.Test)&&!registry.IsVisible(key,WFAS.ToolsRegistry.ToolMode.Work),"measurement visible only in Test");
Check(!registry.CanExecute(key,WFAS.ToolsRegistry.ToolMode.Work,true)&&!registry.CanExecute(key,WFAS.ToolsRegistry.ToolMode.Test,false)&&registry.CanExecute(key,WFAS.ToolsRegistry.ToolMode.Test,true),"mode and readiness gate for measurement");
Console.WriteLine($"{count} passed");
