using System;
using System.Collections.Generic;
using System.Linq;

namespace VKiPT.Utilities.Documentation
{
    internal struct SheetRect
    {
        internal readonly double L,B,R,T;
        internal SheetRect(double l,double b,double r,double t){L=l;B=b;R=r;T=t;}
        internal double W=>R-L;
        internal double H=>T-B;
        internal bool Valid=>Finite(L)&&Finite(B)&&Finite(R)&&Finite(T)&&W>0&&H>0;
        static bool Finite(double x)=>!double.IsNaN(x)&&!double.IsInfinity(x);
        internal bool Contains(SheetRect x,double tol=0)=>x.Valid&&x.L>=L-tol&&x.B>=B-tol&&x.R<=R+tol&&x.T<=T+tol;
        internal bool Hits(SheetRect x,double gap=0,double tol=0)=>R+gap>x.L+tol&&x.R+gap>L+tol&&T+gap>x.B+tol&&x.T+gap>B+tol;
        internal SheetRect Union(SheetRect x)=>new SheetRect(Math.Min(L,x.L),Math.Min(B,x.B),Math.Max(R,x.R),Math.Max(T,x.T));
    }

    // Deterministic bounded bottom-edge/right-edge candidates, with no scaling or rotation.
    internal sealed class SheetPacking
    {
        readonly SheetRect _area;
        readonly double _gap,_tol;
        readonly List<SheetRect> _used=new List<SheetRect>();
        internal SheetPacking(SheetRect area,double gap,double tol)
        {
            if(!area.Valid||gap<0||tol<0||double.IsNaN(gap+tol)||double.IsInfinity(gap+tol))throw new ArgumentException("Недопустимая рабочая область листа.");
            _area=area;_gap=gap;_tol=tol;
        }
        internal int Count=>_used.Count;
        internal bool Accepts(SheetRect r)=>_area.Contains(r,_tol)&&!_used.Any(x=>x.Hits(r,_gap,_tol));
        internal bool Find(double w,double h,out SheetRect found)
        {
            found=default(SheetRect);
            if(w<=0||h<=0||double.IsNaN(w+h)||double.IsInfinity(w+h)||w>_area.W+_tol||h>_area.H+_tol)return false;
            // Try upper-left, then immediately to the right of or below an existing rectangle.
            // At most 2N+1 positions; no exhaustive packing promise.
            var candidates=new List<Tuple<double,double>>{Tuple.Create(_area.L,_area.T)};
            foreach(var r in _used)
            {
                candidates.Add(Tuple.Create(r.R+_gap,r.T));
                candidates.Add(Tuple.Create(_area.L,r.B-_gap));
            }
            foreach(var p in candidates.OrderByDescending(p=>p.Item2).ThenBy(p=>p.Item1))
            {
                var r=new SheetRect(p.Item1,p.Item2-h,p.Item1+w,p.Item2);
                if(Accepts(r)){found=r;return true;}
            }
            return false;
        }
        internal void Add(SheetRect r)
        {
            if(!Accepts(r))throw new InvalidOperationException("Габарит вне рабочей зоны или пересекает размещённые виды.");
            _used.Add(r);
        }
    }
}
