using VKiPT.Utilities;
using P=VKiPT.Utilities.MeasurePoint3;
using S=VKiPT.Utilities.MeasureScreenPoint;
using R=VKiPT.Utilities.MeasureScreenRect;
using A=VKiPT.Utilities.MeasurementScreenProjection;
int n=0;
void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);n++;}
bool Near(double a,double b)=>Math.Abs(a-b)<1e-8;
bool Eq(S a,double x,double y)=>Near(a.X,x)&&Near(a.Y,y);
var a=new P(100,50,0);var b=new P(110,55,0);var right=new P(1,0,0);var up=new P(0,1,0);
Check(A.TryCreate(a,b,right,up,1000,500,out var p),"orthographic camera basis and zoom rectangle");
Check(p.TryProject(a,out var q)&&Eq(q,0,1),"bottom left corner projected");
Check(p.TryProject(b,out q)&&Eq(q,1,0),"top right corner projected");
Check(p.TryProject(new P(105,52.5,999),out q)&&Eq(q,.5,.5),"occluders/depth don't influence screen location");
Check(p.TryProject(new P(105,52.5,-999),out q)&&Eq(q,.5,.5),"near and far same exact projection");
Check(A.TryCreate(b,a,right,up,1000,500,out var reverse)&&reverse.TryProject(a,out q)&&Eq(q,0,1),"corner order independent");
Check(A.TryCreate(a,b,right,up,1000,500,out var same)&&p.SameAs(same),"unchanged camera can skip redraw");
Check(!p.SameAs(reverse),"changed projection snapshot detected even if reversed corners");
Check(!A.TryCreate(a,b,right,right,1000,500,out _),"non-orthogonal basis denied");
Check(!A.TryCreate(a,b,right,up,800,500,out _),"viewport aspect mismatch refused");
Check(!A.TryCreate(a,a,right,up,1000,500,out _),"zero zoom bounds refused");
Check(!A.TryCreate(a,b,right,up,double.NaN,500,out _),"nonfinite viewport refused");
Check(!p.TryProject(new P(double.NaN,0,0),out _),"nonfinite point refused");
var vr=new P(0,1,0);var vu=new P(0,0,1);
Check(A.TryCreate(new P(50,100,10),new P(50,120,20),vr,vu,1200,600,out var rotated)&&rotated.TryProject(new P(-100,110,15),out q)&&Eq(q,.5,.5),"rotated vertical camera projects exact world coordinates");
var d=1/Math.Sqrt(2);var rr=new P(d,d,0);var uu=new P(0,0,1);
var basePoint=new P(1e7,-1e7,20);var top=basePoint+rr*10+uu*5;
Check(A.TryCreate(basePoint,top,rr,uu,1000,500,out var shared)&&shared.TryProject(basePoint+rr*3+uu*2,out q)&&Eq(q,.3,.6),"precise relative projection with large shared coordinates");
Check(A.Clip(new S(-.5,.5),new S(2,.5),out var ca,out var cb)&&Eq(ca,0,.5)&&Eq(cb,1,.5),"horizontal line correctly clipped to viewport");
Check(A.Clip(new S(.5,-1),new S(.5,2),out ca,out cb)&&Eq(ca,.5,0)&&Eq(cb,.5,1),"vertical clip");
Check(A.Clip(new S(-1,-1),new S(2,2),out ca,out cb)&&Eq(ca,0,0)&&Eq(cb,1,1),"diagonal clip");
Check(!A.Clip(new S(-1,.5),new S(-.2,.7),out _,out _),"fully offscreen segment omitted; numeric card may pin");
Check(A.Clip(new S(.5,.5),new S(.5,.5),out ca,out cb)&&Eq(ca,.5,.5)&&Eq(cb,.5,.5),"zero clearance position retained");
Check(!A.Clip(new S(double.NaN,0),new S(1,1),out _,out _),"invalid clip refused");
var used=new List<R>();
Check(A.TryLabel(120,30,300,200,295,4,true,false,used,out var badge)&&badge.X>=6&&badge.Y>=6&&badge.X+badge.W<=294&&badge.Y+badge.H<=194,"badge never overflows at viewport edge");
used.Add(badge);
Check(A.TryLabel(120,30,300,200,295,4,true,false,used,out var next)&&!badge.Overlaps(next),"alternate placement avoids overlap");
Check(A.TryLabel(120,30,300,200,0,0,false,true,new List<R>(),out var pin)&&Near(pin.X,174)&&Near(pin.Y,6),"perspective/offscreen pin at upper-right");
Check(!A.TryLabel(400,30,300,200,0,0,false,true,new List<R>(),out _),"over-wide label refused, preserve numeric panel");
var rng=new Random(450);for(int i=0;i<500;i++)
{
    var x=new S(rng.NextDouble()*4-1.5,rng.NextDouble()*4-1.5);
    var y=new S(rng.NextDouble()*4-1.5,rng.NextDouble()*4-1.5);
    if(A.Clip(x,y,out var l,out var r))
    {
        if(!A.InViewport(l)||!A.InViewport(r))throw new Exception("clip escaped");
        double Cross(S z)=>(z.X-x.X)*(y.Y-x.Y)-(z.Y-x.Y)*(y.X-x.X);
        if(Math.Abs(Cross(l))>1e-8||Math.Abs(Cross(r))>1e-8)throw new Exception("clip changed actual line");
    }
}
Check(true,"500 random clips stay within viewport and original line");
Console.WriteLine($"TOTAL PASS {n}");
