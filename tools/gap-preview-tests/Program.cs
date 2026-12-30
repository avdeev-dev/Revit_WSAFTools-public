using System;
using System.Linq;
using G=VKiPT.Utilities.Shared.PipeSpacingGeometry;
using P=VKiPT.Utilities.Shared.PipeGapProjection;

class Program
{
    static int checks;
    static void Check(bool value,string label){checks++;if(!value)throw new Exception(label);}
    static G.Point Pt(double x,double y)=>new G.Point(x,y);
    static P.Profile Body(long id,double x1,double y1,double x2,double y2,double half,long link=0)=>
        new P.Profile(new G.Segment(id,Pt(x1,y1),Pt(x2,y2)),half,link);
    static bool Near(double a,double b)=>Math.Abs(a-b)<1e-8;
    static void Main()
    {
        var main=Body(1,0,0,20,0,1);
        var up=Body(2,0,6,20,6,2);
        var down=Body(3,20,-7,0,-7,1);
        var r=P.Nearest(main,new[]{up,down},Pt(8,0),10,false);
        Check(r.Length==2,"two sides");Check(Near(r[0].Distance,5)&&Near(r[1].Distance,3),"skin-to-skin unequal radius");
        Check(Near(r[0].A.Y,-1)&&Near(r[0].B.Y,-6)&&Near(r[1].A.Y,1)&&Near(r[1].B.Y,4),"surface endpoints");
        Check(Near(r[0].A.X,8)&&Near(r[1].B.X,8),"cursor station");
        r=P.Nearest(main,new[]{up,down},Pt(8,0),10,true);
        Check(Near(r[0].Distance,7)&&Near(r[1].Distance,6),"axis option");
        r=P.Nearest(main.Shift(Pt(0,2)),new[]{up,down},Pt(8,2),10,false);
        Check(Near(r[0].Distance,7)&&Near(r[1].Distance,1),"updates during motion");
        r=P.Nearest(main,new[]{up,down},Pt(8,0),3,false);
        Check(r.Length==1&&r[0].Id==2,"radius in surface mode");
        var near=Body(9,0,4,20,4,1);
        r=P.Nearest(main,new[]{up,near,down},Pt(8,0),10,false);
        Check(r[1].Id==9&&Near(r[1].Distance,2),"closest physical surface");
        r=P.Nearest(main,new[]{Body(4,4,4,4,10,1)},Pt(4,0),10,false);
        Check(r.Length==1&&Near(r[0].Distance,3),"perpendicular target finite projected end");
        r=P.Nearest(main,new[]{Body(4,4,4,4,10,1)},Pt(8,0),10,false);
        Check(r.Length==0,"not infinite extension");
        r=P.Nearest(main,new[]{Body(4,0,5,20,15,1)},Pt(10,0),20,false);
        Check(r.Length==1&&Near(r[0].Distance,9-Math.Sqrt(1.25)),"skew target");
        r=P.Nearest(main,new[]{Body(4,0,1,20,1,1)},Pt(8,0),10,false);
        Check(r.Any(x=>x.Distance==0),"projected contact");
        r=P.Nearest(main,new[]{Body(1,0,4,20,4,1,100),main},Pt(8,0),10,false);
        Check(r.Length==1&&r[0].Link==100,"identity includes link instance");
        r=P.Nearest(main,new[]{Body(6,0,4,20,4,1),Body(4,0,4,20,4,1)},Pt(8,0),10,false);
        Check(r.Length==1&&r[0].Id==4,"deterministic tie");
        Check(P.Nearest(main,new[]{default(P.Profile)},Pt(8,0),10,false).Length==0,"reject invalid profile");
        Check(P.Nearest(main,new[]{up},Pt(double.NaN,0),10,false).Length==0,"reject invalid pointer");
        Check(P.Nearest(main,new[]{up},Pt(8,0),double.NaN,false).Length==0,"reject invalid max");
        var rng=new Random(455);
        for(int i=0;i<200;i++)
        {
            double theta=rng.NextDouble()*Math.PI*2,c=Math.Cos(theta),s=Math.Sin(theta);
            G.Point Rotate(double x,double y)=>Pt(c*x-s*y,s*x+c*y);
            P.Profile Rotated(long id,double y,double rad)=>new P.Profile(new G.Segment(id,Rotate(0,y),Rotate(20,y)),rad);
            double separation=3+rng.NextDouble()*20,ra=.1+rng.NextDouble(),rb=.1+rng.NextDouble();
            var a=Rotated(1,0,ra);var b=Rotated(2,separation,rb);
            r=P.Nearest(a,new[]{b},Rotate(10,0),30,false);
            Check(r.Length==1&&Near(r[0].Distance,separation-ra-rb),"view rotation / section basis");
            Check(Near((r[0].B-r[0].A).Dot(a.Axis.Direction),0),"orthogonality");
        }
        Console.WriteLine("PASS gap preview: "+checks+" checks");
    }
}
