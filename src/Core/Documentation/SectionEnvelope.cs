using System;
using System.Collections.Generic;

namespace VKiPT.Utilities.Documentation
{
    // Pure geometry in a consistently scaled section coordinate system.
    internal sealed class SectionEnvelope
    {
        internal double X0=double.PositiveInfinity,Y0=double.PositiveInfinity,Z0=double.PositiveInfinity;
        internal double X1=double.NegativeInfinity,Y1=double.NegativeInfinity,Z1=double.NegativeInfinity;
        internal int Count;
        static bool Finite(double d)=>!double.IsNaN(d)&&!double.IsInfinity(d);
        internal bool Add(double x,double y,double z)
        {
            if(!Finite(x)||!Finite(y)||!Finite(z))return false;
            X0=Math.Min(X0,x);Y0=Math.Min(Y0,y);Z0=Math.Min(Z0,z);
            X1=Math.Max(X1,x);Y1=Math.Max(Y1,y);Z1=Math.Max(Z1,z);
            Count++;return true;
        }
        internal bool Expand(double margin,double minExtent)
        {
            if(Count==0||!Finite(margin)||!Finite(minExtent)||margin<0||minExtent<=0)return false;
            Grow(ref X0,ref X1,margin,minExtent);Grow(ref Y0,ref Y1,margin,minExtent);Grow(ref Z0,ref Z1,margin,minExtent);
            return Finite(X1-X0)&&Finite(Y1-Y0)&&Finite(Z1-Z0);
        }
        static void Grow(ref double a,ref double b,double margin,double min)
        {
            double extra=Math.Max(margin,(min-(b-a))/2);
            a-=extra;b+=extra;
        }
        internal bool Near(SectionEnvelope other,double tol)
            => other!=null&&Count>0&&other.Count>0&&Finite(tol)&&tol>=0&&
                Math.Abs(X0-other.X0)<=tol&&Math.Abs(X1-other.X1)<=tol&&
                Math.Abs(Y0-other.Y0)<=tol&&Math.Abs(Y1-other.Y1)<=tol&&
                Math.Abs(Z0-other.Z0)<=tol&&Math.Abs(Z1-other.Z1)<=tol;
    }

    internal static class SectionNames
    {
        internal static string Unique(IEnumerable<string> names,string mask,Func<int,string> fill)
        {
            var taken=new HashSet<string>(names,StringComparer.OrdinalIgnoreCase);
            string Clean(string s)
            {
                foreach(char c in "\\:{}[]|;<>?`~")s=s.Replace(c,'_');
                s=s.Trim();
                return s.Length==0?"Разрез":s;
            }
            // Bounded even if a malformed mask produces identical names.
            if((mask??"").Contains("{n}"))
                for(int n=1;n<=taken.Count+1;n++)
                {
                    string s=Clean(fill(n));
                    if(!taken.Contains(s))return s;
                }
            string b=Clean(fill(0));
            if(!taken.Contains(b))return b;
            for(int n=2;n<=taken.Count+2;n++)
            {
                string s=b+" ("+n+")";
                if(!taken.Contains(s))return s;
            }
            throw new InvalidOperationException("Не удалось подобрать имя разреза.");
        }
    }
}
