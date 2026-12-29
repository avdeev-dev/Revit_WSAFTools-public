using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using VKiPT.Utilities;

namespace VKiPT.Utilities.GwsLength
{
    internal sealed class GwsModelSource
    {
        public string Key;
        public string DisplayName;
        public Document Doc;
        public RevitLinkInstance Instance;
        public Transform ToHost;

        public static List<GwsModelSource> Collect(Document host)
        {
            var result = new List<GwsModelSource>();
            foreach (Element element in new FilteredElementCollector(host).OfClass(typeof(RevitLinkInstance)))
            {
                var instance = element as RevitLinkInstance;
                if (instance == null) continue;
                Document linked = null;
                try { linked = instance.GetLinkDocument(); } catch { }
                if (linked == null) continue;
                result.Add(new GwsModelSource
                {
                    Key = linked.Title + "#" + instance.UniqueId,
                    DisplayName = instance.Name,
                    Doc = linked,
                    Instance = instance,
                    ToHost = instance.GetTotalTransform()
                });
            }
            return result.OrderBy(x => x.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        // A linked document can be placed more than once. Keep the instance
        // path and compose transforms, rather than deduplicating by document.
        public static IEnumerable<GwsModelSource> CollectShaftSources(Document host)
        {
            yield return new GwsModelSource{Key="host",DisplayName=host.Title,Doc=host,ToHost=Transform.Identity};
            foreach(var root in Collect(host))
                foreach(var source in ShaftTree(root,new HashSet<Document>{host}))
                    yield return source;
        }

        static IEnumerable<GwsModelSource> ShaftTree(GwsModelSource source,HashSet<Document> ancestors)
        {
            if(!ancestors.Add(source.Doc))yield break;
            yield return source;
            foreach(var child in Collect(source.Doc))
            {
                child.Key=source.Key+"/"+child.Key;
                child.DisplayName=source.DisplayName+" / "+child.DisplayName;
                child.ToHost=source.ToHost.Multiply(child.ToHost);
                foreach(var nested in ShaftTree(child,ancestors))yield return nested;
            }
            ancestors.Remove(source.Doc);
        }
    }

    // Host elevations, not link LevelId or view range (which can include adjacent stories).
    internal sealed class GwsFloorScope
    {
        public readonly double Elevation, Upper, FloorTolerance;
        public readonly string Name;
        static double Mm(double n)=>UnitUtils.ConvertToInternalUnits(n,UnitTypeId.Millimeters);
        static double ToMm(double n)=>UnitUtils.ConvertFromInternalUnits(n,UnitTypeId.Millimeters);
        public GwsFloorScope(Document doc,ViewPlan view)
        {
            Elevation=view.GenLevel.ProjectElevation;
            Name=view.GenLevel.Name;
            FloorTolerance=Mm(600);
            // Skip auxiliary levels close to the floor; keep upper bound conservative.
            var levels=new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
                .Select(l=>l.ProjectElevation).Where(z=>z>Elevation+Mm(1800)).OrderBy(z=>z).ToList();
            Upper=levels.Count>0?levels[0]:Elevation+Mm(6000);
        }
        public bool LevelMatches(GwsModelSource source,Level level)
        {
            return level!=null&&GwsRoutePlanner.LevelMatches(ToMm(source.ToHost.OfPoint(new XYZ(0,0,level.ProjectElevation)).Z),ToMm(Elevation),ToMm(FloorTolerance));
        }
        public bool ContainsPoint(XYZ point)=>point!=null&&point.Z>=Elevation-FloorTolerance&&point.Z<Upper-Mm(50);
        public bool Intersects(Box bounds)=>bounds.MaxZ>=Elevation-FloorTolerance&&bounds.MinZ<=Upper+FloorTolerance;
        public bool NearFloor(Box bounds)=>bounds.MaxZ>=Elevation-FloorTolerance&&bounds.MinZ<=Elevation+FloorTolerance;
    }

    internal sealed class GwsRoomRecord
    {
        public Room Room;
        public GwsModelSource Source;
        public Transform ToLocal;
        public Box Bounds;
        public double Area, LevelZ;
        public string LotName;
        public string LotNumber;
        public string LotKey;
    }

    internal sealed class GwsShaftLot
    {
        public GwsRoomRecord Room;
        public List<XYZ> Samples = new List<XYZ>();
    }

    internal sealed class GwsRoomIndex
    {
        readonly List<GwsRoomRecord> rooms = new List<GwsRoomRecord>();
        readonly List<GwsRoomRecord> upperRooms = new List<GwsRoomRecord>();
        readonly Dictionary<string,HashSet<double>> occupiedLevels = new Dictionary<string,HashSet<double>>(StringComparer.Ordinal);

        readonly Action checkpoint;
        public GwsRoomIndex(Action checkpoint){this.checkpoint=checkpoint;}

        public void AddSource(GwsModelSource source,GwsFloorScope scope)
        {
            if (source == null || source.Doc == null) return;
            Transform inverse = source.ToHost.Inverse;
            foreach (Element element in new FilteredElementCollector(source.Doc)
                .OfCategory(BuiltInCategory.OST_Rooms).WhereElementIsNotElementType())
            {
                checkpoint();
                var room = element as Room;
                if (room == null || room.Location == null || room.Area <= 0) continue;
                var level=source.Doc.GetElement(room.LevelId) as Level;
                if(level==null)continue;
                double levelZ=source.ToHost.OfPoint(new XYZ(0,0,level.ProjectElevation)).Z;
                bool current=scope.LevelMatches(source,level);
                if(!current&&levelZ<=scope.Elevation+scope.FloorTolerance)continue;
                if(!occupiedLevels.TryGetValue(source.Key,out var levels))
                    occupiedLevels[source.Key]=levels=new HashSet<double>();
                levels.Add(levelZ);
                BoundingBoxXYZ bb = null;
                try { bb = room.get_BoundingBox(null); } catch { }
                if (bb == null) continue;
                var bounds=Box.FromBoundingBox(bb,source.ToHost);
                if(!current)
                {
                    upperRooms.Add(new GwsRoomRecord{Room=room,Source=source,ToLocal=inverse,LevelZ=levelZ,Bounds=bounds});
                    continue;
                }
                string lotName = ReadParameter(room, "SMNX_Имя лота");
                string lotNumber = ReadParameter(room, "SMNX_Номер лота");
                if (string.IsNullOrWhiteSpace(lotName) || string.IsNullOrWhiteSpace(lotNumber)) continue;
                lotName = Normalize(lotName);
                lotNumber = Normalize(lotNumber);
                rooms.Add(new GwsRoomRecord
                {
                    Room = room,
                    Source = source,
                    ToLocal = inverse,
                    Bounds = bounds,
                    Area = room.Area,
                    LevelZ = levelZ,
                    LotName = lotName,
                    LotNumber = lotNumber,
                    LotKey = source.Key + "\u001f" + room.LevelId.Value + "\u001f" + lotName.ToUpperInvariant() + "\u001f" + lotNumber.ToUpperInvariant()
                });
            }
        }

        public List<GwsRoomRecord> FindAtXY(XYZ hostPoint,double probe,bool actualElevation=false)
        {
            var found=new List<GwsRoomRecord>();
            foreach(var record in rooms.Where(r=>r.Bounds.ContainsXY(hostPoint.X,hostPoint.Y)).OrderBy(r=>r.Area))
            {
                checkpoint();
                try
                {
                    // Room level in the linked instance, independent of family insertion Z.
                    double z=Math.Max(record.LevelZ+probe,record.Bounds.MinZ+probe);
                    if(actualElevation&&!GwsRoutePlanner.TryInteriorProbe(hostPoint.Z,record.Bounds.MinZ,record.Bounds.MaxZ,
                        UnitUtils.ConvertToInternalUnits(50,UnitTypeId.Millimeters),out z))continue;
                    if(z<=record.Bounds.MinZ||z>=record.Bounds.MaxZ)continue;
                    if(record.Room.IsPointInRoom(record.ToLocal.OfPoint(new XYZ(hostPoint.X,hostPoint.Y,z))))
                        found.Add(record);
                }
                catch { }
            }
            return found;
        }

        // Collect candidate lots only. A single assignment is resolved per shaft
        // and story before geometry or fixture analysis; overlapping probes are not evidence.
        public List<GwsShaftLot> FindShaftLots(Box box,XYZ point,double probe)
        {
            var lots=new Dictionary<string,GwsShaftLot>(StringComparer.OrdinalIgnoreCase);
            var center=new XYZ((box.MinX+box.MaxX)/2,(box.MinY+box.MaxY)/2,point.Z);
            var centerKeys=new List<string>();
            void Sample(XYZ p,bool isCenter)
            {
                var hits=FindAtXY(p,probe).Where(room=>
                {
                    double probeZ=Math.Max(room.LevelZ+probe,room.Bounds.MinZ+probe);
                    return probeZ>=box.MinZ-1e-6&&probeZ<=box.MaxZ+1e-6;
                }).ToList();
                string key=GwsRoutePlanner.SingleLotKey(hits.Select(x=>x.LotKey));
                foreach(var room in hits)
                {
                    if(isCenter)centerKeys.Add(room.LotKey);
                    if(!lots.ContainsKey(room.LotKey))lots[room.LotKey]=new GwsShaftLot{Room=room};
                }
                if(key!=null)lots[key].Samples.Add(p);
            }
            Sample(center,true);
            foreach(double x in new[]{0.1,0.3,0.5,0.7,0.9})
            foreach(double y in new[]{0.1,0.3,0.5,0.7,0.9})
                Sample(new XYZ(box.MinX+x*(box.MaxX-box.MinX),box.MinY+y*(box.MaxY-box.MinY),point.Z),false);
            string preferred=GwsRoutePlanner.PreferredShaftLot(centerKeys,lots.Keys);
            if(preferred!=null&&lots.TryGetValue(preferred,out var interior)&&interior.Samples.Count>0)
                return new List<GwsShaftLot>{interior};
            // A real internal overlap remains ambiguous. Only an empty shaft
            // footprint (unmodelled shaft void) uses nearest boundary probes.
            if(lots.Count==0)
            foreach(double radius in new[]{25d,50d,100d,250d})
            {
                double margin=UnitUtils.ConvertToInternalUnits(radius,UnitTypeId.Millimeters);
                double[] xs={box.MinX-margin,box.MinX,(box.MinX+box.MaxX)/2,box.MaxX,box.MaxX+margin};
                double[] ys={box.MinY-margin,box.MinY,(box.MinY+box.MaxY)/2,box.MaxY,box.MaxY+margin};
                foreach(double x in xs)foreach(double y in ys)
                    if(x<box.MinX||x>box.MaxX||y<box.MinY||y>box.MaxY)Sample(new XYZ(x,y,point.Z),false);
                if(lots.Count>0)break;
            }
            return lots.Values.OrderBy(x=>x.Room.LotKey,StringComparer.OrdinalIgnoreCase).ToList();
        }

        public IEnumerable<double> UpperLevels(GwsShaftLot lot,double probe)
        {
            // Prefer a real occupied story directly above this lot, not an
            // auxiliary host Level or an unrelated split level elsewhere.
            var local=new List<double>();
            foreach(var r in upperRooms.Where(x=>x.Source.Key==lot.Room.Source.Key&&x.LevelZ>lot.Room.LevelZ+UnitUtils.ConvertToInternalUnits(1800,UnitTypeId.Millimeters)))
            {
                foreach(var p in lot.Samples)
                {
                    checkpoint();
                    if(!r.Bounds.ContainsXY(p.X,p.Y))continue;
                    double z=Math.Max(r.LevelZ+probe,r.Bounds.MinZ+probe);
                    if(z>=r.Bounds.MaxZ)continue;
                    try{if(r.Room.IsPointInRoom(r.ToLocal.OfPoint(new XYZ(p.X,p.Y,z)))){local.Add(r.LevelZ);break;}}
                    catch{}
                }
            }
            if(local.Count>0)return local;
            return occupiedLevels.TryGetValue(lot.Room.Source.Key,out var levels)?(IEnumerable<double>)levels:new double[0];
        }

        public GwsRoomRecord FindElement(Element element,GwsModelSource source,XYZ point,double probe,out XYZ roomPoint,out string reason)
        {
            roomPoint=point;reason="";
            var direct=FindAtXY(point,probe,true).Where(r=>source==null||r.Source.Key==source.Key).ToList();
            if(direct.Select(x=>x.LotKey).Distinct(StringComparer.OrdinalIgnoreCase).Count()==1)return direct[0];
            if(direct.Count>0){reason="точка находится в нескольких лотах";return null;}
            // A fixture insertion point may lie on its host wall. Probe its
            // footprint with only a small boundary tolerance (not the shaft band).
            BoundingBoxXYZ bb=element.get_BoundingBox(null);
            var samples=new List<XYZ>();
            double margin=UnitUtils.ConvertToInternalUnits(50,UnitTypeId.Millimeters);
            if(bb!=null)
            {
                var box=Box.FromBoundingBox(bb,source==null?Transform.Identity:source.ToHost);
                double[] xs={box.MinX-margin,box.MinX,(box.MinX+box.MaxX)/2,box.MaxX,box.MaxX+margin};
                double[] ys={box.MinY-margin,box.MinY,(box.MinY+box.MaxY)/2,box.MaxY,box.MaxY+margin};
                foreach(double x in xs)foreach(double y in ys)samples.Add(new XYZ(x,y,point.Z));
            }
            else
                foreach(double x in new[]{-margin,0d,margin})foreach(double y in new[]{-margin,0d,margin})
                    samples.Add(new XYZ(point.X+x,point.Y+y,point.Z));
            var hits=samples.OrderBy(p=>p.DistanceTo(point))
                .SelectMany(p=>FindAtXY(p,probe,true).Where(r=>source==null||r.Source.Key==source.Key).Select(r=>Tuple.Create(r,p))).ToList();
            var keys=hits.Select(x=>x.Item1.LotKey).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if(keys.Count!=1){reason=keys.Count==0?"не найдено помещение лота на текущем уровне":"габарит примыкает к нескольким лотам";return null;}
            roomPoint=hits[0].Item2;
            return hits[0].Item1;
        }

        static string ReadParameter(Element element, string name)
        {
            try
            {
                Parameter p = element.LookupParameter(name);
                if (p == null || !p.HasValue) return null;
                return p.StorageType == StorageType.String ? p.AsString() : p.AsValueString();
            }
            catch { return null; }
        }

        static string Normalize(string value) =>
            string.Join(" ", (value ?? "").Trim().Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
    }

    internal sealed class GwsSolidItem
    {
        public Element Element;
        public GwsModelSource Source;
        public Box Bounds;
        public List<Solid> Solids;
    }

    internal sealed class GwsSolidIndex
    {
        readonly double cell = UnitUtils.ConvertToInternalUnits(5000, UnitTypeId.Millimeters);
        readonly Dictionary<long, List<GwsSolidItem>> cells = new Dictionary<long, List<GwsSolidItem>>();
        readonly List<GwsSolidItem> large = new List<GwsSolidItem>();

        public void Add(GwsSolidItem item)
        {
            if (item == null) return;
            int x0 = (int)Math.Floor(item.Bounds.MinX / cell), x1 = (int)Math.Floor(item.Bounds.MaxX / cell);
            int y0 = (int)Math.Floor(item.Bounds.MinY / cell), y1 = (int)Math.Floor(item.Bounds.MaxY / cell);
            long count = (long)(x1 - x0 + 1) * (y1 - y0 + 1);
            if (count > 10000) { large.Add(item); return; }
            for (int x = x0; x <= x1; x++)
                for (int y = y0; y <= y1; y++)
                {
                    long key = Key(x, y);
                    if (!cells.TryGetValue(key, out List<GwsSolidItem> list))
                        cells[key] = list = new List<GwsSolidItem>();
                    list.Add(item);
                }
        }

        public IEnumerable<GwsSolidItem> Query(double x, double y)
        {
            var result = new HashSet<GwsSolidItem>(large);
            int ix = (int)Math.Floor(x / cell), iy = (int)Math.Floor(y / cell);
            if (cells.TryGetValue(Key(ix, iy), out List<GwsSolidItem> list))
                foreach (var item in list) result.Add(item);
            return result;
        }

        static long Key(int x, int y) => ((long)x << 32) ^ (uint)y;
    }

    internal sealed class GwsFixture
    {
        public string FamilyName;
        public string TypeName;
        public FixtureKind Kind;
        public double DropMm;
        public XYZ Point;
        public double FloorZ;
        public bool FloorKnown;
        public GwsRoomRecord Room;
        public XYZ RoomPoint;
        public List<XYZ> EndpointSamples=new List<XYZ>();
        public string PointEvidence;
        public string LotKey;
        public string LotName;
        public string LotNumber;
        public string SourceName;
        public string SourceKey;
        public long ElementId;
    }

    internal sealed class GwsShaft
    {
        public Element Element;
        public XYZ Point;
        public BoundingBoxXYZ ModelBounds;
        public double FloorZ;
        public double SlabUndersideZ;
        public double SlabSearchUpperZ;
        public double RouteZ;
        public double InitialDropMm;
        public double RiseMm;
        public string LotKey;
        public string LotName;
        public string LotNumber;
        public string DisplayName;
    }

    internal sealed class GwsRouteCandidate
    {
        public GwsShaft Shaft;
        public GwsFixture Fixture;
        public RoutePlan Plan;
        public double InitialDropMm;
        public double RiseMm;
        public double HorizontalMm;
        public double DropMm;
        public double TotalMm;
        public bool ProvenExcess;
        public bool LowerBoundOnly;
        public bool Unverified;
        public bool SlabUnverified;
        public VerticalAxisEvidence VerticalEvidence;

    }

    internal sealed class GwsShaftResult
    {
        public GwsShaft Shaft;
        public List<GwsShaft> LotShafts=new List<GwsShaft>();
        public HashSet<string> ConfirmedLots=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public bool IncompleteGeometry;
        public List<GwsRouteCandidate> Reachable = new List<GwsRouteCandidate>();
        public List<GwsRouteCandidate> DiagnosticRoutes = new List<GwsRouteCandidate>();
        public GwsRouteCandidate DisplayRoute;
        public bool HasMatchingFixtures;
        public int MatchingFixtureCount, ProvenTooLong, UnknownPairs;
        public List<string> PairDetails=new List<string>();
    }

    internal sealed class GwsAnalysisResult
    {
        public List<GwsShaftResult> Shafts = new List<GwsShaftResult>();
        public List<GwsRouteCandidate> Assignments = new List<GwsRouteCandidate>();
        public List<GwsRouteCandidate> DiagnosticAssignments = new List<GwsRouteCandidate>();
        public List<GwsFixture> Unserved = new List<GwsFixture>();
        public List<string> FixtureDecisions = new List<string>();
        public List<string> FixtureExclusions = new List<string>();
        public List<ElementId> FailedShaftIds = new List<ElementId>();
        public List<ElementId> UnknownShaftIds = new List<ElementId>();
        public List<string> ShaftIssues = new List<string>();
        public string LevelName;
        public double LevelMm;
        public List<string> Warnings = new List<string>();
        public List<string> ShaftSources = new List<string>();
        public int FloorCount, SlabCount, ObstacleCount, ShaftObstacleCount, RoomCount, FixtureCount, CandidateCount, RouteCount;
    }

    internal sealed class GwsLengthAnalyzer
    {
        const double GeometryTolerance = 1e-5;

        readonly GwsLengthSettings settings;
        Action checkpoint = () => {};
        readonly Options geometryOptions = new Options
        {
            DetailLevel = ViewDetailLevel.Fine,
            ComputeReferences = false,
            IncludeNonVisibleObjects = false
        };

        internal GwsLengthAnalyzer(GwsLengthSettings settings) { this.settings = settings; }

        internal GwsAnalysisResult Run(Document hostDoc, ViewPlan view, IList<GwsModelSource> arSources,
            IList<GwsModelSource> krSources, IList<Element> shaftElements,
            IProgressSink progress, Func<bool> cancelRequested,
            Func<Element,IList<GwsShaftLot>,string> chooseLot = null,
            Action<GwsModelSource> watchSource = null)
        {
            progress = progress ?? NullProgress.Instance;
            cancelRequested = cancelRequested ?? (() => false);
            var scope=new GwsFloorScope(hostDoc,view);
            var result = new GwsAnalysisResult {LevelName=scope.Name,LevelMm=ToMm(scope.Elevation)};
            var floors = new GwsSolidIndex();
            var slabs = new GwsSolidIndex();

            progress.Phase("Чтение помещений АР…", arSources.Count);
            int progressCount = 0;
            // Keep the existing API-context dispatcher pump responsive even when
            // one source has thousands of elements. Never pump inside an API call.
            var uiWatch=Stopwatch.StartNew();
            checkpoint=()=>
            {
                CheckCancel(cancelRequested);
                if(uiWatch.ElapsedMilliseconds>=100)
                {
                    progress.Report(progressCount);
                    uiWatch.Restart();
                    CheckCancel(cancelRequested);
                }
            };
            var roomIndex = new GwsRoomIndex(checkpoint);
            foreach (var source in arSources)
            {
                checkpoint();
                roomIndex.AddSource(source,scope);
                progress.Report(++progressCount);
            }

            progress.Phase("Поиск полов АР…", arSources.Count);
            progressCount = 0;
            foreach (var source in arSources)
            {
                checkpoint();
                foreach (GwsSolidItem item in CollectSolids(source, new[] { BuiltInCategory.OST_Floors }, scope, true))
                {
                    floors.Add(item);
                    result.FloorCount++;
                }
                progress.Report(++progressCount);
            }

            progress.Phase("Поиск перекрытий КР…", krSources.Count);
            progressCount = 0;
            foreach (var source in krSources)
            {
                checkpoint();
                int slabBefore=result.SlabCount;
                foreach (GwsSolidItem item in CollectSolids(source, new[] { BuiltInCategory.OST_Floors, BuiltInCategory.OST_StructuralFoundation }, scope, false))
                {
                    slabs.Add(item);
                    result.SlabCount++;
                }
                result.Warnings.Add("КР: "+source.DisplayName+" — плит с геометрией в диапазоне поиска: "+(result.SlabCount-slabBefore));
                progress.Report(++progressCount);
            }

            if (result.FloorCount == 0)
                result.Warnings.Add("На текущем уровне в выбранных моделях АР не найдены полы.");
            if (result.SlabCount == 0)
                result.Warnings.Add("На текущем уровне в выбранных моделях КР не найдены плиты перекрытия.");

            var selectedLots=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var lotPoints=new Dictionary<string,List<XYZ>>(StringComparer.OrdinalIgnoreCase);
            var uncertainLots=new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            progress.Phase("Определение шахт и помещений…", shaftElements.Count);
            int shaftProgress=0;
            progressCount=0;
            foreach(Element element in shaftElements)
            {
                checkpoint();
                progressCount=++shaftProgress;
                progress.Report(progressCount);
                string name=element.Name+" (ID "+element.Id.Value+")";
                void Unknown(string reason)
                {
                    result.UnknownShaftIds.Add(element.Id);
                    result.ShaftIssues.Add(name+": "+reason);
                }
                XYZ point=HostPoint(element,null);
                if(point==null){Unknown("не определена точка шахты");continue;}
                // The family base level does not describe the occupied stories.
                var bb=element.get_BoundingBox(null);
                if(bb==null){Unknown("не определён пространственный габарит шахты");continue;}
                var shaftBounds=Box.FromBoundingBox(bb,Transform.Identity);
                double probeZ=scope.Elevation+Mm(settings.RoomProbeMm);
                // Host and AR levels can legitimately differ. FindShaftLots
                // checks the actual transformed room probe against shaft Z.
                // Family insertion origin can be offset from the shaft itself.
                point=new XYZ((shaftBounds.MinX+shaftBounds.MaxX)/2,(shaftBounds.MinY+shaftBounds.MaxY)/2,probeZ);
                var lots=roomIndex.FindShaftLots(shaftBounds,point,Mm(settings.RoomProbeMm));
                if(lots.Count==0){Unknown("нет лота с контрольной точкой помещения внутри высоты шахты; диапазон шахты "+
                    ToMm(shaftBounds.MinZ).ToString("0")+"…"+ToMm(shaftBounds.MaxZ).ToString("0")+" мм");continue;}
                bool boundary=lots.Count>1;
                string chosen=boundary&&chooseLot!=null?chooseLot(element,lots):null;
                checkpoint();
                string assignedKey=GwsRoutePlanner.ResolveShaftLot(lots.Select(x=>x.Room.LotKey),chosen);
                if(assignedKey==null)
                {
                    Unknown("лот не выбран; кандидаты: "+string.Join("; ",lots.Select(x=>x.Room.LotName+" №"+x.Room.LotNumber+" ("+x.Room.Source.DisplayName+")")));
                    continue;
                }
                lots=lots.Where(x=>string.Equals(x.Room.LotKey,assignedKey,StringComparison.OrdinalIgnoreCase)).Take(1).ToList();
                var shaftResult=new GwsShaftResult();
                if(boundary)shaftResult.PairDetails.Add("Лот на границе выбран вручную: "+lots[0].Room.LotName+" №"+lots[0].Room.LotNumber);
                foreach(var lot in lots)
                {
                    checkpoint();
                    var room=lot.Room;
                    string label="лот "+room.LotName+" №"+room.LotNumber;
                    selectedLots.Add(room.LotKey);
                    shaftResult.ConfirmedLots.Add(room.LotKey);
                    if(!lotPoints.TryGetValue(room.LotKey,out var positions))
                        lotPoints[room.LotKey]=positions=new List<XYZ>();
                    positions.Add(point);
                    void LotIssue(string message)
                    {
                        shaftResult.IncompleteGeometry=true;
                        result.ShaftIssues.Add(name+" — "+label+": "+message);
                        shaftResult.PairDetails.Add(label+": "+message);
                    }
                    if(lot.Samples.Count==0){LotIssue("выбранный лот не имеет однозначной геометрической пробы; пересечение помещений/связей");continue;}
                    XYZ roomPoint=lot.Samples[0];
                    // Distinct apartments can have different floor and slab elevations.
                    double? floorZ=null;
                    foreach(var sample in lot.Samples)
                    {
                        floorZ=FloorAt(floors,scope,room,sample);
                        if(floorZ.HasValue){roomPoint=sample;break;}
                    }
                    // Only use probes inside the explicitly selected lot, including
                    // when its shaft is adjacent to another apartment.
                    if(!floorZ.HasValue)floorZ=NearbyFloor(floors,scope,roomIndex,room,roomPoint);
                    if(!floorZ.HasValue){LotIssue("не найден УЧП в связи АР подтверждённого лота "+room.Source.DisplayName+"; уровень "+ToMm(room.LevelZ).ToString("0")+" мм");continue;}
                    double baseConnectionZ=floorZ.Value+Mm(GwsRoutePlanner.SlabSearchStart(settings.ShaftConnectionMm,
                        settings.ShaftRiseStartMm,settings.UseShaftInitialDrop));
                    double ceilingLimit=Mm(GwsRoutePlanner.SlabSearchUpper(ToMm(room.LevelZ),ToMm(scope.Upper),
                        ToMm(room.Bounds.MaxZ),roomIndex.UpperLevels(lot,Mm(settings.RoomProbeMm)).Select(ToMm),
                        ToMm(baseConnectionZ),settings.SlabSearchHeightMm,ToMm(scope.FloorTolerance)));
                    if(ceilingLimit<=baseConnectionZ){LotIssue("нет диапазона поиска перекрытия");continue;}
                    double? underside=null;
                    string slabEvidence=null;
                    // Search real geometry on the confirmed lot side of the shaft.
                    foreach(var sample in lot.Samples)
                    {
                        var z=NearestSlabUndersideAbove(slabs,sample.X,sample.Y,baseConnectionZ,ceilingLimit,out string evidence);
                        if(z.HasValue&&(!underside.HasValue||z.Value<underside.Value)){underside=z;slabEvidence=evidence;}
                    }
                    // Also inspect nearby confirmed lot surfaces even when a
                    // higher slab was found over an opening in the first probes.
                    var nearby=NearbySlab(slabs,roomIndex,room,shaftBounds,point,baseConnectionZ,ceilingLimit,out string nearbyEvidence);
                    if(nearby.HasValue&&(!underside.HasValue||nearby.Value<underside.Value)){underside=nearby;slabEvidence=nearbyEvidence;}
                    if(!underside.HasValue&&!boundary)
                        underside=NearestSlabUndersideAbove(slabs,point.X,point.Y,baseConnectionZ,ceilingLimit,out slabEvidence);
                    double firstLimit=ceilingLimit;
                    if(!underside.HasValue)
                    {
                        double expanded=Mm(GwsRoutePlanner.ExpandedSlabSearchUpper(ToMm(ceilingLimit),ToMm(room.Bounds.MaxZ),
                            ToMm(baseConnectionZ),settings.SlabSearchHeightMm,ToMm(scope.FloorTolerance)));
                        if(expanded>ceilingLimit+GeometryTolerance)
                        {
                            ceilingLimit=expanded;
                            foreach(var sample in lot.Samples)
                            {
                                var hit=NearestSlabUndersideAbove(slabs,sample.X,sample.Y,baseConnectionZ,ceilingLimit,out string evidence);
                                if(hit.HasValue&&(!underside.HasValue||hit.Value<underside.Value)){underside=hit;slabEvidence=evidence;}
                            }
                            var hitNearby=NearbySlab(slabs,roomIndex,room,shaftBounds,point,baseConnectionZ,ceilingLimit,out string evidenceNearby);
                            if(hitNearby.HasValue&&(!underside.HasValue||hitNearby.Value<underside.Value)){underside=hitNearby;slabEvidence=evidenceNearby;}
                            if(!underside.HasValue&&!boundary)
                                underside=NearestSlabUndersideAbove(slabs,point.X,point.Y,baseConnectionZ,ceilingLimit,out slabEvidence);
                        }
                    }
                    string range="; диапазон Z "+ToMm(baseConnectionZ).ToString("0")+"…"+ToMm(ceilingLimit).ToString("0")+" мм; верх помещения АР "+ToMm(room.Bounds.MaxZ).ToString("0")+"; следующий уровень основы "+ToMm(scope.Upper).ToString("0")+"; плит в индексе "+result.SlabCount+
                        (ceilingLimit>firstLimit+GeometryTolerance?"; повторный поиск по высоте помещения (первый предел "+ToMm(firstLimit).ToString("0")+" мм)":"");
                    if(!underside.HasValue){LotIssue("не найден низ перекрытия КР"+range);continue;}
                    double routeZ=underside.Value-Mm(settings.SlabClearanceMm);
                    if(!GwsRoutePlanner.TryShaftVerticalLengths(settings.ShaftConnectionMm,ToMm(routeZ-floorZ.Value),
                        settings.UseShaftInitialDrop,settings.ShaftRiseStartMm,out double initialDrop,out double rise))
                    {LotIssue("некорректная высота трассы или опуск от водомерного узла"+range);continue;}
                    shaftResult.PairDetails.Add(label+": АР "+room.Source.DisplayName+", уровень помещения "+ToMm(room.LevelZ).ToString("0")+" мм; УЧП "+ToMm(floorZ.Value).ToString("0")+" мм, низ КР "+ToMm(underside.Value).ToString("0")+" мм"+
                        "; плита КР "+slabEvidence+"; опуск от узла "+initialDrop.ToString("0")+" мм; начало подъёма от УЧП "+settings.ShaftRiseStartMm.ToString("0")+" мм"+range);
                    shaftResult.LotShafts.Add(new GwsShaft
                    {
                        Element=element,Point=point,ModelBounds=bb,FloorZ=floorZ.Value,SlabUndersideZ=underside.Value,SlabSearchUpperZ=ceilingLimit,RouteZ=routeZ,InitialDropMm=initialDrop,RiseMm=rise,
                        LotKey=room.LotKey,LotName=room.LotName,LotNumber=room.LotNumber,DisplayName=name
                    });
                }
                if(shaftResult.LotShafts.Count==0){result.UnknownShaftIds.Add(element.Id);continue;}
                shaftResult.Shaft=shaftResult.LotShafts[0];
                result.Shafts.Add(shaftResult);
            }

            progress.Phase("Чтение приборов текущего этажа и выбранных лотов…",arSources.Count);
            progressCount=0;
            var familyRules=settings.Families.Where(x=>x.Enabled).GroupBy(x=>x.FamilyName,StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g=>g.Key,g=>g.First(),StringComparer.OrdinalIgnoreCase);
            var fixtures=new List<GwsFixture>();
            foreach(var source in arSources)
            {
                checkpoint();
                if(!selectedLots.Any(x=>x.StartsWith(source.Key+"\u001f",StringComparison.Ordinal))) {progress.Report(++progressCount);continue;}
                foreach(Element element in new FilteredElementCollector(source.Doc).OfCategory(BuiltInCategory.OST_PlumbingFixtures).WhereElementIsNotElementType())
                {
                    checkpoint();
                    var instance=element as FamilyInstance;
                    if(instance==null)continue;
                    string family=instance.Symbol?.Family?.Name;
                    if(string.IsNullOrWhiteSpace(family))continue;
                    XYZ point=HostPoint(element,source);
                    var level=source.Doc.GetElement(element.LevelId) as Level;
                    // Report nearby exclusions separately, without treating them
                    // as part of the selected lot or bypassing the floor guard.
                    void Excluded(string why)
                    {
                        if(point==null||!scope.ContainsPoint(point)||!lotPoints.Any(x=>
                            x.Key.StartsWith(source.Key+"\u001f",StringComparison.Ordinal)&&
                            x.Value.Any(p=>new XYZ(p.X-point.X,p.Y-point.Y,0).GetLength()<=Mm(settings.SearchRadiusMm))))return;
                        result.FixtureExclusions.Add(family+" ID "+element.Id.Value+" · "+source.DisplayName+
                            " · XY "+ToMm(point.X).ToString("0")+"/"+ToMm(point.Y).ToString("0")+" — "+why);
                    }
                    if(!familyRules.TryGetValue(family,out GwsFamilyRule rule)){Excluded("семейство не включено в перечень ГВС");continue;}
                    if(level!=null&&!scope.LevelMatches(source,level)){Excluded("уровень семейства не соответствует активному этажу: "+level.Name);continue;}
                    // A level-less fixture must be physically inside a room on this story;
                    // do not project its insertion point onto the active level.
                    if(point==null||point.Z<scope.Elevation-scope.FloorTolerance)continue;
                    var room=roomIndex.FindElement(element,source,point,Mm(settings.RoomProbeMm),out XYZ roomPoint,out string reason);
                    if(room==null)
                    {
                        // Only report ambiguous/unassigned fixtures near selected shafts,
                        // without treating them as members of a different apartment.
                        var near=lotPoints.Where(x=>x.Key.StartsWith(source.Key+"\u001f",StringComparison.Ordinal)&&
                            x.Value.Any(p=>new XYZ(p.X-point.X,p.Y-point.Y,0).GetLength()<=Mm(settings.SearchRadiusMm))).ToList();
                        if(near.Count>0)
                        {
                            foreach(var x in near)uncertainLots.Add(x.Key);
                            result.Warnings.Add("Прибор "+family+" (ID "+element.Id.Value+"): "+reason+"; принадлежность выбранному лоту не подтверждена.");
                        }
                        Excluded(reason);
                        continue;
                    }
                    if(!selectedLots.Contains(room.LotKey)){Excluded("другой лот: "+room.LotName+" №"+room.LotNumber);continue;}
                    double? floorZ=FloorAt(floors,scope,room,roomPoint);
                    if(!floorZ.HasValue)floorZ=NearbyFloor(floors,scope,roomIndex,room,roomPoint);
                    if(!floorZ.HasValue)result.Warnings.Add("Не найден УЧП в связи АР лота "+room.Source.DisplayName+" под прибором "+family+" ID "+element.Id.Value);
                    string pointEvidence="точка вставки";
                    XYZ connector=UniqueHotWaterPoint(instance,source);
                    if(connector!=null&&roomIndex.FindAtXY(connector,Mm(settings.RoomProbeMm),true)
                        .Any(r=>r.LotKey==room.LotKey))
                    {point=connector;pointEvidence="единственный коннектор ГВС в лоте";}
                    var terminalSamples=FixtureSamples(element,source,roomIndex,room,point,roomPoint);
                    fixtures.Add(new GwsFixture
                    {
                        FamilyName=family,TypeName=instance.Symbol?.Name??element.Name,Kind=rule.Kind,DropMm=rule.DropMm,
                        Point=point,FloorZ=floorZ.GetValueOrDefault(),FloorKnown=floorZ.HasValue,Room=room,RoomPoint=roomPoint,
                        PointEvidence=pointEvidence,EndpointSamples=terminalSamples,
                        LotKey=room.LotKey,LotName=room.LotName,LotNumber=room.LotNumber,
                        SourceName=source.DisplayName,SourceKey=source.Key,ElementId=element.Id.Value
                    });
                }
                progress.Report(++progressCount);
            }
            result.FixtureCount=fixtures.Count;
            result.RoomCount=fixtures.Select(x=>x.LotKey).Distinct(StringComparer.OrdinalIgnoreCase).Count();

            var shaftSources=GwsModelSource.CollectShaftSources(hostDoc).ToList();
            foreach(var source in shaftSources)watchSource?.Invoke(source);
            checkpoint();
            var architecturalKeys=new HashSet<string>(arSources.Select(x=>x.Key),StringComparer.Ordinal);
            var obstacleSources = arSources.Concat(krSources).GroupBy(x => x.Key, StringComparer.Ordinal).Select(g => g.First()).ToList();
            var obstacles = new List<GwsObstacle>();
            var verticalCacheBudget=new VerticalAxisCacheBudget();
            double highestRoute=result.Shafts.SelectMany(x=>x.LotShafts).Select(x=>x.RouteZ).DefaultIfEmpty(scope.Upper).Max();
            progress.Phase("Чтение препятствий и шахт всех связей…",obstacleSources.Count+shaftSources.Count);
            progressCount = 0;
            foreach (var source in obstacleSources)
            {
                checkpoint();
                obstacles.AddRange(CollectObstacles(source,scope,highestRoute,false));
                progress.Report(++progressCount);
            }
            var selectedShaftIds=new HashSet<long>(shaftElements.Select(x=>x.Id.Value));
            foreach(var source in shaftSources)
            {
                checkpoint();
                var found=CollectObstacles(source,scope,highestRoute,true,source.Instance==null?selectedShaftIds:null);
                obstacles.AddRange(found);
                result.ShaftSources.Add(source.DisplayName+" — "+found.Count);
                progress.Report(++progressCount);
            }
            result.ObstacleCount = obstacles.Count;
            result.ShaftObstacleCount=obstacles.Count(x=>x.IsShaft);

            // Use the dominant nearby structural wall direction, not global axes
            // of a rotated building. The fallback is the active view's direction.
            double angle=RoutingAngle(obstacleSources,result.Shafts,view);
            checkpoint();
            var toWorld=Transform.CreateRotation(XYZ.BasisZ,angle);
            var toRoute=toWorld.Inverse;
            int totalPairs = result.Shafts.Sum(s => s.LotShafts.Sum(l=>fixtures.Count(f => string.Equals(f.LotKey,l.LotKey,StringComparison.OrdinalIgnoreCase))));
            progress.Phase("Поиск маршрутов ГВС…", totalPairs);
            progressCount = 0;
            foreach (GwsShaftResult shaftResult in result.Shafts)
            {
                checkpoint();
                shaftResult.MatchingFixtureCount=fixtures.Count(f=>shaftResult.ConfirmedLots.Contains(f.LotKey));
                shaftResult.HasMatchingFixtures=shaftResult.MatchingFixtureCount>0;
                foreach(var shaft in shaftResult.LotShafts)
                {
                var lotFixtures=fixtures.Where(f=>string.Equals(f.LotKey,shaft.LotKey,StringComparison.OrdinalIgnoreCase)).ToList();
                string lotLabel="лот "+shaft.LotName+" №"+shaft.LotNumber;
                if(lotFixtures.Count==0){shaftResult.PairDetails.Add(lotLabel+": нет подтверждённых приборов");continue;}
                double diagnosticLimit=GwsRoutePlanner.DiagnosticSearchLimit(settings.MaxRouteLengthMm,settings.SearchRadiusMm);
                var obstaclesByHeight=new Dictionary<double,Tuple<List<RouteObstacle>,RouteFootprint,HashSet<GwsObstacle>>>();
                Tuple<List<RouteObstacle>,RouteFootprint,HashSet<GwsObstacle>> AtHeight(double routeZ)
                {
                    if(obstaclesByHeight.TryGetValue(routeZ,out var existing))return existing;
                    var sections=new List<Tuple<GwsObstacle,RouteFootprint>>();
                    RouteFootprint own=null;
                    foreach(var obstacle in obstacles.Where(o=>o.Bounds.MinZ<=routeZ+GeometryTolerance&&o.Bounds.MaxZ>=routeZ-GeometryTolerance&&
                        o.Bounds.MinX<=shaft.Point.X+Mm(diagnosticLimit+settings.ObstacleClearanceMm+1000)&&o.Bounds.MaxX>=shaft.Point.X-Mm(diagnosticLimit+settings.ObstacleClearanceMm+1000)&&
                        o.Bounds.MinY<=shaft.Point.Y+Mm(diagnosticLimit+settings.ObstacleClearanceMm+1000)&&o.Bounds.MaxY>=shaft.Point.Y-Mm(diagnosticLimit+settings.ObstacleClearanceMm+1000)))
                    {
                        checkpoint();
                        foreach(var section in SliceObstacles(obstacle,routeZ,toRoute))
                        {
                            sections.Add(Tuple.Create(obstacle,section));
                            if(obstacle.IsShaft&&obstacle.Source.Instance==null&&obstacle.Element.Id==shaft.Element.Id)own=section;
                        }
                    }
                    // If the source stops below the calculation plane, its
                    // projected footprint still locates the riser; it is not
                    // fabricated as a physical obstacle at that height.
                    var sourceFootprint=own??BoundingFootprint(shaft.ModelBounds,Transform.Identity,toRoute);
                    var rectangles=new List<RouteObstacle>();
                    var linkedOpenings=new HashSet<GwsObstacle>();
                    foreach(var part in sections)
                    {
                        checkpoint();
                        var obstacle=part.Item1;var section=part.Item2;
                        bool ownSource=obstacle.IsShaft&&obstacle.Source.Instance==null&&obstacle.Element.Id==shaft.Element.Id;
                        bool linkedOpening=false;
                        if(obstacle.IsShaft&&obstacle.Source.Instance!=null&&sourceFootprint!=null)
                        {
                            bool ar=architecturalKeys.Contains(obstacle.Source.Key);
                            bool sameType=SameFamilyType(shaft.Element,obstacle.Element);
                            // An enclosure shared with another selected shaft
                            // is not automatically attributed to this source.
                            bool another=result.Shafts.Any(x=>x.Shaft.Element.Id!=shaft.Element.Id&&
                                section.Contains(ToRoutePoint(x.Shaft.Point,toRoute)));
                            linkedOpening=!another&&(ar||sameType)&&GwsRoutePlanner.SameOpening(sourceFootprint,section,ar);
                        }
                        string id=obstacle.Source.DisplayName+" / "+obstacle.Name+" ID "+obstacle.Element.Id.Value+
                            (obstacle.IsShaft?" [шахта]":" ["+obstacle.Category+"]");
                        rectangles.Add(new RouteObstacle(section,id,ownSource||linkedOpening));
                        if(linkedOpening)linkedOpenings.Add(obstacle);
                        if(linkedOpening)shaftResult.PairDetails.Add("Z "+ToMm(routeZ).ToString("0")+" — общая оболочка/совпадающая шахта: "+id+
                            "; пересечение с сечением источника "+(100*sourceFootprint.OverlapArea(section)/sourceFootprint.Area).ToString("0")+"%; разрешён только выход, не сквозной проход.");
                    }
                    var slice=Tuple.Create(rectangles,sourceFootprint,linkedOpenings);
                    obstaclesByHeight[routeZ]=slice;return slice;
                }
                foreach(GwsFixture fixture in lotFixtures)
                {
                    checkpoint();
                    progress.Report(++progressCount);
                    string prefix=lotLabel+" — "+fixture.FamilyName+" ID "+fixture.ElementId+": ";
                    double dx=fixture.Point.X-shaft.Point.X,dy=fixture.Point.Y-shaft.Point.Y;
                    double radius=ToMm(Math.Sqrt(dx*dx+dy*dy));
                    if(!fixture.FloorKnown)
                    {shaftResult.UnknownPairs++;shaftResult.PairDetails.Add(prefix+"не определён УЧП");continue;}
                    double lowerZ=shaft.FloorZ+Mm(GwsRoutePlanner.SlabSearchStart(settings.ShaftConnectionMm,settings.ShaftRiseStartMm,settings.UseShaftInitialDrop));
                    // Check the slab over the fixture independently. Use the
                    // lower actual underside, not a higher slab across a void.
                    double fixtureLower=fixture.FloorZ+Mm(settings.ShaftRiseStartMm);
                    double fixtureUpper=Math.Min(shaft.SlabSearchUpperZ,Math.Max(shaft.SlabUndersideZ,fixture.Room.Bounds.MaxZ+Mm(600)));
                    double? fixtureSlab=NearestSlabUndersideAbove(slabs,fixture.RoomPoint.X,fixture.RoomPoint.Y,fixtureLower,fixtureUpper,out string fixtureSlabEvidence);
                    bool slabConfirmed=fixtureSlab.HasValue;
                    double routeZ=fixtureSlab.HasValue?Math.Min(shaft.SlabUndersideZ,fixtureSlab.Value)-Mm(settings.SlabClearanceMm):shaft.RouteZ;
                    if(routeZ<=lowerZ||!GwsRoutePlanner.TryShaftVerticalLengths(settings.ShaftConnectionMm,ToMm(routeZ-shaft.FloorZ),
                        settings.UseShaftInitialDrop,settings.ShaftRiseStartMm,out double pairInitial,out double pairRise))
                    {shaftResult.UnknownPairs++;shaftResult.PairDetails.Add(prefix+"некорректная высота трассы по перекрытиям шахты/прибора");continue;}
                    double drop=ToMm(routeZ-(fixture.FloorZ+Mm(fixture.DropMm)));
                    double lower=GwsRoutePlanner.RouteLength(pairInitial,pairRise,radius,Math.Abs(drop));
                    string values=$"низ КР у прибора {(fixtureSlab.HasValue?ToMm(fixtureSlab.Value).ToString("0"):"не подтверждён")} ({fixtureSlabEvidence}); трасса Z {ToMm(routeZ):0}; опуск от узла {pairInitial/1000:0.00}; подъём {pairRise/1000:0.00}; минимум в плане {radius/1000:0.00}; опуск {drop/1000:0.00}; минимум всего {lower/1000:0.00} м";
                    // Euclidean lower bound is independent of route orientation/mesh.
                    if(drop<0)
                    {shaftResult.UnknownPairs++;shaftResult.PairDetails.Add(prefix+"точка прибора выше горизонтальной трассы; "+values);continue;}
                    bool proven=slabConfirmed&&lower>settings.MaxRouteLengthMm+1e-6;
                    bool inRadius=radius<=settings.SearchRadiusMm+1e-6;
                    if(!inRadius&&!proven)
                    {shaftResult.UnknownPairs++;shaftResult.PairDetails.Add(prefix+"вне радиуса поиска; "+values);continue;}
                    double budget=GwsRoutePlanner.HorizontalBudget(settings.MaxRouteLengthMm,pairInitial,pairRise,drop);
                    values+=$"; допустимо в плане {budget/1000:0.00} м; высота трассы над УЧП {ToMm(routeZ-shaft.FloorZ)/1000:0.00} м";
                    var routeObstacles=AtHeight(routeZ);
                    var start=ToRoutePoint(shaft.Point,toRoute);var end=ToRoutePoint(fixture.Point,toRoute);
                    var raw=routeObstacles.Item1;var sourceFootprint=routeObstacles.Item2;
                    var startSamples=sourceFootprint?.Samples()??Enumerable.Empty<RoutePoint>();
                    var endSamples=fixture.EndpointSamples.Select(p=>ToRoutePoint(p,toRoute));
                    // Select alternative locations only within the actual
                    // footprint of the source/fixture, never jump a wall or
                    // another shaft. Count any move as additional allowance.
                    var starts=GwsRoutePlanner.EndpointOptions(start,startSamples,raw,true,sourceFootprint,1000,6);
                    var ends=GwsRoutePlanner.EndpointOptions(end,endSamples,raw,false,null,500,5);
                    string startBlock=GwsRoutePlanner.BlockingAt(start,raw,true),endBlock=GwsRoutePlanner.BlockingAt(end,raw,false);
                    values+="; начало XY "+ToMm(shaft.Point.X).ToString("0")+"/"+ToMm(shaft.Point.Y).ToString("0")+
                        "; прибор XY "+ToMm(fixture.Point.X).ToString("0")+"/"+ToMm(fixture.Point.Y).ToString("0")+" ("+fixture.PointEvidence+")"+
                        "; вариантов начала/конца "+starts.Count+"/"+ends.Count+
                        (startBlock.Length>0?"; начало блокируют: "+startBlock:"")+
                        (endBlock.Length>0?"; конец блокируют: "+endBlock:"");
                    RoutePlan Search(double limit)=>SearchDetached(start,end,starts,ends,raw,
                        settings.ObstacleClearanceMm,limit,checkpoint);
                    RoutePlan plan=null;
                    if(!proven&&budget>=0)plan=Search(budget);
                    if(plan!=null)values+=SearchDetails("основной поиск",plan);
                    checkpoint();
                    if(plan==null||!plan.Success)
                    {
                        double diagnosticBudget=GwsRoutePlanner.HorizontalBudget(diagnosticLimit,pairInitial,pairRise,drop);
                        if(radius<=diagnosticBudget+1e-6&&diagnosticBudget>budget)
                        {
                            plan=Search(diagnosticBudget);
                            values+=SearchDetails("диагностический поиск",plan);
                        }
                    }
                    checkpoint();
                    if(plan==null||!plan.Success)
                    {
                        if(proven)shaftResult.ProvenTooLong++;else shaftResult.UnknownPairs++;
                        shaftResult.DiagnosticRoutes.Add(new GwsRouteCandidate{Shaft=shaft,Fixture=fixture,
                            InitialDropMm=pairInitial,RiseMm=pairRise,HorizontalMm=radius,DropMm=drop,
                            TotalMm=lower,ProvenExcess=proven,LowerBoundOnly=true,Unverified=true});
                        shaftResult.PairDetails.Add(prefix+(proven?"нижняя оценка выше предела; ":"допустимость не установлена; ")+
                            "маршрут не построен: "+(plan?.Error??"вне диапазона поиска")+"; "+values);
                        continue;
                    }
                    // Restore host XY for the renderer. Euclidean length is invariant under rotation.
                    plan.Points=plan.Points.Select(p=>{
                        XYZ world=toWorld.OfPoint(new XYZ(Mm(p.X),Mm(p.Y),0));
                        return new RoutePoint(ToMm(world.X),ToMm(world.Y));
                    }).ToList();
                    // Verify only the calculated vertical centre-lines against
                    // the observed obstacle solids. This is not a full 3D pipe
                    // clearance or connection proof; no route is fabricated.
                    var startAxis=CheckVerticalAxis(plan.Points.First(),shaft.FloorZ+Mm(settings.ShaftRiseStartMm),routeZ,
                        obstacles,shaft,routeObstacles.Item3,true,verticalCacheBudget,out string startAxisDetails);
                    var endAxis=CheckVerticalAxis(plan.Points.Last(),fixture.FloorZ+Mm(fixture.DropMm),routeZ,
                        obstacles,shaft,routeObstacles.Item3,false,verticalCacheBudget,out string endAxisDetails);
                    var vertical=(VerticalAxisEvidence)Math.Max((int)startAxis,(int)endAxis);
                    values+="; ось подъёма: "+startAxisDetails+"; ось опуска: "+endAxisDetails;
                    if(plan.EndpointAllowanceMm>1e-6)values+="; подвод к смещённым точкам не проверен в 3D";
                    var candidate=new GwsRouteCandidate{Shaft=shaft,Fixture=fixture,Plan=plan,InitialDropMm=pairInitial,RiseMm=pairRise,
                        HorizontalMm=plan.LengthMm,DropMm=drop,TotalMm=GwsRoutePlanner.RouteLength(pairInitial,pairRise,plan.LengthMm,drop),
                        ProvenExcess=proven,SlabUnverified=!slabConfirmed,VerticalEvidence=vertical,
                        Unverified=!slabConfirmed||vertical!=VerticalAxisEvidence.Clear};
                    if(plan.EndpointTransitions)values+="; локальный выход/подход (без пересечения чужих физических препятствий; зазор на примыкании локально сокращён)";
                    if(plan.EndpointAllowanceMm>1e-6)values+="; уточнены точки внутри габаритов, запас длины "+(plan.EndpointAllowanceMm/1000).ToString("0.00")+" м (учтён в полной длине)";
                    double plannedLength=candidate.TotalMm;
                    // A blocked centre-line is not a feasible route. Retain the
                    // independent lower estimate only, never draw the rejected
                    // plan as if it were a path.
                    if(vertical==VerticalAxisEvidence.Blocked)
                    {
                        values+="; отклонённый плановый вариант "+(plannedLength/1000).ToString("0.00")+" м";
                        candidate.Plan=null;
                        candidate.HorizontalMm=radius;
                        candidate.TotalMm=lower;
                        candidate.LowerBoundOnly=true;
                    }
                    if(candidate.TotalMm<=settings.MaxRouteLengthMm+1e-6&&inRadius&&!proven&&!candidate.Unverified)
                    {
                        shaftResult.Reachable.Add(candidate);
                        shaftResult.PairDetails.Add(prefix+"допустимый маршрут "+(candidate.TotalMm/1000).ToString("0.00")+" м; "+values);
                    }
                    else
                    {
                        if(proven)shaftResult.ProvenTooLong++;else shaftResult.UnknownPairs++;
                        shaftResult.DiagnosticRoutes.Add(candidate);
                        shaftResult.PairDetails.Add(prefix+(candidate.LowerBoundOnly?"нижняя оценка ":"плановый маршрут ")+(candidate.TotalMm/1000).ToString("0.00")+" м; "+
                            (candidate.SlabUnverified?"не подтверждено перекрытие у прибора":
                            candidate.VerticalEvidence==VerticalAxisEvidence.Blocked?"коллизия вертикальной оси; остальные варианты не доказаны":
                            candidate.VerticalEvidence==VerticalAxisEvidence.Unknown?"геометрия вертикальной оси не подтверждена":
                            proven?"превышение доказано нижней границей":"более короткий маршрут не подтверждён")+"; "+values);
                    }
                }
                }
                bool incomplete=shaftResult.IncompleteGeometry||shaftResult.ConfirmedLots.Any(uncertainLots.Contains);
                if(shaftResult.Reachable.Count>0)
                {
                    if(shaftResult.IncompleteGeometry)result.UnknownShaftIds.Add(shaftResult.Shaft.Element.Id);
                }
                else if(GwsRoutePlanner.CanMarkTooLong(shaftResult.MatchingFixtureCount,shaftResult.ProvenTooLong,incomplete))
                    result.FailedShaftIds.Add(shaftResult.Shaft.Element.Id);
                else
                {
                    result.UnknownShaftIds.Add(shaftResult.Shaft.Element.Id);
                    result.ShaftIssues.Add(shaftResult.Shaft.DisplayName+": допустимый маршрут не подтверждён; превышение "+(settings.MaxRouteLengthMm/1000).ToString("0.##")+" м не доказано.");
                }
            }

            // The assignment is global within the selected lot: a fixture
            // has one winning admissible shaft, based on the FULL route length.
            result.Assignments=GwsRoutePlanner.BestPerFixture(result.Shafts.SelectMany(x=>x.Reachable),
                x=>Tuple.Create(x.Fixture.SourceKey,x.Fixture.ElementId),x=>0,x=>x.TotalMm,x=>x.Shaft.Element.Id.Value);
            var served=new HashSet<Tuple<string,long>>(result.Assignments.Select(x=>Tuple.Create(x.Fixture.SourceKey,x.Fixture.ElementId)));
            result.Unserved=fixtures.Where(f=>!served.Contains(Tuple.Create(f.SourceKey,f.ElementId))).ToList();
            // No diagnostic duplicates for a served fixture or between shafts.
            // Do not prefer a far, overlong built path to a nearby blocked
            // source. Diagnostic candidates are not confirmed assignments.
            result.DiagnosticAssignments=GwsRoutePlanner.NearestDiagnostics(
                result.Shafts.SelectMany(x=>x.DiagnosticRoutes).Where(x=>!served.Contains(Tuple.Create(x.Fixture.SourceKey,x.Fixture.ElementId))),
                x=>Tuple.Create(x.Fixture.SourceKey,x.Fixture.ElementId),x=>x.TotalMm,x=>x.LowerBoundOnly?2:x.Unverified?1:0,x=>x.Shaft.Element.Id.Value);
            foreach(var fixture in fixtures)
            {
                checkpoint();
                var assigned=result.Assignments.FirstOrDefault(x=>x.Fixture==fixture);
                var diagnostic=result.DiagnosticAssignments.FirstOrDefault(x=>x.Fixture==fixture);
                string decision=assigned!=null?"назначен Ш "+assigned.Shaft.Element.Id.Value+" / "+(assigned.TotalMm/1000).ToString("0.00")+" м":
                    diagnostic!=null?"нет допустимого маршрута; ближайшая проверка Ш "+diagnostic.Shaft.Element.Id.Value+
                        (diagnostic.LowerBoundOnly?" (нижняя оценка)":" (расчёт)")+" "+(diagnostic.TotalMm/1000).ToString("0.00")+" м":
                        "нет расчётной пары (недостаточно исходных данных)";
                result.FixtureDecisions.Add(fixture.FamilyName+" ID "+fixture.ElementId+" · "+fixture.SourceName+
                    " · лот "+fixture.LotNumber+" · XY "+ToMm(fixture.Point.X).ToString("0")+"/"+ToMm(fixture.Point.Y).ToString("0")+" — "+decision);
            }
            foreach (GwsShaftResult shaftResult in result.Shafts)
            {
                checkpoint();
                shaftResult.DisplayRoute=result.Assignments.Where(x=>x.Shaft.Element.Id==shaftResult.Shaft.Element.Id)
                    .OrderByDescending(x=>x.TotalMm).ThenBy(x=>x.Fixture.ElementId).FirstOrDefault();
            }

            result.RouteCount = result.Shafts.Sum(x => x.Reachable.Count);
            return result;
        }

        static string SearchDetails(string label,RoutePlan plan)
            =>"; "+label+": пар "+plan.EndpointPairsTried+", лимит графа "+plan.EndpointPairsLimited+
                (plan.Success&&!plan.ShortestWithinSearchProven?"; минимум в проверенных вариантах не доказан":"");

        VerticalAxisEvidence CheckVerticalAxis(RoutePoint point,double lower,double upper,List<GwsObstacle> obstacles,
            GwsShaft shaft,HashSet<GwsObstacle> linkedOpenings,bool atShaft,VerticalAxisCacheBudget cacheBudget,out string details)
        {
            double x=Mm(point.X),y=Mm(point.Y);
            if(upper-lower<=GeometryTolerance){details="нет вертикального участка";return VerticalAxisEvidence.Clear;}
            var blocked=new List<string>();
            var unknown=new List<string>();
            foreach(var obstacle in obstacles)
            {
                checkpoint();
                if(!obstacle.Bounds.ContainsXY(x,y)||obstacle.Bounds.MaxZ<=lower+GeometryTolerance||
                    obstacle.Bounds.MinZ>=upper-GeometryTolerance)continue;
                bool own=atShaft&&obstacle.IsShaft&&obstacle.Source.Instance==null&&obstacle.Element.Id==shaft.Element.Id;
                if(own)continue;
                bool matched=atShaft&&linkedOpenings.Contains(obstacle);
                // Own/linked-opening classification depends on the current
                // shaft, so cache only raw exact Solid intersection evidence.
                // This obstacle and its cache live solely in this guarded run.
                if(obstacle.AxisEvidence==null)obstacle.AxisEvidence=new VerticalAxisProbeCache(cacheBudget);
                var rawEvidence=obstacle.AxisEvidence.Get(x,y,lower,upper,
                    ()=>ProbeVerticalObstacle(obstacle,x,y,lower,upper));
                var evidence=GwsRoutePlanner.ClassifyVerticalAxis(rawEvidence.Complete,rawEvidence.Intersects,false,matched);
                string identity=obstacle.Source.DisplayName+" / "+obstacle.Name+" ID "+obstacle.Element.Id.Value;
                if(evidence==VerticalAxisEvidence.Blocked)blocked.Add(identity);
                else if(evidence==VerticalAxisEvidence.Unknown)unknown.Add(identity+(matched?" (совпадающая оболочка)":" (нет надёжной геометрии)"));
            }
            if(blocked.Count>0)
            {
                details="пересечение Solid — "+string.Join("; ",blocked.Take(8));
                return VerticalAxisEvidence.Blocked;
            }
            if(unknown.Count>0)
            {
                details="не подтверждена — "+string.Join("; ",unknown.Take(8));
                return VerticalAxisEvidence.Unknown;
            }
            details="нет выявленного пересечения в выбранных препятствиях (ось, без диаметра/зазора)";
            return VerticalAxisEvidence.Clear;
        }

        // Revit API stays inside the original command thread. No Solid or
        // live Revit identity is transferred into the detached route worker.
        VerticalAxisProbe ProbeVerticalObstacle(GwsObstacle obstacle,double x,double y,double lower,double upper)
        {
            EnsureObstacleSolids(obstacle);
            bool complete=obstacle.SolidsComplete&&obstacle.Solids.Count>0;
            bool hit=false;
            try
            {
                var inverse=obstacle.Source.ToHost.Inverse;
                var a=inverse.OfPoint(new XYZ(x,y,lower));var b=inverse.OfPoint(new XYZ(x,y,upper));
                using var line=Line.CreateBound(a,b);
                using var opts=new SolidCurveIntersectionOptions{ResultType=SolidCurveIntersectionMode.CurveSegmentsInside};
                foreach(var solid in obstacle.Solids)
                {
                    checkpoint();
                    try
                    {
                        using var intersection=solid.IntersectWithCurve(line,opts);
                        if(intersection==null){complete=false;continue;}
                        for(int i=0;i<intersection.SegmentCount;i++)
                        {
                            using var segment=intersection.GetCurveSegment(i);
                            if(segment.Length>GeometryTolerance){hit=true;break;}
                        }
                    }
                    catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
                    catch(OperationCanceledException){throw;}
                    catch{complete=false;}
                    if(hit)break;
                }
            }
            catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
            catch(OperationCanceledException){throw;}
            catch{complete=false;}
            return new VerticalAxisProbe(complete,hit);
        }

        // Worker is constructed in a static method whose inputs are detached
        // RoutePoint/RouteObstacle geometry, strings and numbers. It never
        // touches the document, real Revit geometry, progress, or any UI.
        static RoutePlan SearchDetached(RoutePoint start,RoutePoint end,List<RoutePoint> starts,
            List<RoutePoint> ends,List<RouteObstacle> obstacles,double clearance,double limit,Action pump)
        {
            using(var cancel=new CancellationTokenSource())
            {
                var token=cancel.Token;
                var worker=Task.Run(()=>GwsRoutePlanner.FindBestEndpointRoute(start,end,starts,ends,
                    obstacles,clearance,limit,()=>token.IsCancellationRequested),token);
                try
                {
                    while(!worker.IsCompleted)
                    {
                        pump();
                        Thread.Sleep(25);
                    }
                    pump();
                    return worker.GetAwaiter().GetResult();
                }
                finally
                {
                    // Drain cooperative work before returning/rolling back;
                    // a pending task must not outlive this command.
                    if(!worker.IsCompleted)cancel.Cancel();
                    try{worker.GetAwaiter().GetResult();}
                    catch{ /* Original caller/worker exception is propagated above. */ }
                }
            }
        }

        List<GwsSolidItem> CollectSolids(GwsModelSource source, IList<BuiltInCategory> categories,GwsFloorScope scope,bool floor)
        {
            var result = new List<GwsSolidItem>();
            var filter = new ElementMulticategoryFilter(categories);
            foreach (Element element in new FilteredElementCollector(source.Doc)
                .WherePasses(filter).WhereElementIsNotElementType())
            {
                checkpoint();
                BoundingBoxXYZ bb = null;
                try { bb = element.get_BoundingBox(null); } catch { }
                if (bb == null) continue;
                Box bounds = Box.FromBoundingBox(bb, source.ToHost);
                // Slab indexing must include the complete configured search band,
                // even when an auxiliary host level lies below the structural slab.
                double maxSlabZ=scope.Elevation+scope.FloorTolerance+Mm(GwsRoutePlanner.SlabSearchStart(settings.ShaftConnectionMm,settings.ShaftRiseStartMm,
                    settings.UseShaftInitialDrop)+settings.SlabSearchHeightMm);
                // The AR level can be offset from the host level by FloorTolerance;
                // allow that offset in the index, then filter tightly per room.
                if(floor?(bounds.MaxZ<scope.Elevation-2*scope.FloorTolerance||bounds.MinZ>scope.Elevation+2*scope.FloorTolerance):
                    (bounds.MaxZ<scope.Elevation-2*scope.FloorTolerance||bounds.MinZ>maxSlabZ+scope.FloorTolerance))continue;
                List<Solid> solids = GetSolids(element);
                if (solids.Count == 0) continue;
                result.Add(new GwsSolidItem { Element = element, Source = source, Bounds = bounds, Solids = solids });
            }
            return result;
        }

        List<GwsObstacle> CollectObstacles(GwsModelSource source,GwsFloorScope scope,double highestRoute,bool shaftsOnly,HashSet<long> selected=null)
        {
            var categories = new List<BuiltInCategory>();
            if(shaftsOnly)categories.Add(BuiltInCategory.OST_GenericModel);
            else
            {
            if (settings.UseWalls) categories.Add(BuiltInCategory.OST_Walls);
            if (settings.UseStructuralColumns) categories.Add(BuiltInCategory.OST_StructuralColumns);
            if (settings.UseColumns) categories.Add(BuiltInCategory.OST_Columns);
            if (settings.UseGenericModels) categories.Add(BuiltInCategory.OST_GenericModel);
            if (settings.UseSlabsAsObstacles)
            {
                categories.Add(BuiltInCategory.OST_Floors);
                categories.Add(BuiltInCategory.OST_StructuralFoundation);
            }
            }
            if (categories.Count == 0) return new List<GwsObstacle>();
            var result = new List<GwsObstacle>();
            var filter = new ElementMulticategoryFilter(categories);
            foreach (Element element in new FilteredElementCollector(source.Doc)
                .WherePasses(filter).WhereElementIsNotElementType())
            {
                checkpoint();
                bool shaft=IsShaftObstacle(element)||(selected!=null&&selected.Contains(element.Id.Value));
                if(shaftsOnly?!shaft:shaft||!IsConcreteObstacle(element))continue;
                checkpoint();
                BoundingBoxXYZ bb = null;
                try { bb = element.get_BoundingBox(null); } catch { }
                if (bb == null) continue;
                Box bounds = Box.FromBoundingBox(bb, source.ToHost);
                if(bounds.MaxZ<scope.Elevation-scope.FloorTolerance||bounds.MinZ>Math.Max(scope.Upper+scope.FloorTolerance,highestRoute))continue;
                if (bounds.MaxX - bounds.MinX < GeometryTolerance || bounds.MaxY - bounds.MinY < GeometryTolerance) continue;
                result.Add(new GwsObstacle { Bounds = bounds, ModelBounds=bb, Element=element,Source=source,Category = element.Category?.Name ?? "", Name = element.Name, IsShaft=shaft });
            }
            return result;
        }

        static bool IsShaftObstacle(Element element)
        {
            if(element.Category?.Id.Value!=(long)BuiltInCategory.OST_GenericModel)return false;
            var instance=element as FamilyInstance;
            return GwsRoutePlanner.IsShaftName(instance?.Symbol?.Family?.Name,instance?.Symbol?.Name,element.Name);
        }

        bool IsConcreteObstacle(Element element)
        {
            var keywords = (settings.ConcreteKeywords ?? "").Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            var materialNames = new List<string>();
            try
            {
                foreach (ElementId id in element.GetMaterialIds(false))
                    if (element.Document.GetElement(id) is Material material) materialNames.Add(material.Name ?? "");
            }
            catch { }
            if (materialNames.Count > 0)
                return materialNames.Any(name => keywords.Any(k => name.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0));

            BuiltInCategory category = (BuiltInCategory)element.Category.Id.Value;
            if (category == BuiltInCategory.OST_StructuralColumns || category == BuiltInCategory.OST_Columns ||
                category == BuiltInCategory.OST_Floors || category == BuiltInCategory.OST_StructuralFoundation)
                return true;

            if (category == BuiltInCategory.OST_GenericModel)
            {
                string family = "";
                try { family = (element as FamilyInstance)?.Symbol?.Family?.Name ?? element.Name ?? ""; } catch { }
                return family.IndexOf("пилон", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       family.IndexOf("колон", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            return false;
        }

        List<Solid> GetSolids(Element element)=>GetSolids(element,out _);
        List<Solid> GetSolids(Element element,out bool complete)
        {
            var solids = new List<Solid>();
            complete=false;
            try
            {
                var geometry=element.get_Geometry(geometryOptions);
                if(geometry!=null){Flatten(geometry,solids);complete=true;}
            }
            catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
            catch(OperationCanceledException){throw;}
            catch { }
            return solids;
        }

        void EnsureObstacleSolids(GwsObstacle obstacle)
        {
            if(obstacle.Solids!=null)return;
            obstacle.Solids=GetSolids(obstacle.Element,out bool complete);
            obstacle.SolidsComplete=complete;
        }

        void Flatten(GeometryElement geometry, List<Solid> solids)
        {
            if (geometry == null) return;
            foreach (GeometryObject item in geometry)
            {
                checkpoint();
                if (item is Solid solid && solid.Faces.Size > 0 && solid.Volume > 1e-9) solids.Add(solid);
                else if (item is GeometryInstance instance) Flatten(instance.GetInstanceGeometry(), solids);
            }
        }

        static XYZ HostPoint(Element element, GwsModelSource source)
        {
            try
            {
                XYZ local = null;
                if (element.Location is LocationPoint lp) local = lp.Point;
                else if (element.Location is LocationCurve lc && lc.Curve != null) local = lc.Curve.Evaluate(0.5, true);
                if (local == null)
                {
                    BoundingBoxXYZ bb = element.get_BoundingBox(null);
                    if (bb == null) return null;
                    local = bb.Transform.OfPoint((bb.Min + bb.Max) * 0.5);
                }
                return source == null ? local : source.ToHost.OfPoint(local);
            }
            catch { return null; }
        }

        static XYZ UniqueHotWaterPoint(FamilyInstance fixture,GwsModelSource source)
        {
            try
            {
                var points=new List<XYZ>();
                var connectors=fixture.MEPModel?.ConnectorManager?.Connectors;
                if(connectors==null)return null;
                foreach(Connector connector in connectors)
                {
                    try
                    {
                        if(connector.Domain==Domain.DomainPiping&&connector.ConnectorType!=ConnectorType.Logical&&
                            connector.PipeSystemType==Autodesk.Revit.DB.Plumbing.PipeSystemType.DomesticHotWater)
                            points.Add(source.ToHost.OfPoint(connector.Origin));
                    }
                    catch{ }
                }
                return points.Count==1?points[0]:null;
            }
            catch{return null;}
        }

        List<XYZ> FixtureSamples(Element element,GwsModelSource source,GwsRoomIndex rooms,GwsRoomRecord room,XYZ point,XYZ roomPoint)
        {
            var bb=element.get_BoundingBox(null);
            var candidates=new List<XYZ>();
            if(bb==null)return candidates;
            var projection=BoundingFootprint(bb,source.ToHost,Transform.Identity);
            if(projection==null)return candidates;
            candidates.Add(roomPoint);
            candidates.AddRange(projection.Samples().Select(p=>new XYZ(Mm(p.X),Mm(p.Y),point.Z)));
            foreach(double dx in new[]{-250d,-100d,0d,100d,250d})
                foreach(double dy in new[]{-250d,-100d,0d,100d,250d})
                    candidates.Add(new XYZ(point.X+Mm(dx),point.Y+Mm(dy),point.Z));
            return candidates.Where(p=>projection.Contains(new RoutePoint(ToMm(p.X),ToMm(p.Y)))&&
                new XYZ(p.X-point.X,p.Y-point.Y,0).GetLength()<=Mm(500)&&
                rooms.FindAtXY(p,Mm(settings.RoomProbeMm),true).Any(r=>r.LotKey==room.LotKey)).ToList();
        }

        double? FloorAt(GwsSolidIndex index,GwsFloorScope scope,GwsRoomRecord room,XYZ point)
        {
            double top=room.LevelZ+Math.Min(scope.FloorTolerance,Mm(settings.FloorProbeAboveMm));
            double bottom=room.LevelZ-Math.Min(scope.FloorTolerance,Mm(settings.FloorSearchDepthMm));
            return HighestFloorBelow(index,point.X,point.Y,top,bottom,room.Source.Key);
        }

        double? NearbyFloor(GwsSolidIndex floors,GwsFloorScope scope,GwsRoomIndex rooms,GwsRoomRecord room,XYZ point)
        {
            foreach(double radius in new[]{250d,500d,750d,1000d})
            {
                var hits=new List<double>();
                for(int i=0;i<8;i++)
                {
                    double a=i*Math.PI/4;
                    var p=new XYZ(point.X+Mm(radius)*Math.Cos(a),point.Y+Mm(radius)*Math.Sin(a),point.Z);
                    var matches=rooms.FindAtXY(p,Mm(settings.RoomProbeMm));
                    if(matches.Count==0||matches.Any(r=>r.LotKey!=room.LotKey))continue;
                    var z=FloorAt(floors,scope,room,p);
                    if(z.HasValue)hits.Add(z.Value);
                }
                if(hits.Count>0)return hits.Max()-hits.Min()<=Mm(50)?(double?)hits.Max():null;
            }
            return null;
        }

        double? NearbySlab(GwsSolidIndex slabs,GwsRoomIndex rooms,GwsRoomRecord room,Box shaftBounds,XYZ point,double lower,double upper,out string evidence)
        {
            evidence=null;
            double? best=null;
            // Sample outside the actual shaft footprint (opening), rather than
            // only in a 1 m circle around the family insertion point.
            foreach(double radius in new[]{250d,500d,1000d,1500d,2000d,2500d,3000d})
            {
                double d=Mm(radius);
                double[] xs=Enumerable.Range(0,5).Select(i=>shaftBounds.MinX-d+(shaftBounds.MaxX-shaftBounds.MinX+2*d)*i/4).ToArray();
                double[] ys=Enumerable.Range(0,5).Select(i=>shaftBounds.MinY-d+(shaftBounds.MaxY-shaftBounds.MinY+2*d)*i/4).ToArray();
                for(int i=0;i<5;i++)for(int j=0;j<5;j++)
                {
                    if(i!=0&&i!=4&&j!=0&&j!=4)continue;
                    var p=new XYZ(xs[i],ys[j],point.Z);
                    var matches=rooms.FindAtXY(p,Mm(settings.RoomProbeMm));
                    if(!string.Equals(GwsRoutePlanner.SingleLotKey(matches.Select(r=>r.LotKey)),room.LotKey,StringComparison.OrdinalIgnoreCase))continue;
                    var z=NearestSlabUndersideAbove(slabs,p.X,p.Y,lower,upper,out string candidate);
                    if(z.HasValue&&(!best.HasValue||z.Value<best.Value)){best=z;evidence=candidate;}
                }
                // Do not stop at the first ring: a high slab above an opening
                // can coexist with the actual lower slab of the current storey.
            }
            return best;
        }

        double RoutingAngle(List<GwsModelSource> sources,List<GwsShaftResult> shafts,ViewPlan view)
        {
            double sx=0,sy=0;
            foreach(var source in sources)
            foreach(var wall in new FilteredElementCollector(source.Doc).OfClass(typeof(Wall)).Cast<Wall>())
            {
                checkpoint();
                if(!(wall.Location is LocationCurve lc)||!(lc.Curve is Line line))continue;
                var a=source.ToHost.OfPoint(line.GetEndPoint(0));var b=source.ToHost.OfPoint(line.GetEndPoint(1));
                var center=(a+b)*0.5;
                if(!shafts.Any(x=>Math.Abs(center.Z-x.Shaft.FloorZ)<=Mm(1500)&&
                    new XYZ(center.X-x.Shaft.Point.X,center.Y-x.Shaft.Point.Y,0).GetLength()<=Mm(settings.SearchRadiusMm+3000)))continue;
                var d=b-a;double len=new XYZ(d.X,d.Y,0).GetLength();
                if(len<Mm(1000))continue;
                double theta=Math.Atan2(d.Y,d.X),w=Math.Min(len,Mm(6000));
                sx+=w*Math.Cos(4*theta);sy+=w*Math.Sin(4*theta);
            }
            return Math.Abs(sx)+Math.Abs(sy)>GeometryTolerance?Math.Atan2(sy,sx)/4:Math.Atan2(view.RightDirection.Y,view.RightDirection.X);
        }

        static RoutePoint ToRoutePoint(XYZ point,Transform toRoute)
        {
            XYZ p=toRoute.OfPoint(point);
            return new RoutePoint(ToMm(p.X),ToMm(p.Y));
        }

        static RouteFootprint BoundingFootprint(BoundingBoxXYZ bb,Transform toHost,Transform toRoute)
        {
            if(bb==null)return null;
            return RouteFootprint.FromPoints(from x in new[]{bb.Min.X,bb.Max.X}
                from y in new[]{bb.Min.Y,bb.Max.Y} from z in new[]{bb.Min.Z,bb.Max.Z}
                select ToRoutePoint(toHost.OfPoint(bb.Transform.OfPoint(new XYZ(x,y,z))),toRoute));
        }

        static bool SameFamilyType(Element a,Element b)
        {
            var sa=(a as FamilyInstance)?.Symbol;var sb=(b as FamilyInstance)?.Symbol;
            return sa!=null&&sb!=null&&string.Equals(sa.Family?.Name,sb.Family?.Name,StringComparison.OrdinalIgnoreCase)&&
                string.Equals(sa.Name,sb.Name,StringComparison.OrdinalIgnoreCase);
        }

        List<RouteFootprint> SliceObstacles(GwsObstacle obstacle,double z,Transform toRoute)
        {
            if(obstacle.Sections.TryGetValue(z,out var cached))return cached;
            EnsureObstacleSolids(obstacle);
            var result=new List<RouteFootprint>();
            var shaftPoints=new List<RoutePoint>();
            bool unreliable=obstacle.Solids.Count==0||!obstacle.SolidsComplete;
            foreach(var solid in obstacle.Solids)
            {
                checkpoint();
                var points=new List<RoutePoint>();
                try
                {
                    foreach(Face face in solid.Faces)
                    {
                        checkpoint();
                        var mesh=face.Triangulate();
                        for(int i=0;i<mesh.NumTriangles;i++)
                        {
                            if((i&127)==0)checkpoint();
                            var triangle=mesh.get_Triangle(i);
                            var vertices=Enumerable.Range(0,3).Select(k=>obstacle.Source.ToHost.OfPoint(triangle.get_Vertex(k))).ToArray();
                            for(int k=0;k<3;k++)
                            {
                                XYZ a=vertices[k],b=vertices[(k+1)%3];
                                if(Math.Abs(a.Z-z)<=GeometryTolerance)points.Add(ToRoutePoint(a,toRoute));
                                if((a.Z<z&&b.Z>z)||(a.Z>z&&b.Z<z))
                                    points.Add(ToRoutePoint(a+(b-a)*((z-a.Z)/(b.Z-a.Z)),toRoute));
                            }
                        }
                    }
                }
                catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
                catch(OperationCanceledException){throw;}
                catch{points.Clear();unreliable=true;}
                if(obstacle.IsShaft)shaftPoints.AddRange(points);
                else if(points.Count>0)
                {
                    var r=RouteFootprint.FromRect(new RouteRect(points.Min(p=>p.X),points.Min(p=>p.Y),points.Max(p=>p.X),points.Max(p=>p.Y)));
                    if(r!=null)result.Add(r);
                }
            }
            // A successful solid slice that is empty is not a shaft at this
            // elevation. Fallback is reserved for unavailable/failed geometry.
            if(unreliable)
            {
                var fallback=BoundingFootprint(obstacle.ModelBounds,obstacle.Source.ToHost,toRoute);
                if(fallback!=null)
                {
                    if(obstacle.IsShaft)shaftPoints.AddRange(fallback.Points);
                    else result.Add(fallback);
                }
            }
            if(obstacle.IsShaft)
            {
                var footprint=RouteFootprint.FromPoints(shaftPoints);
                if(footprint!=null)result.Add(footprint);
            }
            obstacle.Sections[z]=result;
            return result;
        }

        double? HighestFloorBelow(GwsSolidIndex index, double x, double y, double fromZ, double toZ,string sourceKey)
        {
            double? best = null;
            foreach (GwsSolidItem item in index.Query(x, y))
            {
                checkpoint();
                if (!string.Equals(item.Source.Key,sourceKey,StringComparison.Ordinal)||!item.Bounds.ContainsXY(x, y) || item.Bounds.MaxZ < toZ || item.Bounds.MinZ > fromZ) continue;
                // Extend beyond the actual bounds before intersecting. A clipped ray
                // endpoint inside a thick slab is not an actual top face.
                foreach (var segment in FullVerticalSegments(item,x,y))
                {
                    double high = Math.Max(segment.Item1.Z, segment.Item2.Z);
                    if (GwsRoutePlanner.SurfaceWithinBand(high,toZ,fromZ,GeometryTolerance) &&
                        (!best.HasValue || high > best.Value))
                        best = high;
                }
            }
            return best;
        }

        double? NearestSlabUndersideAbove(GwsSolidIndex index, double x, double y, double fromZ, double toZ,out string evidence)
        {
            evidence=null;
            double? best = null;
            foreach (GwsSolidItem item in index.Query(x, y))
            {
                checkpoint();
                if (!item.Bounds.ContainsXY(x, y) || item.Bounds.MaxZ < fromZ || item.Bounds.MinZ > toZ) continue;
                foreach (var segment in FullVerticalSegments(item,x,y))
                {
                    double low = Math.Min(segment.Item1.Z, segment.Item2.Z);
                    double high = Math.Max(segment.Item1.Z, segment.Item2.Z);
                    // A body already intersecting the start height must not be
                    // skipped in favour of a higher storey; its actual lower face
                    // will make the route height invalid rather than fabricate a slab.
                    if (GwsRoutePlanner.SlabIntersectsBand(low,high,fromZ,toZ,GeometryTolerance) &&
                        (!best.HasValue || low < best.Value))
                    {
                        best=low;
                        evidence=item.Source.DisplayName+" ID "+item.Element.Id.Value+"; проба XY "+ToMm(x).ToString("0")+"/"+ToMm(y).ToString("0");
                    }
                }
            }
            return best;
        }

        List<Tuple<XYZ,XYZ>> FullVerticalSegments(GwsSolidItem item,double x,double y)
        {
            double pad=Mm(100);
            return SolidSegments(item,new XYZ(x,y,item.Bounds.MinZ-pad),new XYZ(x,y,item.Bounds.MaxZ+pad));
        }

        List<Tuple<XYZ, XYZ>> SolidSegments(GwsSolidItem item, XYZ hostA, XYZ hostB)
        {
            var result = new List<Tuple<XYZ, XYZ>>();
            XYZ localA = item.Source.ToHost.Inverse.OfPoint(hostA);
            XYZ localB = item.Source.ToHost.Inverse.OfPoint(hostB);
            if (localA.DistanceTo(localB) < 1e-6) return result;
            Line line;
            try { line = Line.CreateBound(localA, localB); } catch { return result; }
            var options = new SolidCurveIntersectionOptions { ResultType = SolidCurveIntersectionMode.CurveSegmentsInside };
            foreach (Solid solid in item.Solids)
            {
                checkpoint();
                SolidCurveIntersection intersection;
                try { intersection = solid.IntersectWithCurve(line, options); }
                catch { continue; }
                if (intersection == null) continue;
                for (int i = 0; i < intersection.SegmentCount; i++)
                {
                    Curve segment = intersection.GetCurveSegment(i);
                    result.Add(Tuple.Create(
                        item.Source.ToHost.OfPoint(segment.GetEndPoint(0)),
                        item.Source.ToHost.OfPoint(segment.GetEndPoint(1))));
                }
            }
            return result;
        }

        static double Mm(double value) => UnitUtils.ConvertToInternalUnits(value, UnitTypeId.Millimeters);
        static double ToMm(double value) => UnitUtils.ConvertFromInternalUnits(value, UnitTypeId.Millimeters);

        static void CheckCancel(Func<bool> cancel)
        {
            if (cancel()) throw new OperationCanceledException("Расчёт длины ГВС отменён пользователем.");
        }

        sealed class GwsObstacle
        {
            public Box Bounds;
            public BoundingBoxXYZ ModelBounds;
            public Element Element;
            public GwsModelSource Source;
            public List<Solid> Solids;
            public bool SolidsComplete;
            public VerticalAxisProbeCache AxisEvidence;
            public Dictionary<double,List<RouteFootprint>> Sections=new Dictionary<double,List<RouteFootprint>>();
            public string Category, Name;
            public bool IsShaft;
        }
    }

    internal static class GwsShaftResultExtensions
    {
        internal static GwsShaftResult ToResult(this GwsShaft shaft) => new GwsShaftResult { Shaft = shaft };
    }
}
