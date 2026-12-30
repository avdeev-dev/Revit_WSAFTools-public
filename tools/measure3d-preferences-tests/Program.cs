using VKiPT.Utilities;
int n=0;void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);n++;}
var defaults=MeasurementPreferences.Parse(Array.Empty<string>());
Check(defaults.ForMode(0).PickLinked&&defaults.ForMode(2).PickLinked&&defaults.ForMode(1).PickLinked,"default host plus loaded links for all modes");
Check(defaults.PointDirection==MeasurementDirection.Auto&&defaults.PerpendicularFromFirst&&defaults.Insulation&&!defaults.Structural&&!defaults.Whole&&defaults.SearchMm==4500,"default orthogonal AR clearance with insulation");
Check(!defaults.DimensionKeepLocalPlane&&!defaults.DimensionAxes&&!defaults.DimensionVertical&&defaults.ForMode(2).LinkId==null,"no retained plane or axis assumption; automatic AR source");
var p=new MeasurementPreferences{PointDirection=MeasurementDirection.Y,PerpendicularFromFirst=false,PointsLinks=false,DimensionLinks=true,FloorLinks=false,DimensionVertical=true,DimensionKeepLocalPlane=true,DimensionAxes=true,Structural=true,Whole=true,Insulation=false,SearchMm=8123.5,LinkId="abc-1234",FloorWorkset="Этаж 1 / Чистый пол"};
var q=MeasurementPreferences.Parse(p.Serialize());
Check(q.Serialize().SequenceEqual(p.Serialize()),"all saved settings roundtrip with exact Unicode workset");
Check(!q.ForMode(0).PickLinked&&q.ForMode(1).PickLinked&&!q.ForMode(2).PickLinked,"mode-specific host/link choices independent");
Check(q.ForMode(0).Direction==MeasurementDirection.Y&&!q.ForMode(0).PerpendicularFromFirst&&q.ForMode(1).DimensionAxes&&q.ForMode(1).DimensionKeepLocalPlane,"axis and native explicit plane settings preserved");
Check(q.ForMode(2).Structural&&q.ForMode(2).Whole&&!q.ForMode(2).IncludeInsulation&&q.ForMode(2).SearchMm==8123.5&&q.ForMode(2).FloorWorkset==p.FloorWorkset,"floor role, depth, scope and exact workset saved");
void Bad(string[] lines,string label){try{MeasurementPreferences.Parse(lines);throw new Exception("accepted "+label);}catch(FormatException){Check(true,label);}}
string[] Replace(string key,string value)=>p.Serialize().Select(x=>x.StartsWith(key+"\t",StringComparison.Ordinal)?key+"\t"+value:x).ToArray();
Check(MeasurementPreferences.Parse(p.Serialize().Where(x=>!x.StartsWith("PerpendicularFromFirst\t")).ToArray()).PerpendicularFromFirst,"legacy preferences default to first-surface lock");
Bad(Replace("PerpendicularFromFirst","maybe"),"bad lock-side setting rejected");
Bad(Replace("Direction","123"),"invalid axis rejected");
Bad(Replace("SearchMm","NaN"),"nonfinite depth rejected");
Bad(Replace("SearchMm","30001"),"depth range guarded");
Bad(Replace("FloorLinks","yes"),"invalid flag rejected");
Bad(Replace("FloorWorkset","not-base64"),"corrupt workset rejected, never broadened");
Bad(p.Serialize().Concat(new[]{"Whole\t0"}).ToArray(),"duplicate keys denied");
Bad(p.Serialize().Where(x=>!x.StartsWith("LinkId\t")).ToArray(),"missing exact source setting denied");
Bad(p.Serialize().Select(x=>x==MeasurementPreferences.Header?"NEW-FORMAT":x).ToArray(),"unknown file format refused");
string dir=Path.Combine(Path.GetTempPath(),"wfas-measure-prefs-"+Guid.NewGuid().ToString("N"));
try{
 var path=Path.Combine(dir,"measurement3d-shortcuts.ini");var s=new SettingsSnapshot(path);
 var saved=MeasurementPreferenceStore.Save(s,p);
 Check(p.Serialize().SequenceEqual(MeasurementPreferenceStore.Load(saved).Serialize()),"atomic file roundtrip exact");
 try{MeasurementPreferenceStore.Save(s,defaults);throw new Exception("stale write accepted");}catch(IOException){Check(true,"stale settings write rejected");}
 Check(MeasurementPreferenceStore.Load(new SettingsSnapshot(path)).FloorWorkset==p.FloorWorkset,"stale save leaves previous workset unchanged");
 saved=MeasurementPreferenceStore.Save(saved,defaults);
 Check(MeasurementPreferenceStore.Load(saved).FloorLinks,"explicit save resets to documented defaults");
}finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
Console.WriteLine(n+" measurement preference checks passed");
