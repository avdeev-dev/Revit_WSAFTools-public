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
Console.WriteLine($"{count} detached perpendicular-policy checks passed (not actual Revit geometry)");
