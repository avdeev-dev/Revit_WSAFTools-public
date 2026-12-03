using System;
using System.Collections.Generic;
using System.Linq;

namespace VKiPT.Utilities.Documentation
{
    // Coordinates in sheet millimetres (or consistently scaled model units).
    internal static class AnnotationPlacement
    {
        internal static List<Tuple<double,double>> Candidates(double width,double height,double unit,bool leader)
        {
            var result=new List<Tuple<double,double>>();
            if(!Valid(width)||!Valid(height)||!Valid(unit)) return result;
            double step=height+1.5*unit, dx=(leader?8:3)*unit, dy=dx;
            for(int ring=0;ring<10;ring++)
            {
                double ox=dx+ring*6*unit,oy=dy+ring*step;
                result.Add(Tuple.Create(ox,oy));result.Add(Tuple.Create(-ox-width,oy));
                result.Add(Tuple.Create(ox,-oy-height));result.Add(Tuple.Create(-ox-width,-oy-height));
                result.Add(Tuple.Create(-width/2,oy+2*unit));result.Add(Tuple.Create(-width/2,-oy-height-2*unit));
                result.Add(Tuple.Create(ox+4*unit,-height/2));result.Add(Tuple.Create(-ox-width-4*unit,-height/2));
            }
            // Shortest estimated distance from anchor to box, stable tie ordering.
            return result.OrderBy(p=>Distance(p.Item1,p.Item2,width,height)).ToList();
        }
        static bool Valid(double v)=>v>0&&!double.IsNaN(v)&&!double.IsInfinity(v);
        internal static double Distance(double x,double y,double w,double h)
        {
            double dx=Math.Max(0,Math.Max(x,-x-w)),dy=Math.Max(0,Math.Max(y,-y-h));
            return dx*dx+dy*dy;
        }
    }
}
