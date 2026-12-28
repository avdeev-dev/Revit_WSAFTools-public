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

    public sealed class RoutePlan
    {
        public bool Success;
        public double LengthMm;
        public List<RoutePoint> Points = new List<RoutePoint>();
        public string Error;
        public double GridStepMm;
        public int VisitedNodes;
        public bool EndpointTransitions;
    }

    /// <summary>
    /// Поиск кратчайшей ломаной по графу видимости; прежний сеточный алгоритм сохранён для сравнения.
    /// </summary>
    public static class GwsRoutePlanner
    {
        const double Epsilon = 1e-7;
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
