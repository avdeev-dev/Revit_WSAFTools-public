using VKiPT.Utilities;
using static VKiPT.Utilities.MeasurementProbeStatus;

// Pure vertical-interval policy; Revit solid intersection itself requires a live host.
int passed = 0;
void Test(string name, bool ok) { if (!ok) throw new Exception(name); Console.WriteLine("PASS " + name); passed++; }
MeasurementVerticalInterval I(double a, double b) => new(a, b);
MeasurementFloorSegment F(long id, double a, double b, bool lvl = true, long link = 0) => new(id, I(a,b),lvl,link);
MeasurementProbeDecision R(MeasurementVerticalInterval[] element, MeasurementFloorSegment[] floors,
    double depth=6,double tolerance=.0001,bool uncertain=false)
    => MeasurementFloorPolicy.Resolve(element, floors, depth, tolerance, uncertain);
bool Near(double x,double y) => Math.Abs(x-y) < 1e-10;
var e = new[] { I(9,10) };
var ins = new[] { I(9,10), I(8.7,9), I(10,10.3) };
var d = R(e,new[]{F(1,2.5,3),F(2,7.5,8)});
Test("select highest actual top below element",d.Status==Confirmed&&d.FloorId==2&&Near(d.Lower-d.Floor,1));
d = R(ins,new[]{F(2,7,8)});
Test("lowest actual insulation surface included",d.Status==Confirmed&&Near(d.Lower-d.Floor,.7));
d = R(e,new[]{F(1,2,3,false),F(2,7,8,true)});
Test("nearest floor wins independent of attachment level",d.Status==Confirmed&&d.FloorId==2);
d = R(e,new[]{F(1,2,3,false)},depth:20);
Test("opening: actual lower-storey hit is retained, flagged no matching reference surface",d.Status==Confirmed&&d.FloorId==1&&!d.SameLevel&&d.SameLevelEligibleFloorCount==0);
d = R(e,new[]{F(1,5,6,false)});
Test("unconfirmed level may use nearest proved lower floor within range",d.Status==Confirmed&&d.FloorId==1&&!d.SameLevel);
d = R(e,new[]{F(1,1,2,false)},depth:6);
Test("nearest floor beyond chosen depth excluded",d.Status==NoFloor);
d = R(e,new[]{F(1,2,3)},depth:6);
Test("exact depth boundary inclusive",d.Status==Confirmed&&Near(d.Lower-d.Floor,6));
d = R(e,new[]{F(1,9.5,10.5,false),F(2,7,8)});
Test("penetrating floor even on other level defeats positive clearance",d.Status==Penetration&&d.FloorId==1);
d = R(e,new[]{F(1,8.5,9),F(2,2,3)});
Test("exact floor contact",d.Status==Contact&&Near(d.Lower,d.Floor));
d = R(e,new[]{F(1,8.5,9.00001)});
Test("near contact preserves actual top evidence",d.Status==Contact&&Near(d.Floor,9.00001));
d = R(e,new[]{F(1,10.5,11),F(2,7,8)});
Test("floor entirely above element ignored",d.Status==Confirmed&&d.FloorId==2);
d = R(e,Array.Empty<MeasurementFloorSegment>());
Test("no solid intersection never creates floor",d.Status==NoFloor);
d = R(Array.Empty<MeasurementVerticalInterval>(),new[]{F(1,7,8)});
Test("empty element ray never creates height",d.Status==NoElement);
d = R(e,new[]{F(1,7,8)},uncertain:true);
Test("uncertain geometry blocks misleading positive output",d.Status==Uncertain);
d = R(e,new[]{F(1,7,8),F(2,8,7.9)});
Test("reverse endpoints normalized",d.Status==Confirmed&&Near(d.Floor,8));
d = R(e,new[]{F(100,7,8),F(20,7.5,8)});
Test("ties deterministic by exact element ID",d.Status==Confirmed&&d.FloorId==20);
d = R(new[]{I(10,11),I(8.5,9)},new[]{F(1,7,8),F(2,9.5,9.7)});
Test("floor in void between disconnected vertical solids is not penetration",d.Status==Confirmed&&d.FloorId==1);
d = R(e,new[]{F(1,double.NaN,8),F(2,8,8),F(3,7,7.5)});
Test("invalid and zero-length floor intervals not proof",d.Status==Confirmed&&d.FloorId==3);
MeasurementReferenceRelation Relation(double? level, double lower, double? floorLevel)
    => MeasurementFloorPolicy.ReferenceRelation(level, lower, floorLevel, 600, .1);
Test("floor with nearby nominal level is approximate diagnostic", Relation(0,3000,100)==MeasurementReferenceRelation.ApproximateMatch);
Test("level below element but different floor level warns", Relation(3000,6000,0)==MeasurementReferenceRelation.DifferentLevel);
Test("overhead reference datum is diagnostic, not geometric rejection",Relation(3300,3000,0)==MeasurementReferenceRelation.ReferenceAboveElement);
Test("missing element level explicitly unconfirmed",Relation(null,3000,0)==MeasurementReferenceRelation.UnknownElementLevel);
Test("nonfinite element reference explicitly unconfirmed",Relation(double.NaN,3000,0)==MeasurementReferenceRelation.UnknownElementLevel);
Test("missing floor level explicitly unconfirmed",Relation(0,3000,null)==MeasurementReferenceRelation.UnknownFloorLevel);
Test("nonfinite floor level explicitly unconfirmed",Relation(0,3000,double.PositiveInfinity)==MeasurementReferenceRelation.UnknownFloorLevel);
Test("level tolerance only affects diagnostic label",MeasurementFloorPolicy.SameReferenceLevel(0,600,600)&&!MeasurementFloorPolicy.SameReferenceLevel(0,601,600));
var overheadPipe = new[]{I(3050,3150)};
var sameElevationDuct = new[]{I(3050,3300)};
var lowerFloorForPipe=F(50,-180,0,MeasurementFloorPolicy.SameReferenceLevel(3300,0,600),link:8);
var lowerFloorForDuct=F(50,-180,0,MeasurementFloorPolicy.SameReferenceLevel(0,0,600),link:8);
var p=R(overheadPipe,new[]{F(51,3320,3500,true,8),lowerFloorForPipe},depth:8000);
var q=R(sameElevationDuct,new[]{lowerFloorForDuct},depth:8000);
Test("Snowdon-like overhead pipe datum and neighboring duct both measure actual 3050 mm",p.Status==Confirmed&&q.Status==Confirmed&&p.FloorId==50&&q.FloorId==50&&Near(p.Lower-p.Floor,3050)&&Near(q.Lower-q.Floor,3050)&&!p.SameLevel&&q.SameLevel);
Test("overhead floor above element is not a candidate below",p.IntersectedFloorCount==2&&p.EligibleFloorCount==1&&p.SameLevelEligibleFloorCount==0);
d=R(overheadPipe,new[]{F(100,-200,0,false,2),F(101,50,100,false,3),F(102,-3200,-3000,true,2)},depth:8000);
Test("nearer actual finish wins over far floor on nominal level, with matching-level candidate evidence",d.Status==Confirmed&&d.FloorId==101&&d.LinkId==3&&d.EligibleFloorCount==3&&d.SameLevelEligibleFloorCount==1);
d=R(new[]{I(12100,12200)},new[]{F(42,8940,9100,false,5),F(42,11950,12000,false,9)},depth:8000);
Test("translated linked surfaces compared in host elevations, nearest actual top wins",d.Status==Confirmed&&d.LinkId==9&&d.FloorId==42&&Near(d.Lower-d.Floor,100));
d=R(overheadPipe,Array.Empty<MeasurementFloorSegment>(),depth:8000);
Test("no proved physical top still fails, actual underside diagnostic retained",d.Status==NoFloor&&Near(d.Lower,3050)&&d.IntersectedFloorCount==0);
d=R(overheadPipe,new[]{lowerFloorForPipe},depth:8000,uncertain:true);
Test("uncertain geometry never returns a made-up clearance after removing level filter",d.Status==Uncertain);
// Different linked documents can share identical floor ElementIds. Preserve
// the link INSTANCE identity and prefer the highest confirmed surface, not
// the file name or the first loaded instance.
d = R(e,new[]{F(42,1,3,link:9), F(42,7,8,link:2)});
Test("same local floor ID in separate instances picks highest actual surface", d.Status==Confirmed&&d.LinkId==2&&d.FloorId==42&&Near(d.Floor,8));
d = R(e,new[]{F(7,7,8,link:9), F(100,7.5,8,link:2)});
Test("equal top deterministic by link instance before document-local ID", d.Status==Confirmed&&d.LinkId==2&&d.FloorId==100);
d = R(e,new[]{F(100,7.5,8,link:2), F(7,7,8,link:9)});
Test("reverse source enumeration gives same deterministic tie", d.Status==Confirmed&&d.LinkId==2&&d.FloorId==100);
d = R(e,new[]{F(42,9.5,10.5,false,9),F(42,7,8,true,2)});
Test("penetration in another matching link defeats positive height",d.Status==Penetration&&d.LinkId==9&&d.FloorId==42);
var pipe = new[] { I(2500,2600) };
var insulated = new[] { I(2500,2600), I(2470,2500) };
var slab = F(99,-200,0,link:5);
var finish = F(100,75,100,link:3);
d = R(pipe,new[]{slab,finish}, depth:4500);
Test("finish and slab below: actual highest finish gives 2400 mm",d.Status==Confirmed&&d.LinkId==3&&d.FloorId==100&&Near(d.Lower-d.Floor,2400));
d = R(insulated,new[]{slab,finish}, depth:4500);
Test("finish and insulated pipe underside gives 2370 mm",d.Status==Confirmed&&d.LinkId==3&&Near(d.Lower-d.Floor,2370));
d = R(pipe,Array.Empty<MeasurementFloorSegment>(), depth:4500);
Test("finish workset selected but opening leaves no confirmed floor",d.Status==NoFloor);
d = R(pipe,new[]{slab},depth:4500);
Test("all worksets under finish opening gives slab 2500 mm and source ID",d.Status==Confirmed&&d.LinkId==5&&d.FloorId==99&&Near(d.Lower-d.Floor,2500));
bool Match(bool kr, params string[] names) => MeasurementLinkRolePolicy.Matches(kr,names);
Test("Cyrillic and Latin AR tokens are case-insensitive", Match(false,"Проект_ар_01.rvt")&&Match(false,"project-ar_02.rvt")&&!Match(true,"Project_AR.rvt"));
Test("Cyrillic and Latin KR tokens are case-insensitive", Match(true,"Проект_кр_01.rvt")&&Match(true,"project-kr_02.rvt")&&!Match(false,"Project_KR.rvt"));
Test("standard Snowdon sample names match correct discipline", Match(false,"Snowdon Towers Sample Architectural.rvt")&&Match(true,"Snowdon Towers Sample Structural.rvt")&&!Match(true,"Snowdon Towers Sample Architectural.rvt"));
Test("embedded uppercase discipline code with digits", Match(false,"ProjectAR01.rvt")&&Match(true,"LevelКР2.rvt"));
Test("long Russian role names", Match(false,"Модель Архитектурная.rvt")&&Match(true,"Конструктивная модель.rvt"));
Test("avoid arbitrary shared and parking substrings", !Match(false,"Shared Parking.rvt")&&!Match(false,"Паркинг и каркас.rvt"));
Test("combined AR and KR is ambiguous; manual choice required", !Match(true,"Model_AR_KR.rvt")&&!Match(false,"Model_AR_KR.rvt")&&!Match(false,"Model_AR.rvt","Model_KR"));
Test("role detection can use type or document title", Match(false,"Alias","Project_AR.rvt")&&Match(true,"Alias","Project_KR.rvt"));
Test("no role for blank names", !Match(false,null,"")&&!Match(true,Array.Empty<string>()));
// Randomized comparison with independent brute oracle on non-overlapping floors.
var random = new Random(93251);
for (int i=0;i<200;i++)
{
    var fs = Enumerable.Range(1,20).Select(j=>F(j,random.NextDouble()*8-1,random.NextDouble()*8-1,j%3==0)).ToArray();
    var expected = fs.Where(x=>x.Range.High<=9.0001&&9-x.Range.High<=6.0001)
        .OrderByDescending(x=>x.Range.High).ThenBy(x=>x.FloorId).ToArray();
    var found = R(e,fs);
    if (expected.Length==0 && found.Status!=NoFloor || expected.Length>0 && (found.Status!=Confirmed||found.FloorId!=expected[0].FloorId||!Near(found.Floor,expected[0].Range.High)))
        throw new Exception("randomized fixture " + i);
}
Test("200 randomized physical-nearest / depth cases match oracle independently of nominal level",true);
Console.WriteLine("TOTAL PASS " + passed);
