using System;
using System.Collections.Generic;
using System.Linq;

namespace VKiPT.Utilities.Documentation
{
    internal static class DocumentationSafety
    {
        internal static bool Finite(double x)=>!double.IsNaN(x)&&!double.IsInfinity(x);
        // Connected components of nearby points; same transitive semantics as the former all-pairs search.
        // Dense pathological cases stop before excessive work, never produce a partial grouping.
        internal static List<List<int>> Cluster(IList<Tuple<double,double>> points,double distance)
        {
            if(!Finite(distance)||distance<0)throw new ArgumentException("Некорректное расстояние группировки.");
            if(distance==0)return Enumerable.Range(0,points.Count).Select(i=>new List<int>{i}).ToList();
            var parent=Enumerable.Range(0,points.Count).ToArray();
            int Find(int i){while(parent[i]!=i)i=parent[i]=parent[parent[i]];return i;}
            var cells=new Dictionary<Tuple<long,long>,List<int>>();
            long checks=0;
            for(int i=0;i<points.Count;i++)
            {
                var p=points[i];
                double x=p.Item1/distance,y=p.Item2/distance;
                if(!Finite(x)||!Finite(y)||Math.Abs(x)>1e15||Math.Abs(y)>1e15)
                    throw new ArgumentException("Некорректные координаты группировки.");
                long a=(long)Math.Floor(x),b=(long)Math.Floor(y);
                for(int dx=-1;dx<=1;dx++)
                for(int dy=-1;dy<=1;dy++)
                {
                    if(!cells.TryGetValue(Tuple.Create(a+dx,b+dy),out var near))continue;
                    foreach(int j in near)
                    {
                        if(++checks>2000000)throw new InvalidOperationException("Слишком плотная область. Выполните оформление по участкам.");
                        if(Find(i)==Find(j))continue;
                        double u=(p.Item1-points[j].Item1)/distance,v=(p.Item2-points[j].Item2)/distance;
                        if(u*u+v*v<=1)parent[Find(i)]=Find(j);
                    }
                }
                var key=Tuple.Create(a,b);
                if(!cells.TryGetValue(key,out var own))cells[key]=own=new List<int>();
                own.Add(i);
            }
            return Enumerable.Range(0,points.Count).GroupBy(Find).Select(g=>g.ToList()).ToList();
        }

        internal static string UniqueName(string stem,Func<string,bool> exists)
        {
            if(!exists(stem))return stem;
            for(int i=2;i<=10000;i++)
            {
                string candidate=stem+" ("+i+")";
                if(!exists(candidate))return candidate;
            }
            throw new InvalidOperationException("Не удалось подобрать свободное имя файла.");
        }
    }
}
