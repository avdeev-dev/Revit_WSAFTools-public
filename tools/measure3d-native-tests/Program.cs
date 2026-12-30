using VKiPT.Utilities;
using static VKiPT.Utilities.DimensionReferenceKind;
static DimensionVector P(double x,double y,double z)=>new(x,y,z);
static bool Near(double a,double b)=>Math.Abs(a-b)<1e-8;
int count=0;
void Check(bool valid,string label){if(!valid)throw new Exception(label);Console.WriteLine("PASS "+label);count++;}
var x=P(1,0,0);var y=P(0,1,0);var z=P(0,0,1);
var a=P(100,50,5);var b=P(103,54,9);
var h=MeasurementDimensionPolicy.Place(a,b,x,false);
Check(Near(h.Value,5)&&Near(h.A.Z,a.Z)&&Near(h.B.Z,a.Z),"horizontal reference-independent projection stays at first selected elevation");
Check(Near((h.A-a).Length,h.Offset)&&h.Offset<=250*MeasurementDimensionPolicy.FeetPerMm,"local bounded offset");
var v=MeasurementDimensionPolicy.Place(a,b,x,true);
Check(Near(v.Value,4)&&Near(v.A.X,v.B.X)&&Near(v.A.Y,v.B.Y)&&Near((v.A-a).Length,v.Offset),"vertical anchored line in vertical plane, no distant workplane");
var rev=MeasurementDimensionPolicy.Place(b,a,x,true);
Check(Near(rev.Value,v.Value)&&rev.Axis.Z<0,"reverse vertical picks preserve magnitude");
var zero=MeasurementDimensionPolicy.Place(a,P(a.X,a.Y,a.Z+2),x,false);
Check(zero.Value==0&&Near((zero.A-a).Length,zero.Offset),"zero projection supported as temporary dimension without synthetic nonzero value");
var translated=MeasurementDimensionPolicy.Place(a+P(1000000,500000,20000),b+P(1000000,500000,20000),x,false);
Check(Near(translated.Value,h.Value)&&Near((translated.A-h.A).X,1000000)&&Near((translated.A-h.A).Z,20000),"shared-coordinate translation changes only line position");
bool Axis(DimensionReferenceKind k1,DimensionReferenceKind k2,DimensionVector p,DimensionVector q,DimensionVector d1,DimensionVector d2,bool vertical,out DimensionVector axis)
=>MeasurementDimensionPolicy.TryNativeAxis(k1,k2,p,q,d1,d2,vertical,out axis);
Check(Axis(Plane,Plane,a,b,x,x*(-1),false,out var ax)&&Near(ax.Dot(x),1),"parallel opposite faces provide exact horizontal normal axis");
var face=MeasurementDimensionPolicy.Place(a,b,y,false,ax);
Check(Near(face.Value,3)&&Near(face.A.Z,a.Z)&&Near(face.B.Z,a.Z),"native face distance uses supporting plane, not arbitrary 5ft picked-point XY");
Check(Axis(Plane,Plane,a,b,z,z*(-1),true,out ax)&&Near(ax.Dot(z),1),"horizontal parallel faces support exact vertical dimension");
Check(!Axis(Plane,Plane,a,b,x,y,false,out _),"nonparallel faces do not create native dimension");
Check(!Axis(Plane,Plane,a,b,x,x,true,out _),"horizontal normal rejected for vertical request");
Check(!Axis(Plane,Plane,a,b,P(.001,0,1),P(.001,0,1),true,out _),"sloped face not rounded to vertical native result");
Check(Axis(Point,Point,a,a+P(0,0,3),default,default,true,out ax)&&Near(ax.Dot(z),1),"two exact vertical point references can be tried");
Check(!Axis(Point,Point,a,b,default,default,false,out _),"arbitrary noncoplanar point pair cannot be forced to native horizontal size");
Check(!Axis(Unknown,Unknown,a,b,x,x,false,out _),"cylindrical/unknown surface never fakes a reference");
Check(Axis(LinearEdge,LinearEdge,a,a+P(3,0,7),z,z,false,out ax)&&Near(ax.Dot(x),1),"parallel vertical edges support perpendicular horizontal spacing");
Check(Axis(LinearEdge,LinearEdge,a,a+P(7,0,3),x,x,true,out ax)&&Near(ax.Dot(z),1),"parallel horizontal edges support perpendicular vertical spacing");
Check(!Axis(LinearEdge,LinearEdge,a,b,x,x,true,out _),"oblique separation between edges cannot be forced to vertical native size");
Check(!Axis(LinearEdge,Plane,a,b,x,x,false,out _),"mixed edge/face refs not guessed");
Check(!Axis(Plane,Plane,a,a+y,x,x,false,out _),"coplanar distinct points cannot form nonzero permanent dimension");
bool Confirm(MeasurementLocalDimensionPlacement p,DimensionVector origin,DimensionVector line,DimensionVector axis,double value)
=>MeasurementDimensionPolicy.ConfirmPlacement(p,origin,line,axis,value);
var c=face.A+(face.B-face.A)*.5;
Check(Confirm(face,c,face.A,face.Axis,face.Value),"planned dimension line and origin verified");
Check(Confirm(face,c,face.A+face.Axis*100,face.Axis*(-1),face.Value),"unbounded native line may report any origin on same line, reversed direction valid");
Check(!Confirm(face,c-P(0,0,300),face.A-P(0,0,300),face.Axis,face.Value),"far-away current working plane rejected");
Check(!Confirm(face,c+face.Axis*20,face.A+face.Axis*20,face.Axis,face.Value),"dimension displaced along its own infinite line rejected");
Check(!Confirm(face,c,face.A,y,face.Value),"changed native axis rejected");
Check(!Confirm(face,c,face.A,face.Axis,face.Value+.2),"changed native value rejected");
Check(!Confirm(face,c,face.A,face.Axis,double.NaN),"non-finite native results rejected");
try{MeasurementDimensionPolicy.Place(P(double.NaN,1,1),b,x,false);throw new Exception("nonfinite accepted");}catch(ArgumentException){Check(true,"invalid input point rejected");}
// A local plane is generated from true reference and placement geometry.
Check(MeasurementDimensionPolicy.TryWorkPlane(face,a,z,out var normal)&&Near(Math.Abs(normal.Dot(z)),1),
    "horizontal face size has local horizontal work plane");
Check(MeasurementDimensionPolicy.PlaneMatches(face,normal,face.A,normal*(-1)),
    "work plane coplanar even if normal is reversed");
Check(!MeasurementDimensionPolicy.PlaneMatches(face,normal,face.A+z*2,normal),
    "reject remote work plane and require a local plane");
Check(!MeasurementDimensionPolicy.PlaneMatches(face,normal,face.A,x),
    "reject incompatible plane orientation even at same origin");
Check(!MeasurementDimensionPolicy.TryWorkPlane(face,a,x,out _),
    "edge-on horizontal work plane is rejected");
Check(MeasurementDimensionPolicy.TryWorkPlane(v,a,y,out normal)&&Near(Math.Abs(normal.Dot(y)),1),
    "vertical size uses vertical local work plane through first pick");
Check(Axis(LinearEdge,LinearEdge,a,a+P(3,0,7),z,z,false,out ax),"verified line pair axis");
var edge=MeasurementDimensionPolicy.PlaceNative(a,a+P(3,0,7),x,false,ax,LinearEdge,z);
Check(Near(Math.Abs((edge.A-a).Z),edge.Offset)&&Near(edge.A.X,a.X)&&Near(edge.A.Y,a.Y),
    "parallel vertical edge witnesses follow actual support direction, not offset in another plane");
Check(MeasurementDimensionPolicy.TryWorkPlane(edge,a,y,out normal)&&Near(Math.Abs(normal.Dot(y)),1),
    "parallel vertical edges and horizontal dimension share common vertical work plane");
Check(MeasurementDimensionPolicy.PlaneMatches(edge,normal,a+P(3,0,7),normal),
    "work plane contains both parallel edge picks");
Check(!MeasurementDimensionPolicy.TryWorkPlane(zero,a,z,out _),
    "zero length never creates sketch plane");
var aa=P(0,0,10);var ab=P(10,0,10);var mm=MeasurementDimensionPolicy.FeetPerMm;
Check(MeasurementDimensionPolicy.SameLineEndpoints(aa,ab,ab,aa,.5*mm),"real centerline refs can have reversed endpoint order");
Check(!MeasurementDimensionPolicy.SameLineEndpoints(aa,ab,aa+P(0,1,0),ab+P(0,1,0),.5*mm),"offset straight edge not accepted as centreline");
Check(!MeasurementDimensionPolicy.SameLineEndpoints(aa,ab,aa,ab+P(1,0,0),.5*mm),"collinear but nonmatching extent rejected");
Check(!MeasurementDimensionPolicy.SameLineEndpoints(aa,aa,aa,aa,.5*mm),"degenerate axis centerline rejected");
Check(MeasurementDimensionPolicy.TryAxisPoint(aa,ab,P(4,2,11),mm,out var hit,out var ad)&&Near(hit.X,4)&&Near(hit.Y,0)&&Near(hit.Z,10)&&Near(ad.X,1),
    "real straight axis projection from surface click");
Check(!MeasurementDimensionPolicy.TryAxisPoint(aa,ab,P(11,2,11),mm,out _,out _),"outside axial extent never used as a centreline pick");
Check(MeasurementDimensionPolicy.TryAxisPoint(aa,ab,P(10+.5*mm,2,11),mm,out hit,out _)&&Near(hit.X,10),
    "submillimetre endpoint tolerance clamps to actual centerline endpoint");
Check(!MeasurementDimensionPolicy.TryAxisPoint(aa,ab,P(double.NaN,2,11),mm,out _,out _),"nonfinite centerline pick rejected");
var rng=new Random(450);
for(int i=0;i<500;i++)
{
    var p=P(rng.NextDouble()*200-100,rng.NextDouble()*200-100,rng.NextDouble()*200-100);
    var q=P(rng.NextDouble()*200-100,rng.NextDouble()*200-100,rng.NextDouble()*200-100);
    var plan=MeasurementDimensionPolicy.Place(p,q,x,i%2==0);
    var center=plan.A+(plan.B-plan.A)*.5;
    if(!Near((plan.A-p).Length,plan.Offset)||!Confirm(plan,center,plan.A,plan.Axis,plan.Value))
        throw new Exception("unexpected placement/verification failure "+i);
}
Check(true,"500 random point pairs keep requested direction and bounded local placement");
Console.WriteLine($"{count} local dimension policy checks passed (detached, not live Revit)");
