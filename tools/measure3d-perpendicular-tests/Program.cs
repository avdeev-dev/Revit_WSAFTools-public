using VKiPT.Utilities;
using static VKiPT.Utilities.MeasurementPerpendicularStatus;
using static VKiPT.Utilities.MeasurementDirection;
int count=0;
void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);count++;}
MeasurePoint P(double x,double y,double z)=>new MeasurePoint(x,y,z);
var x=P(1,0,0);var y=P(0,1,0);var z=P(0,0,1);
double length;
MeasurementPerpendicularStatus Validate(MeasurePoint a,MeasurePoint b,MeasurePoint n,bool face=true,bool inside=true,MeasurementDirection d=Auto)
    =>MeasurementPerpendicularPolicy.Validate(a,b,n,face,inside,d,out length);
Check(MeasurementPerpendicularPolicy.Validate(P(3,5,8),P(0,5,8),x,true,true,Auto,out var dist)==Confirmed&&Math.Abs(dist-3)<1e-10,"nonparallel element to wall: use actual 90° foot, not second click");
Check(Validate(P(3,5,8),P(0,9,8),x)==NotPerpendicular,"second clicked point usually diagonal and is rejected as a foot");
Check(Validate(P(5,5,3),P(2,2,3),P(1,1,0))==Confirmed,"angled vertical wall true normal accepted without world axis snap");
Check(Validate(P(5,5,3),P(2,2,3),P(1,1,0),d:Horizontal)==Confirmed,"angle in model XY still horizontal when it is a true normal");
Check(Validate(P(5,5,3),P(2,2,3),P(1,1,0),d:X)==WrongDirection,"angled wall cannot provide X axis distance");
Check(Validate(P(3,5,8),P(0,5,8),P(-1,0,0),d:X)==Confirmed,"orientation of face normal does not change distance");
Check(Validate(P(3,5,8),P(0,5,8),x,d:Y)==WrongDirection,"wrong explicit Y refused");
Check(Validate(P(2,1,4),P(2,1,0),z,d:Vertical)==Confirmed,"vertical true floor face normal");
Check(Validate(P(2,1,4),P(2,1,0),z,d:Horizontal)==WrongDirection,"vertical floor distance cannot become horizontal projection");
Check(Validate(P(3,5,8),P(0,5,8),x,inside:false)==OutsideTarget,"trimmed face hole or boundary outside denies otherwise plausible normal");
Check(Validate(P(3,5,8),P(0,5,8),y,face:false)==Confirmed,"actual finite edge tangent has 90° segment");
Check(Validate(P(3,5,8),P(0,4,8),y,face:false)==NotPerpendicular,"edge endpoint closest point without 90° is refused");
Check(Validate(P(3,5,8),P(0,5,8),y,face:false,inside:false)==OutsideTarget,"bounded edge foot outside segment refused");
Check(Validate(P(1,2,3),P(1,2,3),x)==Confirmed,"true face contact returns zero, no synthetic offset");
Check(Validate(P(1,2,3),P(1,2,3),x,d:Y)==WrongDirection,"zero contact cannot fabricate Y direction");
Check(Validate(P(1,2,3),P(1,2,3),x,face:false,d:Vertical)==WrongDirection,"zero edge contact has no proven selected axis");
Check(Validate(P(3,5,8),P(0,5,8),P(0,0,0))==Invalid,"invalid face normal refused");
Check(Validate(P(double.NaN,5,8),P(0,5,8),x)==Invalid,"nonfinite picked surface coordinate refused");
Check(Validate(P(3,5,8),P(0,5,8),x,d:Spatial)==Invalid,"spatial mode not routed through perpendicular adapter");
MeasurePoint T(MeasurePoint p)=>P(1e6-p.Y,-2e6+p.X,p.Z+1e4);
Check(Validate(T(P(3,5,8)),T(P(0,5,8)),y)==Confirmed,"rigid linked rotation/translation gives exact 90° in host coordinates");
Check(Validate(P(1000000+3,0,0),P(1000000,0,0),x)==Confirmed,"large translated coordinates preserve direction");
Check(Validate(P(3,5,8),P(0,5,8),P(1,1e-10,0))==Confirmed,"numerically insignificant computation noise accepted");
Check(Validate(P(300,0,0),P(0,.01,0),x)==NotPerpendicular,"long line with tangential residual above physical tolerance refused");
var rng=new Random(451);
for(int i=0;i<500;i++)
{
    double theta=rng.NextDouble()*Math.PI*2;
    var n=P(Math.Cos(theta),Math.Sin(theta),0);
    var b=P(rng.NextDouble()*1000,rng.NextDouble()*1000,rng.NextDouble()*1000);
    double r=rng.NextDouble()*100+1;
    var a=P(b.X+r*n.X,b.Y+r*n.Y,b.Z);
    if(MeasurementPerpendicularPolicy.Validate(a,b,n,true,true,Auto,out var d)!=Confirmed||Math.Abs(r-d)>1e-9)
        throw new Exception("true perpendicular rejected "+i);
    var wrong=P(b.X+.1*n.Y,b.Y-.1*n.X,b.Z);
    if(Validate(a,wrong,n)!=NotPerpendicular)throw new Exception("false right angle accepted "+i);
}
Check(true,"500 random rotated finite-face normals accepted, tangentially displaced alternatives rejected");
// Start-face normal is independent of the normal of the target wall;
// candidates here are synthetic, already verified geometry intersections.
MeasurementLockedHit H(double a,double b,double c,bool inside=true)=>new MeasurementLockedHit(P(a,b,c),inside);
var origin=P(0,0,0);
bool Pick(MeasurePoint a,MeasurePoint n,MeasurePoint click,MeasurementLockedHit[] hits,MeasurementDirection d,out MeasurePoint pt,out double value)
    =>MeasurementPerpendicularPolicy.ChooseLockedHit(a,n,click,hits,d,out pt,out value)==Confirmed;
Check(Pick(origin,x,P(6,3,0),new[]{H(10,0,0),H(6,0,0)},Auto,out var foot,out var value)&&foot.X==6&&Math.Abs(value-6)<1e-10,
    "start normal locked: nonparallel target wall intersection nearest second click");
Check(Pick(origin,x,P(9,3,0),new[]{H(6,0,0),H(10,0,0)},Auto,out foot,out value)&&foot.X==10,
    "second click chooses right intersection, not its own XY coordinates");
Check(Pick(origin,x,P(-6,2,0),new[]{H(4,0,0),H(-7,0,0)},Auto,out foot,out value)&&foot.X==-7,
    "normal axis can point to either side as indicated by second click");
Check(!Pick(origin,x,P(-6,2,0),new[]{H(4,0,0)},Auto,out _,out _),
    "no intersection on indicated side never jumps to opposite side");
Check(!Pick(origin,x,P(6,2,0),Array.Empty<MeasurementLockedHit>(),Auto,out _,out _),
    "no real intersection returns no value");
Check(!Pick(origin,x,P(6,2,0),new[]{H(6,0,0,false)},Auto,out _,out _),
    "intersection in target hole or outside finite geometry is rejected");
Check(!Pick(origin,x,P(6,2,0),new[]{H(6,1,0)},Auto,out _,out _),
    "candidate off actual first normal is rejected");
Check(Pick(origin,P(1,1,0),P(4,3,2),new[]{H(4,4,0)},Horizontal,out foot,out value)&&Math.Abs(value-Math.Sqrt(32))<1e-10,
    "rotated first face locks actual normal, not global X/Y axes");
Check(!Pick(origin,P(1,1,0),P(4,3,2),new[]{H(4,4,0)},X,out _,out _),
    "explicit X rejects angled first normal");
Check(Pick(origin,z,P(2,2,9),new[]{H(0,0,8)},Vertical,out foot,out value)&&value==8,
    "vertical first normal intersects second target");
Check(Pick(origin,x,P(0,5,0),new[]{H(-4,0,0),H(4,0,0)},Auto,out foot,out value)&&foot.X==4,
    "tie without directional cue deterministically prefers positive normal");
Check(Pick(origin,x,P(0,5,0),new[]{H(4,0,0),H(-4,0,0)},Auto,out foot,out value)&&foot.X==4,
    "tied intersection result independent of enumeration order");
Check(Pick(origin,x,P(1,2,0),new[]{H(0,0,0)},Auto,out foot,out value)&&value==0,
    "actual contact can yield zero with confirmed normal");
var corners=Enumerable.Range(0,8).Select(i=>P((i&1)==0?100:104,(i&2)==0?10:12,(i&4)==0?3:8)).ToArray();
Check(MeasurementPerpendicularPolicy.TryBoundedAxis(P(90,11,5),x,corners,.5,out var low,out var high)&&low.X==99.5&&high.X==104.5&&low.Y==11&&high.Z==5,
    "finite native intersection line spans conservative extent along actual start normal");
Check(!MeasurementPerpendicularPolicy.TryBoundedAxis(origin,x,corners.Take(7),.5,out _,out _),
    "incomplete extent cannot claim bounded intersection search");
Check(!MeasurementPerpendicularPolicy.TryBoundedAxis(origin,P(0,0,0),corners,.5,out _,out _),
    "invalid normal cannot construct search line");
Check(!MeasurementPerpendicularPolicy.TryBoundedAxis(origin,x,corners,-1,out _,out _),
    "invalid range margin rejected");
Check(Pick(T(origin),y,T(P(6,3,0)),new[]{new MeasurementLockedHit(T(P(6,0,0)),true)},Auto,out foot,out value)&&Math.Abs(value-6)<1e-10,
    "linked transform preserves first-normal intersection and distance");
for(int i=0;i<500;i++)
{
    double theta=rng.NextDouble()*Math.PI*2;
    var n=P(Math.Cos(theta),Math.Sin(theta),0);var start=P(rng.NextDouble()*1000,rng.NextDouble()*1000,3);
    double d=1+rng.NextDouble()*200;
    var exact=P(start.X+d*n.X,start.Y+d*n.Y,start.Z);
    var click=P(exact.X-.5*n.Y,exact.Y+.5*n.X,exact.Z+2);
    var wrong=P(exact.X+.01*n.Y,exact.Y-.01*n.X,exact.Z);
    if(!Pick(start,n,click,new[]{new MeasurementLockedHit(wrong,true),new MeasurementLockedHit(exact,true)},Auto,out var chosen,out var measured)||
        MeasurementMath.Distance(exact,chosen).Spatial>1e-9||Math.Abs(measured-d)>1e-9)
        throw new Exception("wrong first-normal hit selected "+i);
}
Check(true,"500 random first-lock intersections ignore invalid off-normal candidate and preserve exact distance");
// Reverse-lock Auto: pipe-side click misses the floor with horizontal
// radial normal; actual cylindrical station and first-solid intersections
// are verified by the adapter. Numeric fixtures model those native hits.
bool Gap(MeasurePoint support,MeasurePoint n,MeasurePoint seed,MeasurementLockedHit[] hits,out MeasurePoint pt,out double distance)
    =>MeasurementPerpendicularPolicy.ChooseLockedHit(support,n,seed,hits,Auto,out pt,out distance,true)==Confirmed;
Check(MeasurementPerpendicularPolicy.TryAxisSeed(P(2,1,6),P(0,0,6),x,out var station)&&station.X==2&&station.Y==0&&station.Z==6,
    "pipe side click maps to local axis station only as search seed");
Check(!MeasurementPerpendicularPolicy.TryAxisSeed(P(2,1,6),origin,P(0,0,0),out _),"invalid cylinder axis cannot supply seed");
Check(Gap(P(2,0,0),z,station,new[]{H(2,0,7),H(2,0,5)},out foot,out value)&&foot.Z==5&&value==5,
    "pipe-floor reverse normal selects real lower surface, not top or side click");
Check(Gap(P(2,0,0),z,P(2,0,7),new[]{H(2,0,7),H(2,0,5)},out foot,out value)&&foot.Z==5,
    "nearest floor clearance is independent of upper click position");
Check(!Gap(P(2,0,0),z,station,new[]{H(2,0,5,false)},out _,out _),"no actual finite source hit must refuse");
Check(!Gap(P(2,0,0),z,station,new[]{H(2,0,-5),H(3,0,5)},out _,out _),"wrong side and diagonal source hits refused");
Check(Gap(P(0,2,4),x,P(6,2,4),new[]{H(7,2,4),H(5,2,4)},out foot,out value)&&value==5,
    "reverse normal perpendicular to second wall picks real nearest first face");
Check(Gap(T(P(2,0,0)),z,T(station),new[]{new MeasurementLockedHit(T(P(2,0,7)),true),new MeasurementLockedHit(T(P(2,0,5)),true)},out foot,out value)
    &&Math.Abs(value-5)<1e-10,"linked rotated-translated pipe-floor case preserves vertical clearance");
Check(MeasurementPerpendicularPolicy.TryAxisSeed(P(3,2,6),P(0,0,3),P(1,0,1),out var sloped)
    &&Math.Abs(sloped.X-3)<1e-10&&Math.Abs(sloped.Y)<1e-10&&Math.Abs(sloped.Z-6)<1e-10,
    "inclined cylinder uses actual axis station, not horizontal assumption");
Check(MeasurementPerpendicularPolicy.TrySegmentSeed(P(2,1,6),P(0,0,6),P(10,0,6),out station)
    &&station.X==2&&station.Y==0&&station.Z==6,"straight duct side or edge uses bounded true centerline station");
Check(!MeasurementPerpendicularPolicy.TrySegmentSeed(P(11,1,6),P(0,0,6),P(10,0,6),out _),
    "straight MEP seed cannot extend beyond actual finite axis");
MeasurementSurfaceCandidate S(MeasurePoint point,MeasurePoint direction,bool planar=true,bool face=true)
    =>new(point,direction,face,planar);
var near=MeasurementPerpendicularPolicy.ChooseNearSurface(origin,new[]{S(P(0,0,.001),z),S(P(0,0,.005),z)},out var choices);
Check(near==MeasurementSurfaceStatus.Confirmed&&choices.Count==1&&choices[0]==0,"nearest distinct finite surface is selected");
near=MeasurementPerpendicularPolicy.ChooseNearSurface(origin,new[]{S(origin,z),S(origin,x)},out choices);
Check(near==MeasurementSurfaceStatus.Ambiguous,"corner face ambiguity does not guess");
near=MeasurementPerpendicularPolicy.ChooseNearSurface(origin,new[]{S(origin,z),S(origin,P(0,0,-1))},out choices);
Check(near==MeasurementSurfaceStatus.Confirmed&&choices.Count==2,"equivalent coplanar split face accepted");
near=MeasurementPerpendicularPolicy.ChooseNearSurface(origin,new[]{S(P(0,0,.1),z)},out choices);
Check(near==MeasurementSurfaceStatus.Missing,"point not within physical click tolerance is refused");
near=MeasurementPerpendicularPolicy.ChooseNearSurface(origin,new[]{S(origin,z,false),S(origin,z,false)},out choices);
Check(near==MeasurementSurfaceStatus.Ambiguous,"different curved faces not assumed equivalent");
Console.WriteLine($"{count} detached perpendicular-policy checks passed (not actual Revit geometry)");
