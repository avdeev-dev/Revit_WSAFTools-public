using VKiPT.Utilities;
using static VKiPT.Utilities.MeasurementProbeStatus;

// Pure vertical-interval policy; Revit solid intersection itself requires a live host.
int passed = 0;
void Test(string name, bool ok) { if (!ok) throw new Exception(name); Console.WriteLine("PASS " + name); passed++; }
MeasurementVerticalInterval I(double a, double b) => new(a, b);
MeasurementFloorSegment F(long id, double a, double b, bool lvl = true) => new(id, I(a,b),lvl);
MeasurementProbeDecision R(MeasurementVerticalInterval[] element, MeasurementFloorSegment[] floors,
    bool lvl=true,double depth=6,double tolerance=.0001,bool uncertain=false)
    => MeasurementFloorPolicy.Resolve(element, floors, lvl, depth, tolerance, uncertain);
bool Near(double x,double y) => Math.Abs(x-y) < 1e-10;
var e = new[] { I(9,10) };
var ins = new[] { I(9,10), I(8.7,9), I(10,10.3) };
var d = R(e,new[]{F(1,2.5,3),F(2,7.5,8)});
Test("select highest actual top below element",d.Status==Confirmed&&d.FloorId==2&&Near(d.Lower-d.Floor,1));
d = R(ins,new[]{F(2,7,8)});
Test("lowest actual insulation surface included",d.Status==Confirmed&&Near(d.Lower-d.Floor,.7));
d = R(e,new[]{F(1,2,3,false),F(2,7,8,true)});
Test("selected level wins over lower floor",d.Status==Confirmed&&d.FloorId==2);
d = R(e,new[]{F(1,2,3,false)},depth:20);
Test("hole on selected level does not report lower storey",d.Status==NoFloor);
d = R(e,new[]{F(1,5,6,false)},lvl:false);
Test("unconfirmed level may use nearest proved lower floor within range",d.Status==Confirmed&&d.FloorId==1&&!d.SameLevel);
d = R(e,new[]{F(1,1,2,false)},lvl:false,depth:6);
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
Test("finite level within vertical search band confirmed",MeasurementFloorPolicy.RequireLevel(3,8.9,.2,6));
Test("lower than permitted level offset becomes unconfirmed",!MeasurementFloorPolicy.RequireLevel(3,2.7,.2,6));
Test("far above level outside search band becomes unconfirmed",!MeasurementFloorPolicy.RequireLevel(3,9.3,.2,6));
Test("missing level explicitly unconfirmed",!MeasurementFloorPolicy.RequireLevel(null,9,.2,6));
Test("nonfinite level explicitly unconfirmed",!MeasurementFloorPolicy.RequireLevel(double.NaN,9,.2,6));
// Randomized comparison with independent brute oracle on non-overlapping floors.
var random = new Random(93251);
for (int i=0;i<200;i++)
{
    var fs = Enumerable.Range(1,20).Select(j=>F(j,random.NextDouble()*8-1,random.NextDouble()*8-1,j%3==0)).ToArray();
    bool level = i%2==0;
    var expected = fs.Where(x=>(!level||x.SameLevel)&&x.Range.High<=9.0001&&9-x.Range.High<=6.0001)
        .OrderByDescending(x=>x.Range.High).ThenBy(x=>x.FloorId).ToArray();
    var found = R(e,fs,lvl:level);
    if (expected.Length==0 && found.Status!=NoFloor || expected.Length>0 && (found.Status!=Confirmed||found.FloorId!=expected[0].FloorId||!Near(found.Floor,expected[0].Range.High)))
        throw new Exception("randomized fixture " + i);
}
Test("200 randomized nearest-level / depth cases match oracle",true);
Console.WriteLine("TOTAL PASS " + passed);
