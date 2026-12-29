using System;
using System.Linq;
using System.Collections.Generic;

namespace VKiPT.Utilities.GwsLength
{
    /// <summary>Плановая точка в миллиметрах.</summary>
    public struct RoutePoint
    {
        public double X;
        public double Y;
        public RoutePoint(double x, double y) { X = x; Y = y; }
    }

    /// <summary>Осеориентированный прямоугольник препятствия в миллиметрах.</summary>
    public struct RouteRect
    {
        public double MinX, MinY, MaxX, MaxY;
        public RouteRect(double minX, double minY, double maxX, double maxY)
        {
            MinX = Math.Min(minX, maxX); MaxX = Math.Max(minX, maxX);
            MinY = Math.Min(minY, maxY); MaxY = Math.Max(minY, maxY);
        }
        public RouteRect Inflate(double d) => new RouteRect(MinX - d, MinY - d, MaxX + d, MaxY + d);
    }

    // Convex planar section in mm. Shaft geometry uses the actual transformed
    // cross section, not the twice-rotated world AABB. Structural rectangles
    // use the same clipping contract.
    public sealed class RouteFootprint
    {
        const double Eps=1e-7;
        public readonly List<RoutePoint> Points;
        public readonly RouteRect Bounds;
        public readonly double Area;
        RouteFootprint(List<RoutePoint> points)
        {
            Points=points;
            Bounds=new RouteRect(points.Min(p=>p.X),points.Min(p=>p.Y),points.Max(p=>p.X),points.Max(p=>p.Y));
            Area=PolygonArea(points);
        }
        static double Cross(RoutePoint a,RoutePoint b,RoutePoint c)
            =>(b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X);
        static double PolygonArea(IList<RoutePoint> p)
        {
            if(p.Count<3)return 0;
            double sum=0;
            for(int i=1;i+1<p.Count;i++)sum+=Cross(p[0],p[i],p[i+1]);
            return Math.Abs(sum)*0.5;
        }
        public static RouteFootprint FromPoints(IEnumerable<RoutePoint> input)
        {
            var p=input.Where(x=>!double.IsNaN(x.X)&&!double.IsInfinity(x.X)&&!double.IsNaN(x.Y)&&!double.IsInfinity(x.Y))
                .OrderBy(x=>x.X).ThenBy(x=>x.Y).ToList();
            var unique=new List<RoutePoint>();
            foreach(var x in p)if(unique.Count==0||GwsRoutePlanner.Euclidean(x,unique[unique.Count-1])>Eps)unique.Add(x);
            if(unique.Count<3)return null;
            var hull=new List<RoutePoint>();
            foreach(var x in unique)
            {
                while(hull.Count>=2&&Cross(hull[hull.Count-2],hull[hull.Count-1],x)<=Eps)hull.RemoveAt(hull.Count-1);
                hull.Add(x);
            }
            int lower=hull.Count;
            for(int i=unique.Count-2;i>=0;i--)
            {
                var x=unique[i];
                while(hull.Count>lower&&Cross(hull[hull.Count-2],hull[hull.Count-1],x)<=Eps)hull.RemoveAt(hull.Count-1);
                hull.Add(x);
            }
            hull.RemoveAt(hull.Count-1);
            return hull.Count>=3&&PolygonArea(hull)>Eps?new RouteFootprint(hull):null;
        }
        public static RouteFootprint FromRect(RouteRect r)=>FromPoints(new[]{new RoutePoint(r.MinX,r.MinY),
            new RoutePoint(r.MaxX,r.MinY),new RoutePoint(r.MaxX,r.MaxY),new RoutePoint(r.MinX,r.MaxY)});
        public bool Contains(RoutePoint p)=>Clip(p,p,out _,out _);
        public bool Clip(RoutePoint a,RoutePoint b,out double lo,out double hi)
        {
            lo=0;hi=1;
            if(Math.Max(a.X,b.X)<Bounds.MinX-Eps||Math.Min(a.X,b.X)>Bounds.MaxX+Eps||
                Math.Max(a.Y,b.Y)<Bounds.MinY-Eps||Math.Min(a.Y,b.Y)>Bounds.MaxY+Eps)return false;
            for(int i=0;i<Points.Count;i++)
            {
                var x=Points[i];var y=Points[(i+1)%Points.Count];
                double len=GwsRoutePlanner.Euclidean(x,y);
                if(len<=Eps)continue;
                double f=Cross(x,y,a)/len,g=Cross(x,y,b)/len-f;
                if(Math.Abs(g)<=Eps){if(f < -Eps)return false;continue;}
                double t=(-Eps-f)/g;
                if(g>0)lo=Math.Max(lo,t);else hi=Math.Min(hi,t);
                if(lo>hi+Eps)return false;
            }
            return true;
        }
        public double OverlapArea(RouteFootprint other)
        {
            var output=Points.ToList();
            for(int i=0;i<other.Points.Count&&output.Count>0;i++)
            {
                var a=other.Points[i];var b=other.Points[(i+1)%other.Points.Count];
                var next=new List<RoutePoint>();var prev=output[output.Count-1];double fp=Cross(a,b,prev);
                foreach(var p in output)
                {
                    double f=Cross(a,b,p);
                    if((f>=-Eps)!=(fp>=-Eps))
                    {
                        double t=fp/(fp-f);
                        next.Add(new RoutePoint(prev.X+(p.X-prev.X)*t,prev.Y+(p.Y-prev.Y)*t));
                    }
                    if(f>=-Eps)next.Add(p);
                    prev=p;fp=f;
                }
                output=next;
            }
            return PolygonArea(output);
        }
        public RouteFootprint Expand(double d)
        {
            if(d<=Eps)return this;
            var result=new List<RoutePoint>();
            for(int i=0;i<Points.Count;i++)
            {
                var a=Points[(i+Points.Count-1)%Points.Count];var b=Points[i];var c=Points[(i+1)%Points.Count];
                double len1=GwsRoutePlanner.Euclidean(a,b),len2=GwsRoutePlanner.Euclidean(b,c);
                double nx=(b.Y-a.Y)/len1,ny=(a.X-b.X)/len1,mx=(c.Y-b.Y)/len2,my=(b.X-c.X)/len2;
                double denom=1+nx*mx+ny*my;
                // Extremely sharp corners: use conservative circumscribing square Minkowski sum.
                if(denom<0.05)return FromPoints(Points.SelectMany(p=>new[]{new RoutePoint(p.X-d,p.Y-d),
                    new RoutePoint(p.X-d,p.Y+d),new RoutePoint(p.X+d,p.Y-d),new RoutePoint(p.X+d,p.Y+d)}));
                result.Add(new RoutePoint(b.X+d*(nx+mx)/denom,b.Y+d*(ny+my)/denom));
            }
            return FromPoints(result);
        }
        public RoutePoint Center=>new RoutePoint(Points.Average(p=>p.X),Points.Average(p=>p.Y));
        public IEnumerable<RoutePoint> Samples()
        {
            yield return Center;
            foreach(double x in new[]{0.1,0.3,0.5,0.7,0.9})
                foreach(double y in new[]{0.1,0.3,0.5,0.7,0.9})
                {
                    var p=new RoutePoint(Bounds.MinX+x*(Bounds.MaxX-Bounds.MinX),Bounds.MinY+y*(Bounds.MaxY-Bounds.MinY));
                    if(Contains(p))yield return p;
                }
            foreach(var p in Points)yield return new RoutePoint(p.X*0.9+Center.X*0.1,p.Y*0.9+Center.Y*0.1);
        }
    }

    // A single endpoint-pair search uses one clearance and one detached
    // obstacle snapshot. Reuse its exact expanded polygons, never share
    // model geometry/cache across searches or workers.
    internal sealed class RouteExpansionMetrics
    {
        internal int Created,Reused;
    }

    internal sealed class RouteExpansionCache
    {
        const int Capacity=4096;
        readonly double clearance;
        readonly RouteExpansionMetrics metrics;
        readonly Dictionary<RouteFootprint,RouteFootprint> expanded=new Dictionary<RouteFootprint,RouteFootprint>();
        internal RouteExpansionCache(double clearance,RouteExpansionMetrics metrics)
        {this.clearance=clearance;this.metrics=metrics;}
        internal RouteFootprint Get(RouteFootprint footprint)
        {
            if(expanded.TryGetValue(footprint,out var existing))
            {
                if(metrics!=null)metrics.Reused++;
                return existing;
            }
            var value=footprint.Expand(clearance);
            if(expanded.Count<Capacity)expanded.Add(footprint,value);
            if(metrics!=null)metrics.Created++;
            return value;
        }
    }

    internal struct VerticalAxisProbe
    {
        internal readonly bool Complete,Intersects;
        internal VerticalAxisProbe(bool complete,bool intersects)
        {Complete=complete;Intersects=intersects;}
    }

    // Shared only by the obstacle caches of one guarded API-thread analysis.
    // Once exhausted, further exact probes run uncached without changing
    // geometry evidence or evicting already known results.
    internal sealed class VerticalAxisCacheBudget
    {
        const int Capacity=16384;
        int remaining;
        internal VerticalAxisCacheBudget(int capacity=Capacity)
        {remaining=Math.Max(0,capacity);}
        internal bool TryReserve()
        {
            if(remaining<=0)return false;
            remaining--;
            return true;
        }
    }

    // Owned by one obstacle during one guarded analysis. Coordinates are
    // exact (no tolerance buckets), and an incomplete/failed geometry read
    // is never cached as proof or prevented from being retried.
    internal sealed class VerticalAxisProbeCache
    {
        const int Capacity=256;
        readonly VerticalAxisCacheBudget budget;
        readonly Dictionary<Tuple<double,double,double,double>,VerticalAxisProbe> known=
            new Dictionary<Tuple<double,double,double,double>,VerticalAxisProbe>();
        internal VerticalAxisProbeCache(VerticalAxisCacheBudget budget=null)
        {this.budget=budget??new VerticalAxisCacheBudget();}
        internal VerticalAxisProbe Get(double x,double y,double lower,double upper,Func<VerticalAxisProbe> probe)
        {
            var key=Tuple.Create(x,y,lower,upper);
            if(known.TryGetValue(key,out var existing))return existing;
            var evidence=probe();
            if(evidence.Complete&&known.Count<Capacity&&budget.TryReserve())known.Add(key,evidence);
            return evidence;
        }
    }

    public sealed class RouteObstacle
    {
        public readonly RouteFootprint Footprint;
        public readonly string Identity;
        public readonly bool OwnOpening;
        public RouteObstacle(RouteFootprint footprint,string identity,bool ownOpening=false)
        {Footprint=footprint;Identity=identity;OwnOpening=ownOpening;}
    }

    public sealed class RoutePlan
    {
        public bool Success;
        public double LengthMm;
        public List<RoutePoint> Points = new List<RoutePoint>();
        public string Error;
        public double GridStepMm;
        public int VisitedNodes;
        public bool EndpointTransitions;
        public double EndpointAllowanceMm;
        public bool SearchLimited;
        public int EndpointPairsTried, EndpointPairsLimited;
        public bool ShortestWithinSearchProven;

    }

    /// <summary>
    /// Поиск кратчайшей ломаной по графу видимости; прежний сеточный алгоритм сохранён для сравнения.
    /// </summary>
    public enum VerticalAxisEvidence { Clear, Unknown, Blocked }

    public static class GwsRoutePlanner
    {
        const double Epsilon = 1e-7;
        public static VerticalAxisEvidence ClassifyVerticalAxis(bool geometryComplete,bool intersects,bool ownOpening,bool matchingLinkedOpening)
        {
            if(ownOpening)return VerticalAxisEvidence.Clear;
            if(intersects)return matchingLinkedOpening?VerticalAxisEvidence.Unknown:VerticalAxisEvidence.Blocked;
            return geometryComplete?VerticalAxisEvidence.Clear:VerticalAxisEvidence.Unknown;
        }

        public static bool LevelMatches(double linkedElevation,double activeElevation,double tolerance)
            =>Finite(linkedElevation)&&Finite(activeElevation)&&Finite(tolerance)&&tolerance>=0&&Math.Abs(linkedElevation-activeElevation)<=tolerance+Epsilon;
        // A probe that overlaps several lot identities is not evidence of access.
        public static string SingleLotKey(IEnumerable<string> keys)
        {
            string only=null;
            foreach(string key in keys)
            {
                if(string.IsNullOrEmpty(key))continue;
                if(only==null)only=key;
                else if(!string.Equals(only,key,StringComparison.OrdinalIgnoreCase))return null;
            }
            return only;
        }

        // All lengths are in millimetres. Prefer the next occupied AR story;
        // when unavailable, the current room extent can override an auxiliary host level.
        public static double SlabSearchUpper(double roomLevel,double hostUpper,double roomTop,
            IEnumerable<double> occupiedLevels,double connection,double searchHeight,double tolerance)
        {
            double next=double.PositiveInfinity;
            foreach(double level in occupiedLevels)
                if(Finite(level)&&level>roomLevel+1800&&level<next)next=level;
            double storyUpper=Finite(next)?next:Math.Max(hostUpper,roomTop);
            return Math.Min(storyUpper+tolerance,connection+searchHeight);
        }

        // A narrow occupied-level cap is a first pass, not a reason to omit
        // a real high room. Retry only up to the actual room extent and the
        // configured total search distance; a ray/solid hit is still required.
        public static double ExpandedSlabSearchUpper(double initial,double roomTop,double connection,double searchHeight,double tolerance)
            =>Math.Max(initial,Math.Min(roomTop+tolerance,connection+searchHeight));

        // Exactly one winning shaft per fixture. Ranking is used for
        // diagnostics only; admissible candidates have equal rank.
        public static List<T> BestPerFixture<T,TKey>(IEnumerable<T> candidates,Func<T,TKey> fixture,
            Func<T,int> rank,Func<T,double> length,Func<T,long> shaft)
            =>candidates.GroupBy(fixture).Select(g=>g.OrderBy(rank).ThenBy(length).ThenBy(shaft).First()).ToList();

        public static List<T> FarthestPerShaft<T>(IEnumerable<T> assigned,Func<T,long> shaft,Func<T,double> length,Func<T,long> fixture)
            =>assigned.GroupBy(shaft).Select(g=>g.OrderByDescending(length).ThenBy(fixture).First()).ToList();

        // One shaft belongs to exactly one lot on this story. Multiple geometrical
        // candidates need an explicit choice; never fan out or infer by order.
        public static string ResolveShaftLot(IEnumerable<string> candidates,string chosen)
        {
            var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(string key in candidates)if(!string.IsNullOrEmpty(key))keys.Add(key);
            if(keys.Count==1)foreach(string key in keys)return key;
            if(keys.Count>1&&!string.IsNullOrEmpty(chosen))
                foreach(string key in keys)
                    if(string.Equals(key,chosen,StringComparison.OrdinalIgnoreCase))return key;
            return null;
        }

        // All heights in mm above finished floor. The rise origin is independent
        // of the meter and of the optional accounting of the initial down-leg.
        public static bool TryShaftVerticalLengths(double connectionHeight,double routeHeight,
            bool enabled,double riseStartHeight,out double initialDrop,out double rise)
        {
            initialDrop=0;rise=0;
            if(!Finite(connectionHeight)||!Finite(routeHeight)||!Finite(riseStartHeight)||
                connectionHeight<0||riseStartHeight<0||routeHeight<=riseStartHeight)return false;
            if(enabled)
            {
                if(riseStartHeight>connectionHeight||routeHeight<=connectionHeight)return false;
                initialDrop=connectionHeight-riseStartHeight;
            }
            rise=routeHeight-riseStartHeight;
            return Finite(rise)&&Finite(initialDrop);
        }

        public static double SlabSearchStart(double connectionHeight,double riseStartHeight,bool enabled)
            => enabled?Math.Max(connectionHeight,riseStartHeight):riseStartHeight;

        public static double RouteLength(double initialDrop,double rise,double horizontal,double fixtureDrop)
            => initialDrop+rise+horizontal+fixtureDrop;

        public static double HorizontalBudget(double maxLength,double initialDrop,double rise,double fixtureDrop)
            =>maxLength-initialDrop-rise-fixtureDrop;

        public static bool TryInteriorProbe(double actual,double lower,double upper,double tolerance,out double inside)
        {
            inside=actual;
            if(!Finite(actual)||!Finite(lower)||!Finite(upper)||!Finite(tolerance)||tolerance<=0||
                upper<=lower||actual<lower-tolerance||actual>upper+tolerance)return false;
            double inset=Math.Min(tolerance/5,(upper-lower)/4);
            inside=Math.Max(lower+inset,Math.Min(upper-inset,actual));
            return inside>lower&&inside<upper;
        }

        public static bool SurfaceWithinBand(double surface,double lower,double upper,double tolerance)
            =>Finite(surface)&&Finite(lower)&&Finite(upper)&&Finite(tolerance)&&tolerance>=0&&surface>=lower-tolerance&&surface<=upper+tolerance;

        public static bool SlabIntersectsBand(double low,double high,double lower,double upper,double tolerance)
            =>Finite(low)&&Finite(high)&&low<=high&&high>lower+tolerance&&low<=upper+tolerance;

        public static double DiagnosticSearchLimit(double maximum,double radius)
            =>Math.Min(50000,Math.Max(maximum*2,radius));

        public static bool CanMarkTooLong(int fixtureCount,int provenTooLong,bool uncertainMembership)
            =>fixtureCount>0&&provenTooLong==fixtureCount&&!uncertainMembership;

        public static double Euclidean(RoutePoint a,RoutePoint b)
        {
            double x=b.X-a.X,y=b.Y-a.Y;return Math.Sqrt(x*x+y*y);
        }

        // Closed rectangle clipping, including diagonal corner touches.
        public static bool IntersectsRectangle(RoutePoint a,RoutePoint b,RouteRect r)
        {
            double lo=0,hi=1;
            return ClipAxis(a.X,b.X-a.X,r.MinX,r.MaxX,ref lo,ref hi)&&
                   ClipAxis(a.Y,b.Y-a.Y,r.MinY,r.MaxY,ref lo,ref hi);
        }

        static bool ClipAxis(double start,double delta,double min,double max,ref double lo,ref double hi)
        {
            if(Math.Abs(delta)<=Epsilon)return start>=min-Epsilon&&start<=max+Epsilon;
            double x=(min-start)/delta,y=(max-start)/delta;
            lo=Math.Max(lo,Math.Min(x,y));hi=Math.Min(hi,Math.Max(x,y));
            return lo<=hi+Epsilon;
        }

        static bool Visible(RoutePoint a,RoutePoint b,IList<RouteRect> rectangles)
        {
            foreach(var r in rectangles)
            {
                if(Math.Max(a.X,b.X)<r.MinX||Math.Min(a.X,b.X)>r.MaxX||
                   Math.Max(a.Y,b.Y)<r.MinY||Math.Min(a.Y,b.Y)>r.MaxY)continue;
                if(IntersectsRectangle(a,b,r))return false;
            }
            return true;
        }

        // Local endpoint transition: no collision with physical obstacles, except
        // departure from the selected source shaft itself. Never relax the
        // clearance along intermediate segments or an entire wall.
        static bool EndpointVisible(RoutePoint a,RoutePoint b,IList<RouteRect> raw,IList<RouteRect> expanded,
            int ownIndex,double clearance,bool fromStart,bool toGoal)
        {
            double length=Euclidean(a,b);
            for(int i=0;i<raw.Count;i++)
            {
                if(!IntersectsRectangle(a,b,expanded[i]))continue;
                bool ownExit=fromStart&&i==ownIndex&&IntersectsRectangle(a,a,raw[i])&&!IntersectsRectangle(b,b,raw[i]);
                if(!ownExit&&IntersectsRectangle(a,b,raw[i]))return false;
                if(ownExit)continue;
                double lo=0,hi=1;
                if(!ClipAxis(a.X,b.X-a.X,expanded[i].MinX,expanded[i].MaxX,ref lo,ref hi)||
                   !ClipAxis(a.Y,b.Y-a.Y,expanded[i].MinY,expanded[i].MaxY,ref lo,ref hi))continue;
                bool localStart=fromStart&&lo<=Epsilon;
                bool localGoal=toGoal&&hi>=1-Epsilon;
                if(!(localStart||localGoal)||length*(hi-lo)>2*clearance+1+Epsilon)return false;
            }
            return true;
        }

        public static bool IsShaftName(string family,string type,string name)
            =>new[]{family,type,name}.Any(x=>!string.IsNullOrEmpty(x)&&
                (x.IndexOf("шахт",StringComparison.OrdinalIgnoreCase)>=0||x.IndexOf("shaft",StringComparison.OrdinalIgnoreCase)>=0));

        // A linked AR shaft may model the architectural envelope of our shaft.
        // Match by real section overlap, never by a generic name or BBox alone.
        // Non-AR matches require nearly identical sections AND same family/type
        // (verified by the caller). Other selected host shafts are never waived.
        public static bool SameOpening(RouteFootprint own,RouteFootprint other,bool architectural)
        {
            if(own==null||other==null||own.Area<=Epsilon||other.Area<=Epsilon)return false;
            double intersection=own.OverlapArea(other);
            if(architectural)
                return intersection/own.Area>=0.80&&other.Contains(own.Center)&&
                    other.Area<=4*own.Area&&other.Bounds.MaxX-other.Bounds.MinX<=3*(own.Bounds.MaxX-own.Bounds.MinX)&&
                    other.Bounds.MaxY-other.Bounds.MinY<=3*(own.Bounds.MaxY-own.Bounds.MinY);
            return intersection/own.Area>=0.90&&intersection/other.Area>=0.90;
        }

        public static bool PointFree(RoutePoint p,IEnumerable<RouteObstacle> obstacles,bool start)
            =>!obstacles.Any(o=>o.Footprint.Contains(p)&&(!start||!o.OwnOpening));

        public static List<RoutePoint> EndpointOptions(RoutePoint preferred,IEnumerable<RoutePoint> alternatives,
            IList<RouteObstacle> obstacles,bool start,RouteFootprint restrictTo,double maxShift,int maxOptions=6)
        {
            bool Allowed(RoutePoint p)=>(restrictTo==null||restrictTo.Contains(p))&&PointFree(p,obstacles,start);
            if(Allowed(preferred))return new List<RoutePoint>{preferred};
            var result=new List<RoutePoint>();
            foreach(var p in alternatives.OrderBy(p=>Euclidean(preferred,p)))
            {
                if(Euclidean(preferred,p)>maxShift+Epsilon||!Allowed(p)||result.Any(x=>Euclidean(x,p)<20))continue;
                result.Add(p);
                if(result.Count>=maxOptions)break;
            }
            return result;
        }

        public static string BlockingAt(RoutePoint p,IEnumerable<RouteObstacle> obstacles,bool start)
            =>string.Join("; ",obstacles.Where(o=>o.Footprint.Contains(p)&&(!start||!o.OwnOpening))
                .Select(o=>o.Identity).Distinct().Take(8));

        // Nearest actual or estimated candidate for an unresolved fixture.
        // A built long path must not outrank a nearer blocked shaft.
        public static List<T> NearestDiagnostics<T,TKey>(IEnumerable<T> candidates,Func<T,TKey> fixture,
            Func<T,double> length,Func<T,int> rank,Func<T,long> shaft)
            =>candidates.GroupBy(fixture).Select(g=>g.OrderBy(length).ThenBy(rank).ThenBy(shaft).First()).ToList();

        // Entire endpoint-pair search uses detached, planar data only. Keep the
        // previous deterministic ordering, pruning and endpoint allowance.
        public static RoutePlan FindBestEndpointRoute(RoutePoint start,RoutePoint end,
            IList<RoutePoint> starts,IList<RoutePoint> ends,IList<RouteObstacle> obstacles,
            double clearanceMm,double limit,Func<bool> cancelRequested=null,int maxNodes=1000)
            =>FindBestEndpointRoute(start,end,starts,ends,obstacles,clearanceMm,limit,cancelRequested,maxNodes,null);

        internal static RoutePlan FindBestEndpointRoute(RoutePoint start,RoutePoint end,
            IList<RoutePoint> starts,IList<RoutePoint> ends,IList<RouteObstacle> obstacles,
            double clearanceMm,double limit,Func<bool> cancelRequested,int maxNodes,RouteExpansionMetrics metrics)
        {
            void Check(){if(cancelRequested!=null&&cancelRequested())throw new OperationCanceledException();}
            Check();
            if(starts.Count==0||ends.Count==0)return new RoutePlan{Error="Нет свободной точки в габарите "+
                (starts.Count==0?"шахты":"прибора")+"; физические препятствия указаны в отчёте."};
            RoutePlan best=null,last=null;
            var limitedBounds=new List<double>();
            var failures=new HashSet<string>(StringComparer.Ordinal);
            int tried=0;
            var pairs=(from a in starts from b in ends
                let extra=Euclidean(start,a)+Euclidean(end,b)
                let lowerBound=extra+Euclidean(a,b)
                orderby lowerBound select new{a,b,extra,lowerBound}).ToList();
            var expansionCache=pairs.Count>1&&clearanceMm>Epsilon?new RouteExpansionCache(clearanceMm,metrics):null;
            foreach(var pair in pairs)
            {
                Check();
                double cap=best==null?limit:Math.Min(limit,best.LengthMm);
                if(pair.lowerBound>cap+1e-6)continue;
                tried++;
                last=FindShortestFootprints(pair.a,pair.b,obstacles,clearanceMm,
                    Math.Max(0,cap-pair.extra),maxNodes,cancelRequested,expansionCache);
                if(!last.Success)
                {
                    if(last.SearchLimited)limitedBounds.Add(pair.lowerBound);
                    if(!string.IsNullOrEmpty(last.Error))failures.Add(last.Error);
                    continue;
                }
                last.EndpointAllowanceMm=pair.extra;
                last.LengthMm+=pair.extra;
                if(best==null||last.LengthMm<best.LengthMm-1e-6)best=last;
            }
            Check();
            var result=best??last??new RoutePlan{Error="Ни одна свободная пара точек не укладывается в диапазон поиска."};
            result.EndpointPairsTried=tried;
            result.EndpointPairsLimited=limitedBounds.Count;
            result.SearchLimited=limitedBounds.Count>0;
            result.ShortestWithinSearchProven=best!=null&&!limitedBounds.Any(bound=>bound<best.LengthMm-1e-6);
            if(best==null&&failures.Count>0)
                result.Error=string.Join(" | ",failures.OrderBy(x=>x,StringComparer.Ordinal).Take(5));
            return result;
        }

        public static RoutePlan FindShortestFootprints(RoutePoint start,RoutePoint goal,IList<RouteObstacle> source,
            double clearanceMm,double maxLengthMm,int maxNodes=1000,Func<bool> cancelRequested=null)
            =>FindShortestFootprints(start,goal,source,clearanceMm,maxLengthMm,maxNodes,cancelRequested,null);

        static RoutePlan FindShortestFootprints(RoutePoint start,RoutePoint goal,IList<RouteObstacle> source,
            double clearanceMm,double maxLengthMm,int maxNodes,Func<bool> cancelRequested,RouteExpansionCache expansionCache)
        {
            void Check(){if(cancelRequested!=null&&cancelRequested())throw new OperationCanceledException();}
            Check();
            IEnumerable<RouteObstacle> CheckedObstacles()
            {
                foreach(var obstacle in source){Check();yield return obstacle;}
            }
            var failure=new RoutePlan{Error="Свободный маршрут в заданном диапазоне не подтверждён."};
            if(!Finite(start.X)||!Finite(start.Y)||!Finite(goal.X)||!Finite(goal.Y)||!Finite(clearanceMm)||
                clearanceMm<0||!Finite(maxLengthMm)||maxLengthMm<0||maxNodes<2)
            {failure.Error="Некорректные параметры поиска маршрута.";return failure;}
            if(!PointFree(start,CheckedObstacles(),true)||!PointFree(goal,CheckedObstacles(),false))
            {
                failure.Error="Физическая коллизия начала: "+BlockingAt(start,CheckedObstacles(),true)+"; конца: "+BlockingAt(goal,CheckedObstacles(),false);
                return failure;
            }
            double direct=Euclidean(start,goal);
            if(direct>maxLengthMm+Epsilon){failure.Error="Прямая длина превышает диапазон поиска.";return failure;}
            double pad=Math.Sqrt(Math.Max(0,maxLengthMm*maxLengthMm-direct*direct))/2;
            var bounds=new RouteRect(Math.Min(start.X,goal.X)-pad,Math.Min(start.Y,goal.Y)-pad,
                Math.Max(start.X,goal.X)+pad,Math.Max(start.Y,goal.Y)+pad);
            var active=new List<RouteObstacle>();var expanded=new List<RouteFootprint>();
            foreach(var o in CheckedObstacles())
            {
                var p=expansionCache!=null?expansionCache.Get(o.Footprint):o.Footprint.Expand(clearanceMm);var b=p.Bounds;
                if(b.MaxX<bounds.MinX||b.MinX>bounds.MaxX||b.MaxY<bounds.MinY||b.MinY>bounds.MaxY)continue;
                active.Add(o);expanded.Add(p);
            }
            bool adjusted=expanded.Any(p=>{Check();return p.Contains(start)||p.Contains(goal);});
            bool VisibleInterior(RoutePoint p)=>!expanded.Any(o=>{Check();return o.Contains(p);});
            bool CanSee(RoutePoint a,RoutePoint b,bool fromStart,bool toGoal)
            {
                double length=Euclidean(a,b);
                for(int i=0;i<active.Count;i++)
                {
                    if((i&31)==0)Check();
                    var raw=active[i].Footprint;var halo=expanded[i];
                    if(!halo.Clip(a,b,out double lo,out double hi))continue;
                    // Every own opening must actually contain the initial
                    // point. It may be exited only on the first straight edge.
                    bool ownExit=fromStart&&active[i].OwnOpening&&raw.Contains(a)&&!raw.Contains(b);
                    if(ownExit)continue;
                    if(raw.Clip(a,b,out _,out _))return false;
                    if(!(fromStart&&lo<=Epsilon||toGoal&&hi>=1-Epsilon)||
                        length*(hi-lo)>2*clearanceMm+1+Epsilon)return false;
                }
                return true;
            }
            if(CanSee(start,goal,true,true))
                return new RoutePlan{Success=true,LengthMm=direct,EndpointTransitions=adjusted,Points=direct<=Epsilon?
                    new List<RoutePoint>{start}:new List<RoutePoint>{start,goal}};
            var nodes=new List<RoutePoint>{start,goal};
            foreach(var polygon in expanded)
            {
                Check();
                var outer=polygon.Expand(1);
                var candidates=outer.Points.ToList();
                foreach(var endpoint in new[]{start,goal})
                {
                    if(!polygon.Contains(endpoint))continue;
                    for(int i=0;i<outer.Points.Count;i++)
                    {
                        if((i&31)==0)Check();
                        var a=outer.Points[i];var b=outer.Points[(i+1)%outer.Points.Count];
                        double dx=b.X-a.X,dy=b.Y-a.Y,den=dx*dx+dy*dy;
                        if(den<=Epsilon)continue;
                        double t=Math.Max(0,Math.Min(1,((endpoint.X-a.X)*dx+(endpoint.Y-a.Y)*dy)/den));
                        candidates.Add(new RoutePoint(a.X+t*dx,a.Y+t*dy));
                    }
                }
                foreach(var p in candidates)
                {
                    Check();
                    if(Euclidean(start,p)+Euclidean(p,goal)>maxLengthMm+Epsilon||!VisibleInterior(p)||
                        nodes.Any(n=>Euclidean(n,p)<0.001))continue;
                    if(nodes.Count>=maxNodes){failure.Error="Слишком много углов препятствий для ограниченного поиска.";failure.SearchLimited=true;return failure;}
                    nodes.Add(p);
                }
            }
            var distance=new double[nodes.Count];var previous=new int[nodes.Count];var closed=new bool[nodes.Count];
            for(int i=0;i<nodes.Count;i++){distance[i]=double.PositiveInfinity;previous[i]=-1;}
            distance[0]=0;var open=new MinHeap();open.Push(0,direct);int visited=0;
            while(open.Count>0)
            {
                Check();
                int current=open.Pop().Id;
                if(closed[current])continue;
                closed[current]=true;visited++;
                if(current==1)
                {
                    var path=new List<RoutePoint>();
                    for(int i=1;i>=0;i=previous[i])path.Add(nodes[i]);
                    path.Reverse();
                    return new RoutePlan{Success=true,LengthMm=distance[1],Points=path,VisitedNodes=visited,EndpointTransitions=adjusted};
                }
                for(int j=1;j<nodes.Count;j++)
                {
                    if((j&31)==0)Check();
                    if(closed[j]||j==current)continue;
                    double next=distance[current]+Euclidean(nodes[current],nodes[j]);
                    if(next>=distance[j]-Epsilon||next+Euclidean(nodes[j],goal)>maxLengthMm+Epsilon||
                        !CanSee(nodes[current],nodes[j],current==0,j==1))continue;
                    distance[j]=next;previous[j]=current;open.Push(j,next+Euclidean(nodes[j],goal));
                }
            }
            failure.VisitedNodes=visited;return failure;
        }

        // Shortest available polyline on a visibility graph around expanded
        // obstacle corners; straight segments in any direction, no grid turns.
        // An exhausted resource limit is not evidence that no route exists.
        public static RoutePlan FindShortest(RoutePoint start,RoutePoint goal,IList<RouteRect> source,
            double clearanceMm,double maxLengthMm,int maxNodes=800,Func<bool> cancelRequested=null)
            =>FindShortestCore(start,goal,source,clearanceMm,maxLengthMm,maxNodes,cancelRequested,false,null);

        public static RoutePlan FindShortestWithEndpoints(RoutePoint start,RoutePoint goal,IList<RouteRect> source,
            RouteRect? ownShaft,double clearanceMm,double maxLengthMm,int maxNodes=800,Func<bool> cancelRequested=null)
            =>FindShortestCore(start,goal,source,clearanceMm,maxLengthMm,maxNodes,cancelRequested,true,ownShaft);

        static RoutePlan FindShortestCore(RoutePoint start,RoutePoint goal,IList<RouteRect> source,
            double clearanceMm,double maxLengthMm,int maxNodes,Func<bool> cancelRequested,bool endpoints,RouteRect? ownShaft)
        {
            var failure=new RoutePlan{Error="Свободный маршрут в заданном диапазоне не подтверждён."};
            if(!Finite(start.X)||!Finite(start.Y)||!Finite(goal.X)||!Finite(goal.Y)||
                !Finite(clearanceMm)||clearanceMm<0||!Finite(maxLengthMm)||maxLengthMm<0||maxNodes<2)
            {failure.Error="Некорректные параметры поиска маршрута.";return failure;}
            double direct=Euclidean(start,goal);
            if(direct>maxLengthMm+Epsilon){failure.Error="Прямая длина превышает диапазон поиска.";return failure;}
            // Every feasible path lies in the budget ellipse and hence this box.
            double ellipsePad=Math.Sqrt(Math.Max(0,maxLengthMm*maxLengthMm-direct*direct))/2;
            var bounds=new RouteRect(Math.Min(start.X,goal.X)-ellipsePad,Math.Min(start.Y,goal.Y)-ellipsePad,
                Math.Max(start.X,goal.X)+ellipsePad,Math.Max(start.Y,goal.Y)+ellipsePad);
            var obstacles=new List<RouteRect>();
            var physical=new List<RouteRect>();
            var input=source==null?new List<RouteRect>():source.ToList();
            int ownIndex=-1;
            if(ownShaft.HasValue)input.Add(ownShaft.Value);
            for(int index=0;index<input.Count;index++)
            {
                var raw=input[index];
                var rect=raw.Inflate(clearanceMm);
                if(!Finite(rect.MinX)||!Finite(rect.MinY)||!Finite(rect.MaxX)||!Finite(rect.MaxY))
                {failure.Error="Некорректная геометрия препятствия.";return failure;}
                if(rect.MaxX<bounds.MinX||rect.MinX>bounds.MaxX||rect.MaxY<bounds.MinY||rect.MinY>bounds.MaxY)continue;
                if(ownShaft.HasValue&&index==input.Count-1)ownIndex=obstacles.Count;
                obstacles.Add(rect);physical.Add(raw);
            }
            bool adjusted=endpoints&&(!Visible(start,start,obstacles)||!Visible(goal,goal,obstacles));
            bool CanSee(RoutePoint a,RoutePoint b,bool fromStart,bool toGoal)
                =>adjusted&&(fromStart||toGoal)?EndpointVisible(a,b,physical,obstacles,ownIndex,clearanceMm,fromStart,toGoal):Visible(a,b,obstacles);
            if((!endpoints&&(!Visible(start,start,obstacles)||!Visible(goal,goal,obstacles)))||
                (endpoints&&(physical.Where((r,i)=>i!=ownIndex).Any(r=>IntersectsRectangle(start,start,r))||
                    physical.Any(r=>IntersectsRectangle(goal,goal,r)))))
            {failure.Error="Начальная или конечная точка внутри препятствия либо его зазора.";return failure;}
            if(CanSee(start,goal,true,true))
                return new RoutePlan{Success=true,LengthMm=direct,EndpointTransitions=adjusted,Points=direct<=Epsilon?
                    new List<RoutePoint>{start}:new List<RoutePoint>{start,goal}};
            var nodes=new List<RoutePoint>{start,goal};
            // 1 mm outward safety offset avoids numerical contact with a closed rectangle.
            foreach(var rect in obstacles)
            {
                if(cancelRequested!=null&&cancelRequested())throw new OperationCanceledException();
                var corners=(from x in new[]{rect.MinX-1,rect.MaxX+1}
                             from y in new[]{rect.MinY-1,rect.MaxY+1} select new RoutePoint(x,y)).ToList();
                if(adjusted)
                    foreach(var endpoint in new[]{start,goal})
                    {
                        if(!IntersectsRectangle(endpoint,endpoint,rect))continue;
                        double x=Math.Max(rect.MinX,Math.Min(rect.MaxX,endpoint.X));
                        double y=Math.Max(rect.MinY,Math.Min(rect.MaxY,endpoint.Y));
                        corners.AddRange(new[]{new RoutePoint(rect.MinX-1,y),new RoutePoint(rect.MaxX+1,y),
                            new RoutePoint(x,rect.MinY-1),new RoutePoint(x,rect.MaxY+1)});
                    }
                foreach(var point in corners)
                {
                    if(Euclidean(start,point)+Euclidean(point,goal)>maxLengthMm+Epsilon||
                        !Visible(point,point,obstacles))continue;
                    if(nodes.Count>=maxNodes){failure.Error="Слишком много углов препятствий для ограниченного поиска.";return failure;}
                    nodes.Add(point);
                }
            }
            var distance=new double[nodes.Count];var previous=new int[nodes.Count];var closed=new bool[nodes.Count];
            for(int i=0;i<nodes.Count;i++){distance[i]=double.PositiveInfinity;previous[i]=-1;}
            distance[0]=0;var open=new MinHeap();open.Push(0,direct);
            int visited=0;
            while(open.Count>0)
            {
                if(cancelRequested!=null&&cancelRequested())throw new OperationCanceledException();
                int current=open.Pop().Id;
                if(closed[current])continue;
                closed[current]=true;visited++;
                if(current==1)
                {
                    var path=new List<RoutePoint>();
                    for(int i=1;i>=0;i=previous[i])path.Add(nodes[i]);
                    path.Reverse();
                    return new RoutePlan{Success=true,LengthMm=distance[1],Points=path,VisitedNodes=visited,EndpointTransitions=adjusted};
                }
                for(int j=1;j<nodes.Count;j++)
                {
                    if(closed[j]||j==current)continue;
                    double next=distance[current]+Euclidean(nodes[current],nodes[j]);
                    if(next>=distance[j]-Epsilon||next+Euclidean(nodes[j],goal)>maxLengthMm+Epsilon)continue;
                    if(!CanSee(nodes[current],nodes[j],current==0,j==1))continue;
                    distance[j]=next;previous[j]=current;open.Push(j,next+Euclidean(nodes[j],goal));
                }
            }
            failure.VisitedNodes=visited;return failure;
        }

        // The shaft interior has priority over adjacent rooms. A unique
        // interior result is never widened into a multi-lot radius search.
        public static string PreferredShaftLot(IEnumerable<string> centerKeys,IEnumerable<string> interiorKeys)
            =>SingleLotKey(centerKeys)??SingleLotKey(interiorKeys);

        public static RoutePlan Find(RoutePoint start, RoutePoint goal, IList<RouteRect> sourceObstacles,
                                     double clearanceMm, double gridStepMm, double maxLengthMm,
                                     int maxCells = 250000)
        {
            var failed = new RoutePlan { Success = false };
            if (!Finite(start.X) || !Finite(start.Y) || !Finite(goal.X) || !Finite(goal.Y) ||
                !Finite(clearanceMm) || !Finite(gridStepMm) || !Finite(maxLengthMm) ||
                clearanceMm < 0 || gridStepMm < 25 || maxLengthMm <= 0)
            {
                failed.Error = "Некорректные параметры поиска маршрута.";
                return failed;
            }

            double direct = Math.Abs(goal.X - start.X) + Math.Abs(goal.Y - start.Y);
            if (direct > maxLengthMm + Epsilon)
            {
                failed.Error = "Горизонтальный маршрут заведомо длиннее допустимого остатка.";
                return failed;
            }

            var obstacles = new List<RouteRect>();
            if (sourceObstacles != null)
            {
                for (int i = 0; i < sourceObstacles.Count; i++)
                {
                    RouteRect r = sourceObstacles[i].Inflate(clearanceMm);
                    if (Finite(r.MinX) && Finite(r.MinY) && Finite(r.MaxX) && Finite(r.MaxY))
                        obstacles.Add(r);
                }
            }

            double dx = goal.X - start.X, dy = goal.Y - start.Y;
            // A path within the orthogonal length budget cannot excursion beyond
            // the endpoint rectangle by more than half the unused length.
            double excursion=Math.Max(0,(maxLengthMm-direct)/2);
            int minX = (int)Math.Floor((Math.Min(0, dx) - excursion) / gridStepMm) - 1;
            int maxX = (int)Math.Ceiling((Math.Max(0, dx) + excursion) / gridStepMm) + 1;
            int minY = (int)Math.Floor((Math.Min(0, dy) - excursion) / gridStepMm) - 1;
            int maxY = (int)Math.Ceiling((Math.Max(0, dy) + excursion) / gridStepMm) + 1;
            int width = maxX - minX + 1, height = maxY - minY + 1;
            long cellsLong = (long)width * height;
            if (width <= 0 || height <= 0 || cellsLong > maxCells)
            {
                failed.Error = "Область поиска слишком велика. Увеличьте шаг сетки.";
                return failed;
            }

            int cells = (int)cellsLong;
            int startX = -minX, startY = -minY;
            int startId = startY * width + startX;
            var blockedNodes = new bool[cells];
            var blockedH = new bool[height * Math.Max(0, width - 1)];
            var blockedV = new bool[Math.Max(0, height - 1) * width];
            BuildOccupancy(obstacles, start, gridStepMm, minX, minY, width, height,
                           blockedNodes, blockedH, blockedV);
            blockedNodes[startId] = false;

            var goalSuffix = new Dictionary<int, List<RoutePoint>>();
            int gx = (int)Math.Round(dx / gridStepMm, MidpointRounding.AwayFromZero);
            int gy = (int)Math.Round(dy / gridStepMm, MidpointRounding.AwayFromZero);
            for (int iy = gy - 1; iy <= gy + 1; iy++)
            for (int ix = gx - 1; ix <= gx + 1; ix++)
            {
                int lx = ix - minX, ly = iy - minY;
                if (lx < 0 || ly < 0 || lx >= width || ly >= height) continue;
                int id = ly * width + lx;
                if (blockedNodes[id]) continue;
                RoutePoint p = GridPoint(start, ix, iy, gridStepMm);
                List<RoutePoint> suffix = MakeConnector(p, goal, obstacles);
                if (suffix == null) continue;
                if (!goalSuffix.ContainsKey(id)) goalSuffix.Add(id, suffix);
            }
            if (goalSuffix.Count == 0)
            {
                failed.Error = "Не удалось безопасно подключить маршрут к сантехническому прибору.";
                return failed;
            }

            var g = new double[cells];
            var parent = new int[cells];
            var closed = new bool[cells];
            for (int i = 0; i < cells; i++) { g[i] = double.PositiveInfinity; parent[i] = -1; }
            g[startId] = 0;
            var heap = new MinHeap();
            heap.Push(startId, Heuristic(start, goal));
            double best = double.PositiveInfinity;
            int bestId = -1;
            int visited = 0;
            int[] nx = { 1, -1, 0, 0 };
            int[] ny = { 0, 0, 1, -1 };

            while (heap.Count > 0)
            {
                HeapItem current = heap.Pop();
                int id = current.Id;
                if (closed[id]) continue;
                closed[id] = true;
                visited++;

                int lx = id % width, ly = id / width;
                int ix = lx + minX, iy = ly + minY;
                RoutePoint here = GridPoint(start, ix, iy, gridStepMm);
                double h = Heuristic(here, goal);
                if (g[id] + h >= best - Epsilon) break;
                if (g[id] + h > maxLengthMm + Epsilon) continue;

                if (goalSuffix.TryGetValue(id, out List<RoutePoint> suffix))
                {
                    double total = g[id] + PolylineLength(here, suffix);
                    if (total < best && total <= maxLengthMm + Epsilon)
                    {
                        best = total;
                        bestId = id;
                    }
                }

                for (int k = 0; k < 4; k++)
                {
                    int tx = lx + nx[k], ty = ly + ny[k];
                    if (tx < 0 || ty < 0 || tx >= width || ty >= height) continue;
                    int next = ty * width + tx;
                    if (closed[next] || blockedNodes[next]) continue;
                    if (EdgeBlocked(k, lx, ly, width, blockedH, blockedV)) continue;
                    double ng = g[id] + gridStepMm;
                    if (ng + Heuristic(GridPoint(start, tx + minX, ty + minY, gridStepMm), goal) > maxLengthMm + Epsilon)
                        continue;
                    if (ng + Epsilon >= g[next]) continue;
                    g[next] = ng;
                    parent[next] = id;
                    heap.Push(next, ng + Heuristic(GridPoint(start, tx + minX, ty + minY, gridStepMm), goal));
                }
            }

            failed.VisitedNodes = visited;
            failed.GridStepMm = gridStepMm;
            if (bestId < 0)
            {
                failed.Error = "Свободный маршрут в пределах допустимой длины не найден.";
                return failed;
            }

            var reversed = new List<RoutePoint>();
            int cursor = bestId;
            while (cursor >= 0)
            {
                int lx = cursor % width, ly = cursor / width;
                reversed.Add(GridPoint(start, lx + minX, ly + minY, gridStepMm));
                if (cursor == startId) break;
                cursor = parent[cursor];
            }
            if (reversed.Count == 0 || Distance(reversed[reversed.Count - 1], start) > Epsilon)
            {
                failed.Error = "Не удалось восстановить найденный маршрут.";
                return failed;
            }
            reversed.Reverse();
            var points = new List<RoutePoint>();
            points.Add(start);
            for (int i = 1; i < reversed.Count; i++) points.Add(reversed[i]);
            foreach (RoutePoint p in goalSuffix[bestId]) points.Add(p);
            Simplify(points);

            double actual = PolylineLength(points);
            if (actual > maxLengthMm + Epsilon)
            {
                failed.Error = "Восстановленный маршрут превысил допустимую длину.";
                return failed;
            }

            return new RoutePlan
            {
                Success = true,
                LengthMm = actual,
                Points = points,
                GridStepMm = gridStepMm,
                VisitedNodes = visited
            };
        }

        static void BuildOccupancy(IList<RouteRect> obstacles, RoutePoint origin, double step,
                                   int minX, int minY, int width, int height,
                                   bool[] nodes, bool[] horizontal, bool[] vertical)
        {
            foreach (RouteRect r in obstacles)
            {
                int x0 = Clamp((int)Math.Ceiling((r.MinX - origin.X) / step - Epsilon) - minX, 0, width - 1);
                int x1 = Clamp((int)Math.Floor((r.MaxX - origin.X) / step + Epsilon) - minX, 0, width - 1);
                int y0 = Clamp((int)Math.Ceiling((r.MinY - origin.Y) / step - Epsilon) - minY, 0, height - 1);
                int y1 = Clamp((int)Math.Floor((r.MaxY - origin.Y) / step + Epsilon) - minY, 0, height - 1);
                if (r.MaxX < origin.X + minX * step || r.MinX > origin.X + (minX + width - 1) * step ||
                    r.MaxY < origin.Y + minY * step || r.MinY > origin.Y + (minY + height - 1) * step)
                    continue;

                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        RoutePoint p=GridPoint(origin,x+minX,y+minY,step);
                        if(p.X>=r.MinX-Epsilon&&p.X<=r.MaxX+Epsilon&&p.Y>=r.MinY-Epsilon&&p.Y<=r.MaxY+Epsilon)
                            nodes[y * width + x] = true;
                    }

                int hy0 = Clamp((int)Math.Ceiling((r.MinY - origin.Y) / step - Epsilon) - minY, 0, height - 1);
                int hy1 = Clamp((int)Math.Floor((r.MaxY - origin.Y) / step + Epsilon) - minY, 0, height - 1);
                int hx0 = Clamp((int)Math.Floor((r.MinX - origin.X) / step) - minX - 1, 0, width - 2);
                int hx1 = Clamp((int)Math.Ceiling((r.MaxX - origin.X) / step) - minX, 0, width - 2);
                for (int y = hy0; y <= hy1; y++)
                    for (int x = hx0; x <= hx1; x++)
                    {
                        double yy = origin.Y + (y + minY) * step;
                        double x1p = origin.X + (x + minX) * step;
                        double x2p = x1p + step;
                        if (yy >= r.MinY - Epsilon && yy <= r.MaxY + Epsilon &&
                            x1p <= r.MaxX + Epsilon && x2p >= r.MinX - Epsilon)
                            horizontal[y * (width - 1) + x] = true;
                    }

                int vx0 = Clamp((int)Math.Ceiling((r.MinX - origin.X) / step - Epsilon) - minX, 0, width - 1);
                int vx1 = Clamp((int)Math.Floor((r.MaxX - origin.X) / step + Epsilon) - minX, 0, width - 1);
                int vy0 = Clamp((int)Math.Floor((r.MinY - origin.Y) / step) - minY - 1, 0, height - 2);
                int vy1 = Clamp((int)Math.Ceiling((r.MaxY - origin.Y) / step) - minY, 0, height - 2);
                for (int y = vy0; y <= vy1; y++)
                    for (int x = vx0; x <= vx1; x++)
                    {
                        double xx = origin.X + (x + minX) * step;
                        double y1p = origin.Y + (y + minY) * step;
                        double y2p = y1p + step;
                        if (xx >= r.MinX - Epsilon && xx <= r.MaxX + Epsilon &&
                            y1p <= r.MaxY + Epsilon && y2p >= r.MinY - Epsilon)
                            vertical[y * width + x] = true;
                    }
            }
        }

        static bool EdgeBlocked(int direction, int x, int y, int width, bool[] horizontal, bool[] vertical)
        {
            if (direction == 0) return horizontal[y * (width - 1) + x];
            if (direction == 1) return horizontal[y * (width - 1) + x - 1];
            if (direction == 2) return vertical[y * width + x];
            return vertical[(y - 1) * width + x];
        }

        static List<RoutePoint> MakeConnector(RoutePoint from, RoutePoint goal, IList<RouteRect> obstacles)
        {
            if (Math.Abs(from.X - goal.X) <= Epsilon || Math.Abs(from.Y - goal.Y) <= Epsilon)
            {
                if (!SegmentBlocked(from, goal, obstacles)) return new List<RoutePoint> { goal };
                return null;
            }
            var elbowA = new RoutePoint(goal.X, from.Y);
            if (!SegmentBlocked(from, elbowA, obstacles) && !SegmentBlocked(elbowA, goal, obstacles))
                return new List<RoutePoint> { elbowA, goal };
            var elbowB = new RoutePoint(from.X, goal.Y);
            if (!SegmentBlocked(from, elbowB, obstacles) && !SegmentBlocked(elbowB, goal, obstacles))
                return new List<RoutePoint> { elbowB, goal };
            return null;
        }

        static bool SegmentBlocked(RoutePoint a, RoutePoint b, IList<RouteRect> obstacles)
        {
            if (Math.Abs(a.X - b.X) > Epsilon && Math.Abs(a.Y - b.Y) > Epsilon)
                return true; // маршрут строго ортогональный
            foreach (RouteRect r in obstacles)
            {
                if (Math.Abs(a.Y - b.Y) <= Epsilon)
                {
                    if (a.Y >= r.MinY - Epsilon && a.Y <= r.MaxY + Epsilon &&
                        Math.Max(Math.Min(a.X, b.X), r.MinX) <= Math.Min(Math.Max(a.X, b.X), r.MaxX) + Epsilon)
                        return true;
                }
                else if (a.X >= r.MinX - Epsilon && a.X <= r.MaxX + Epsilon &&
                         Math.Max(Math.Min(a.Y, b.Y), r.MinY) <= Math.Min(Math.Max(a.Y, b.Y), r.MaxY) + Epsilon)
                    return true;
            }
            return false;
        }

        static RoutePoint GridPoint(RoutePoint origin, int ix, int iy, double step)
            => new RoutePoint(origin.X + ix * step, origin.Y + iy * step);

        static double Heuristic(RoutePoint a, RoutePoint b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);
        static double Distance(RoutePoint a, RoutePoint b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

        static double PolylineLength(RoutePoint from, IList<RoutePoint> suffix)
        {
            double length = 0;
            RoutePoint p = from;
            foreach (RoutePoint q in suffix) { length += Distance(p, q); p = q; }
            return length;
        }

        static double PolylineLength(IList<RoutePoint> points)
        {
            double length = 0;
            for (int i = 1; i < points.Count; i++) length += Distance(points[i - 1], points[i]);
            return length;
        }

        static void Simplify(List<RoutePoint> points)
        {
            for (int i = points.Count - 2; i > 0; i--)
            {
                RoutePoint a = points[i - 1], b = points[i], c = points[i + 1];
                if ((Math.Abs(a.X - b.X) <= Epsilon && Math.Abs(b.X - c.X) <= Epsilon) ||
                    (Math.Abs(a.Y - b.Y) <= Epsilon && Math.Abs(b.Y - c.Y) <= Epsilon))
                    points.RemoveAt(i);
            }
            for (int i = points.Count - 1; i > 0; i--)
                if (Distance(points[i - 1], points[i]) <= Epsilon) points.RemoveAt(i);
        }

        static int Clamp(int value, int min, int max)
        {
            if (max < min) return min;
            return value < min ? min : value > max ? max : value;
        }

        static bool Finite(double x) => !double.IsNaN(x) && !double.IsInfinity(x);

        struct HeapItem
        {
            public int Id;
            public double Priority;
            public HeapItem(int id, double priority) { Id = id; Priority = priority; }
        }

        sealed class MinHeap
        {
            readonly List<HeapItem> items = new List<HeapItem>();
            public int Count => items.Count;
            public void Push(int id, double priority)
            {
                var item = new HeapItem(id, priority);
                int i = items.Count;
                items.Add(item);
                while (i > 0)
                {
                    int p = (i - 1) / 2;
                    if (items[p].Priority <= priority) break;
                    items[i] = items[p];
                    i = p;
                }
                items[i] = item;
            }
            public HeapItem Pop()
            {
                HeapItem root = items[0];
                HeapItem last = items[items.Count - 1];
                items.RemoveAt(items.Count - 1);
                if (items.Count == 0) return root;
                int i = 0;
                while (true)
                {
                    int left = i * 2 + 1;
                    if (left >= items.Count) break;
                    int right = left + 1;
                    int child = right < items.Count && items[right].Priority < items[left].Priority ? right : left;
                    if (items[child].Priority >= last.Priority) break;
                    items[i] = items[child];
                    i = child;
                }
                items[i] = last;
                return root;
            }
        }
    }
}
