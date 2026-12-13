using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities
{
    public class MultiBuildOptions
    {
        public bool KeepDz;                  // false — все ведомые на отметке нового участка; true — сохранять разницу отметок в пучке
        public bool Connect = true;          // подключать новые трубы к прежним (отвод / вертикальный участок)
        public double SearchMm = 600;        // на каком расстоянии от конца трубы пучка искать начало нового участка
        public bool HideHint;                // не показывать подсказку при включении

        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "multibuild.ini");

        public static MultiBuildOptions Load()
        {
            var o = new MultiBuildOptions();
            try
            {
                if (!File.Exists(FilePath)) return o;
                foreach (var l in File.ReadAllLines(FilePath))
                {
                    var p = l.Split('\t');
                    if (p.Length < 2) continue;
                    switch (p[0])
                    {
                        case "KeepDz": o.KeepDz = p[1] == "1"; break;
                        case "Connect": o.Connect = p[1] == "1"; break;
                        case "HideHint": o.HideHint = p[1] == "1"; break;
                        case "Search": double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out o.SearchMm); break;
                    }
                }
            }
            catch { }
            return o;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllLines(FilePath, new[]
                {
                    "KeepDz\t" + (KeepDz ? 1 : 0), "Connect\t" + (Connect ? 1 : 0), "HideHint\t" + (HideHint ? 1 : 0),
                    "Search\t" + SearchMm.ToString(CultureInfo.InvariantCulture)
                });
            }
            catch { }
        }
    }

    /// <summary>
    /// «Мультипостроение»: выбран пучок параллельных труб; пользователь чертит продолжение одной из них — обработчик Revit в той же
    /// операции строит остальные параллельно новой трубе, с теми же расстояниями между осями и на отметке нового участка,
    /// подключает их к прежним трубам, и пучок «переезжает» на новые трубы (следующий участок продолжает его).
    /// </summary>
    public sealed class MultiBuildUpdater : IUpdater
    {
        readonly UpdaterId _id;
        public MultiBuildUpdater(UpdaterId id) { _id = id; }

        public void Execute(UpdaterData data)
        {
            try
            {
                if (!ExperimentalMode.Enabled || !MultiBuild.Active || MultiBuild.Replaying) return;
                var doc = data.GetDocument();
                // Snapshot the IDs only. Native drawing may add and/or lengthen a pipe,
                // and an updater can be called several times in one native transaction.
                var added=new HashSet<ElementId>(data.GetAddedElementIds());
                foreach(var id in added.Concat(data.GetModifiedElementIds()).Distinct())
                    try
                    {
                        if(!MultiBuild.Active)break;
                        if(doc.GetElement(id) is Pipe p)MultiBuild.OnPipeChanged(doc,p,added.Contains(id));
                    }
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                    catch (Exception ex) { MultiBuild.Fail(ex.Message); CrashLog.Write(ex, "мультипостроение"); }
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
            catch (Exception ex) { MultiBuild.Fail(ex.Message); CrashLog.Write(ex, "мультипостроение"); }
        }

        public UpdaterId GetUpdaterId() => _id;
        public ChangePriority GetChangePriority() => ChangePriority.MEPAccessoriesFittingsSegmentsWires;
        public string GetUpdaterName() => "ВКиПТ: мультипостроение";
        public string GetAdditionalInformation() => "Строит параллельные трубы пучка вслед за начерченной (плагин «ВКиПТ Утилиты»; необязательно для открытия модели).";
    }

    public static class MultiBuild
    {
        static readonly Guid UpdaterGuid = new Guid("3E9A5C17-6B2D-4E80-A4F1-7C0D8B2E6A95");
        public static bool Active { get; private set; }
        public static int Built;                         // сколько труб достроено за сеанс
        static List<ElementId> _bundle = new List<ElementId>();
        static int _docIdentity;
        static string _pendingFailure;
        static bool _building;
        static List<ElementId> _previousBundle = new List<ElementId>();
        static List<BundleMember> _members=new List<BundleMember>();
        static List<BundleMember> _previousMembers=new List<BundleMember>();
        static bool _needsCheck,_tentative;
        static UpdaterId _registeredId;
        static ElementId _deferredId;
        static string _deferredUnique;
        static XYZ _deferredA,_deferredB;
        static bool _deferredAmbiguous;
        internal static bool Replaying{get;private set;}
        static void ClearDeferred()
        {
            _deferredId=null;_deferredUnique=null;_deferredA=_deferredB=null;
            _deferredAmbiguous=false;
        }
        static void Defer(Pipe n,XYZ a,XYZ b)
        {
            if(_deferredId!=null&&(_deferredId!=n.Id||_deferredUnique!=n.UniqueId))
            { _deferredAmbiguous=true;return; }
            _deferredId=n.Id;_deferredUnique=n.UniqueId;_deferredA=a;_deferredB=b;
        }

        sealed class BundleMember
        {
            public ElementId Id,Type,System;
            public string Unique;
            public XYZ A,B;
            public bool FreeA,FreeB;
            public double Diameter;
        }
        static ElementId SystemType(Pipe p)=>p.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId()??ElementId.InvalidElementId;
        static BundleMember Capture(Pipe p)
        {
            var line=LineOf(p);
            if(line==null)throw new InvalidOperationException("Не найдена прямая ось ID "+p.Id.Value);
            var a=line.GetEndPoint(0);var b=line.GetEndPoint(1);
            var ca=Nearest(p,a);var cb=Nearest(p,b);
            if(ca==null||cb==null)throw new InvalidOperationException("Не найдены коннекторы ID "+p.Id.Value);
            return new BundleMember{Id=p.Id,Unique=p.UniqueId,A=a,B=b,Type=p.GetTypeId(),System=SystemType(p),
                Diameter=p.Diameter,FreeA=!ca.IsConnected,FreeB=!cb.IsConnected};
        }
        static Pipe Resolve(Document doc,BundleMember member)
        {
            var p=doc.GetElement(member.Id) as Pipe;
            return p!=null&&p.IsValidObject&&p.UniqueId==member.Unique&&LineOf(p)!=null?p:null;
        }
        static bool AllPresent(Document doc,List<BundleMember> members)=>members.Count>=2&&members.All(m=>Resolve(doc,m)!=null);
        static void RestorePreviousIfRolledBack(Document doc)
        {
            // Previous members are a rollback checkpoint, not a way to silently
            // substitute a different bundle after arbitrary edits/deletions.
            if(!_tentative||AllPresent(doc,_members)||!AllPresent(doc,_previousMembers))return;
            var previousIds=new HashSet<ElementId>(_previousBundle);
            if(_members.Any(m=>!previousIds.Contains(m.Id)&&Resolve(doc,m)!=null))return;
            _members=new List<BundleMember>(_previousMembers);
            _bundle=new List<ElementId>(_previousBundle);
            _tentative=false;
            L("RESTORE previous complete bundle after rollback: "+string.Join(",",_bundle.Select(x=>x.Value)));
        }
        static bool Extension(BundleMember m,Pipe p,XYZ a,XYZ b,double tol,double min,out XYZ far,out XYZ oldEnd,out XYZ newEnd)
        {
            far=oldEnd=newEnd=null;
            if(p.GetTypeId()!=m.Type||SystemType(p)!=m.System||Math.Abs(p.Diameter-m.Diameter)>U.Mm(0.01))return false;
            if(!MultiBuildGeometry.TryExtension(Point(m.A),Point(m.B),Point(a),Point(b),tol,min,out bool atB,out var end)||
                !(atB?m.FreeB:m.FreeA))return false;
            far=atB?m.A:m.B;oldEnd=atB?m.B:m.A;newEnd=Xyz(end);
            return true;
        }

        static UpdaterId Id(UIApplication app) => new UpdaterId(app.ActiveAddInId, UpdaterGuid);

        public static void UpdateButton()
        {
            try { (AppDomain.CurrentDomain.GetData("VKiPT.MultiBuildButton") as Action<bool>)?.Invoke(Active); } catch { }
        }

        static Line LineOf(Pipe p) => (p.Location as LocationCurve)?.Curve as Line;
        static XYZ Flat(XYZ v) => new XYZ(v.X, v.Y, 0);
        static double Dot2(XYZ a, XYZ b) => a.X * b.X + a.Y * b.Y;

        /// <summary>Включить: пучок — параллельные в плане невертикальные трубы (не меньше двух).</summary>
        public static string Start(UIApplication app, Document doc, IEnumerable<ElementId> ids)
        {
            if(!ExperimentalMode.Enabled)return "Переключите ленту в режим «Тест».";
            var selected = ids.Distinct().Select(doc.GetElement).OfType<Pipe>().ToList();
            var pipes = selected.Where(p => LineOf(p) != null && Flat(LineOf(p).Direction).GetLength() > 0.05).ToList();
            if (pipes.Count != selected.Count) return "Все выбранные трубы должны быть прямыми и невертикальными.";
            if (pipes.Count < 2) return "Выберите пучок: не меньше двух горизонтальных труб.";
            var d0 = Flat(LineOf(pipes[0]).Direction).Normalize();
            if (pipes.Any(p => Math.Abs(Dot2(Flat(LineOf(p).Direction).Normalize(), d0)) < 0.999999))
                return "Трубы пучка должны быть параллельны друг другу в плане.";
            var initial=pipes.Select(Capture).ToList();
            Stop(app);
            _members=initial;
            _bundle = pipes.Select(p => p.Id).ToList();
            _docIdentity = doc.GetHashCode();
            _pendingFailure = null;
            Built = 0;
            var id = Id(app);
            try
            {
                if(UpdaterRegistry.IsUpdaterRegistered(id))UpdaterRegistry.UnregisterUpdater(id);
                UpdaterRegistry.RegisterUpdater(new MultiBuildUpdater(id),doc,true);
                _registeredId=id;
                var filter=new ElementCategoryFilter(BuiltInCategory.OST_PipeCurves);
                UpdaterRegistry.AddTrigger(id,doc,filter,Element.GetChangeTypeElementAddition());
                UpdaterRegistry.AddTrigger(id,doc,filter,Element.GetChangeTypeGeometry());
            }
            catch { Stop(app);throw; }
            Active = true;
            _log.Clear();
            try{File.Delete(LogPath);}catch{}
            L("START core="+VersionInfo.Version+"; mode=Test; bundle="+string.Join(",",_bundle.Select(x=>x.Value)));
            foreach(var m in _members)L($"Source ID {m.Id.Value}: {P(m.A)} -> {P(m.B)}; free={m.FreeA}/{m.FreeB}");
            FlushLog();
            UpdateButton();
            return null;
        }

        public static void Stop(UIApplication app)
        {
            try
            {
                var id=_registeredId??Id(app);
                if(UpdaterRegistry.IsUpdaterRegistered(id))UpdaterRegistry.UnregisterUpdater(id);
            }
            catch(Exception ex){L("Unregister: "+ex.Message);FlushLog();}
            _registeredId=null;
            Active = false;
            _bundle = new List<ElementId>();
            _previousBundle.Clear();
            _members.Clear();_previousMembers.Clear();
            _needsCheck=_tentative=false;
            ClearDeferred();
            _pendingFailure = null;
            UpdateButton();
        }

        public static int BundleCount => _bundle.Count;

        static Connector Nearest(Pipe p, XYZ pt)
        {
            Connector best = null; double d = double.MaxValue;
            foreach (Connector c in p.ConnectorManager.Connectors)
            {
                if (c.ConnectorType != ConnectorType.End) continue;
                double x = c.Origin.DistanceTo(pt);
                if (x < d) { d = x; best = c; }
            }
            return best;
        }

        static string LogPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "multibuild_log.txt");
        static readonly List<string> _log = new List<string>();
        static void L(string s) => _log.Add(s);
        static string P(XYZ p) => p == null ? "—" : $"({U.ToMm(p.X):0},{U.ToMm(p.Y):0},{U.ToMm(p.Z):0})";
        static void FlushLog()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath));
                if(File.Exists(LogPath)&&new FileInfo(LogPath).Length>1024*1024)File.Delete(LogPath);
                if(_log.Count>0)File.AppendAllLines(LogPath,_log.Select(x=>DateTime.Now.ToString("HH:mm:ss.fff")+" "+x));
            }
            catch { }
            _log.Clear();
        }

        /// <summary>
        /// Ведущая труба пучка — по соединению: от новой трубы через соединительные детали (до 3 переходов) к трубе пучка.
        /// Возвращает трубу пучка, её соединитель у стыка и соединитель новой трубы со стороны стыка.
        /// </summary>
        static Pipe LeadByConnection(Pipe n, HashSet<ElementId> bundle, out Connector leadEnd, out Connector newEnd)
        {
            leadEnd = null; newEnd = null;
            Pipe match=null;
            foreach (Connector c0 in n.ConnectorManager.Connectors)
            {
                if (c0.ConnectorType != ConnectorType.End || !c0.IsConnected) continue;
                var seen = new HashSet<ElementId> { n.Id };
                var front = new List<Connector> { c0 };
                for (int hop = 0; hop < 4 && front.Count > 0; hop++)
                {
                    var next = new List<Connector>();
                    foreach (var c in front)
                        foreach (Connector r in c.AllRefs)
                        {
                            var ow = r.Owner;
                            if (ow == null || ow is MEPSystem || r.ConnectorType != ConnectorType.End || !c.IsConnectedTo(r) || !seen.Add(ow.Id)) continue;
                            if (ow is Pipe bp && bundle.Contains(bp.Id))
                            {
                                if(match!=null&&(match.Id!=bp.Id||leadEnd.Id!=r.Id||newEnd.Id!=c0.Id))
                                    throw new InvalidOperationException("Новая труба соединяет несколько концов пучка; автоматическое продолжение неоднозначно.");
                                match=bp;leadEnd=r;newEnd=c0;
                                continue;
                            }
                            if (ow is FamilyInstance fi && fi.Category?.Id.Value == (long)BuiltInCategory.OST_PipeFitting && fi.MEPModel?.ConnectorManager != null &&
                                fi.MEPModel.ConnectorManager.Connectors.Cast<Connector>().Count(x => x.ConnectorType == ConnectorType.End) == 2)
                                foreach (Connector oc in fi.MEPModel.ConnectorManager.Connectors)
                                    if (oc.Id != r.Id && oc.IsConnected && oc.ConnectorType == ConnectorType.End) next.Add(oc);
                        }
                    front = next;
                }
            }
            return match;
        }

        internal static void Fail(string reason)
        {
            Active=false;
            _pendingFailure=reason;
            L("STOP: "+reason);FlushLog();
        }

        // Called from the existing Loader Idling callback, never from IUpdater.
        internal static void ReportPendingFailure(UIApplication app)
        {
            if(Active)
            {
                var doc=app.ActiveUIDocument?.Document;
                if(doc==null||doc.GetHashCode()!=_docIdentity||!ExperimentalMode.Enabled)
                {
                    Stop(app);return;
                }
                if(_needsCheck||_tentative)
                {
                    if(doc.IsModifiable)return;
                    RestorePreviousIfRolledBack(doc);
                    if(_needsCheck)ReplayDeferred(doc);
                    if(Active&&!AllPresent(doc,_members))
                    {
                        var missing=_members.Where(m=>Resolve(doc,m)==null).Select(m=>m.Id.Value);
                        Fail("После завершения операции Revit недоступны трубы пучка: "+string.Join(", ",missing)+
                            ". Безопасная замена ведущей не определена.");
                    }
                    _needsCheck=_tentative=false;
                    FlushLog();
                }
            }
            string reason=_pendingFailure;
            if(reason==null)return;
            Stop(app);
            TaskDialog.Show("Мультипостроение — остановлено",
                "Не удалось корректно достроить весь пучок. Созданные инструментом участки отменены; начерченная вручную труба остаётся. "+
                "Проверьте длину участка, отметки и типы фитингов. Для продолжения снова выберите полный пучок.\n\n"+reason+
                "\n\nЖурнал: "+LogPath);
        }

        // Deferred bends and exceptional missing-ID recovery run outside DMU.
        // Direct extension remains in the original native undo step.
        static void ReplayDeferred(Document doc)
        {
            if(_deferredAmbiguous)
            {
                ClearDeferred();
                Fail("Несколько отложенных участков; нельзя однозначно определить продолжение. Повторно выберите пучок.");
                return;
            }
            if(_deferredId==null)return;
            var id=_deferredId;var uid=_deferredUnique;var a=_deferredA;var b=_deferredB;
            ClearDeferred();
            var n=doc.GetElement(id) as Pipe;
            if(n==null||!n.IsValidObject||n.UniqueId!=uid||LineOf(n)==null)
            {L("DROP deferred candidate "+id.Value+": not committed or deleted");return;}
            var line=LineOf(n);double tol=U.Mm(1);
            var p=line.GetEndPoint(0);var q=line.GetEndPoint(1);
            if(!((p.DistanceTo(a)<=tol&&q.DistanceTo(b)<=tol)||(p.DistanceTo(b)<=tol&&q.DistanceTo(a)<=tol)))
            {Fail("Отложенный участок изменён после создания; повторно выберите пучок.");return;}
            if(doc.IsReadOnly){Fail("Модель недоступна для записи.");return;}
            var beforeMembers=new List<BundleMember>(_members);
            var beforePrevious=new List<BundleMember>(_previousMembers);
            var beforeBundle=new List<ElementId>(_bundle);
            var beforePreviousBundle=new List<ElementId>(_previousBundle);
            int beforeBuilt=Built;
            bool beforeTentative=_tentative;
            Replaying=true;
            bool committed=false;
            try
            {
                using(var tx=new Transaction(doc,"Мультипостроение — достройка пучка"))
                {
                    Require(tx.Start()==TransactionStatus.Started,"Не удалось открыть транзакцию восстановления.");
                    // No distance-only association on a delayed callback.
                    OnPipeChanged(doc,n,true,false);
                    if(Active&&Built>beforeBuilt)
                    {
                        committed=tx.Commit()==TransactionStatus.Committed;
                        Require(committed,"Revit не подтвердил восстановление пучка.");
                    }
                    else tx.RollBack();
                }
                if(committed)L("RECOVERED committed candidate "+id.Value);
                else if(Active)Fail("Не подтверждена связь отложенного участка с исходным пучком. Повторно выберите пучок.");
            }
            catch(Exception ex)
            {
                Fail("Восстановление: "+ex.Message);
                CrashLog.Write(ex,"мультипостроение: восстановление");
            }
            finally
            {
                if(!committed)
                {
                    _members=beforeMembers;_previousMembers=beforePrevious;
                    _bundle=beforeBundle;_previousBundle=beforePreviousBundle;
                    Built=beforeBuilt;_tentative=beforeTentative;
                }
                Replaying=false;ClearDeferred();FlushLog();
            }
        }

        static MultiBuildGeometry.Point Point(XYZ p)=>new MultiBuildGeometry.Point(p.X,p.Y,p.Z);
        static XYZ Xyz(MultiBuildGeometry.Point p)=>new XYZ(p.X,p.Y,p.Z);
        static bool OnAxis(XYZ p,XYZ a,XYZ b,double tol)=>MultiBuildGeometry.OnAxis(Point(p),Point(a),Point(b),tol);
        static void Require(bool ok,string reason){if(!ok)throw new InvalidOperationException(reason);}
        static bool Connected(Connector c,Connector other)=>c!=null&&other!=null&&c.IsConnectedTo(other);

        sealed class Follower
        {
            public Pipe Pipe;
            public XYZ Far,OldEnd,Corner,Start,End;
            public bool EndFirst,DirectExtend;
            public ElementId System,Level,Type;
            public double Diameter;
            public Pipe NewPipe,Vertical;
            public List<ElementId> JoinIds=new List<ElementId>();
            public List<Tuple<ElementId,int,XYZ>> FarRefs=new List<Tuple<ElementId,int,XYZ>>();
        }

        static List<Tuple<ElementId,int,XYZ>> PhysicalRefs(Connector c)
        {
            var result=new List<Tuple<ElementId,int,XYZ>>();
            if(c==null)return result;
            foreach(Connector r in c.AllRefs)
                if(r.Owner!=null&&r.Owner.Id!=c.Owner.Id&&r.ConnectorType==ConnectorType.End&&c.IsConnectedTo(r))
                    result.Add(Tuple.Create(r.Owner.Id,r.Id,r.Origin));
            return result;
        }

        static void CopyPipeProperties(Document doc,Pipe source,Pipe target,double diameter)
        {
            var dp=target.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM);
            if(Math.Abs(target.Diameter-diameter)>U.Mm(0.01))
                Require(dp!=null&&!dp.IsReadOnly&&dp.Set(diameter),"Не удалось сохранить диаметр.");
            if(doc.IsWorkshared&&source.WorksetId!=target.WorksetId)
            {
                var p=target.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM);
                Require(p!=null&&!p.IsReadOnly&&p.Set(source.WorksetId.IntegerValue),"Не удалось сохранить рабочий набор.");
            }
            Require(Math.Abs(target.Diameter-diameter)<=U.Mm(0.01),"Диаметр новой трубы изменился.");
        }

        static void AddElbow(Document doc,Follower f,Connector a,Connector b)
        {
            Require(a!=null&&b!=null&&!a.IsConnected&&!b.IsConnected,"Коннектор отвода занят.");
            var fit=doc.Create.NewElbowFitting(a,b);
            Require(fit!=null,"Revit не создал отвод.");
            f.JoinIds.Add(fit.Id);
            doc.Regenerate();
        }

        static bool HasPath(Pipe first,Pipe last,IEnumerable<ElementId> allowed)
        {
            var permitted=new HashSet<ElementId>(allowed){first.Id,last.Id};
            var visited=new HashSet<ElementId>();
            var queue=new Queue<Element>();queue.Enqueue(first);
            while(queue.Count>0)
            {
                var e=queue.Dequeue();if(!visited.Add(e.Id))continue;
                if(e.Id==last.Id)return true;
                var cm=e is Pipe p?p.ConnectorManager:(e as FamilyInstance)?.MEPModel?.ConnectorManager;
                if(cm==null)continue;
                foreach(Connector c in cm.Connectors)
                    if(c.ConnectorType==ConnectorType.End&&c.IsConnected)
                        foreach(Connector r in c.AllRefs)
                            if(r.Owner!=null&&r.ConnectorType==ConnectorType.End&&permitted.Contains(r.Owner.Id)&&c.IsConnectedTo(r))
                                queue.Enqueue(r.Owner);
            }
            return false;
        }

        internal static void OnPipeChanged(Document doc,Pipe n,bool added,bool allowProximity=true)
        {
            if(!Active||_building||doc.GetHashCode()!=_docIdentity||!n.IsValidObject)return;
            var nl=LineOf(n);if(nl==null)return;
            XYZ a=nl.GetEndPoint(0),b=nl.GetEndPoint(1);
            if(Flat(b-a).GetLength()<U.Mm(20))return;
            var member=_members.FirstOrDefault(m=>m.Id==n.Id&&m.Unique==n.UniqueId);
            if(!added&&member==null)return;
            if(added&&member!=null)return; // our own added pipes / repeated notification
            if(!Replaying&&_deferredId!=null)
            {
                if(n.Id==_deferredId)return;
                if(added&&LeadByConnection(n,new HashSet<ElementId>{_deferredId},out var ignoredLead,out var ignoredNew)!=null)
                { _deferredAmbiguous=true;L("DEFER multiple chained candidates; safe stop"); }
                return;
            }
            RestorePreviousIfRolledBack(doc);
            member=_members.FirstOrDefault(m=>m.Id==n.Id&&m.Unique==n.UniqueId);
            if(!added&&member==null)return;
            var bundle=_members.Select(m=>Resolve(doc,m)).Where(p=>p!=null).ToList();
            var missing=_members.Where(m=>Resolve(doc,m)==null).ToList();
            var o=MultiBuildOptions.Load();
            double min=Math.Max(U.Mm(30),doc.Application.ShortCurveTolerance*2),tol=U.Mm(1);
            Pipe lead=null;
            ElementId leadId=null;
            XYZ le=null,ns=null,lf=null,neEnd=null;
            bool extended=false;
            // Accept the two forms of a native collinear continuation: same ID
            // lengthened, or exactly one former member replaced with a longer pipe.
            var oldMember=member??(added&&missing.Count==1?missing[0]:null);
            if(oldMember!=null&&Extension(oldMember,n,a,b,tol,min,out lf,out le,out neEnd))
            {
                extended=true;leadId=oldMember.Id;ns=le;
                L($"EXTENSION old={oldMember.Id.Value} current={n.Id.Value}: {P(ns)} -> {P(neEnd)}");
            }
            else if(!added)return; // trim, diameter change, fitting adjustment etc.
            if(missing.Count>(extended&&member==null?1:0)||_members.Count<2)
            {
                // In DMU the native transaction may still replace elements. Do not
                // permanently stop or truncate the bundle on this transient state.
                _needsCheck=true;
                Defer(n,a,b);
                L("DEFER missing="+string.Join(",",missing.Select(m=>m.Id.Value))+" candidate="+n.Id.Value);
                FlushLog();return;
            }
            L($"{(added?"ADD":"MODIFY")} ID {n.Id.Value}: {P(a)} → {P(b)}; пучок: {string.Join(", ",_bundle.Select(x=>x.Value))}");
            if(!extended)
            {
                lead=LeadByConnection(n,new HashSet<ElementId>(_bundle),out var lc,out var nc);
                if(lead!=null)
                {
                    var line=LineOf(lead);
                    le=lc.Origin.DistanceTo(line.GetEndPoint(0))<=lc.Origin.DistanceTo(line.GetEndPoint(1))?line.GetEndPoint(0):line.GetEndPoint(1);
                    ns=nc.Origin.DistanceTo(a)<=nc.Origin.DistanceTo(b)?a:b;
                    L($"Ведущая по соединению: {lead.Id.Value}");
                }
                else
                {
                    if(!allowProximity){L("Delayed candidate has no confirmed physical connection.");return;}
                    // Proximity is permitted only for free connectors, never for a pipe connected to an unrelated network.
                    if(n.ConnectorManager.Connectors.Cast<Connector>().Any(c=>c.ConnectorType==ConnectorType.End&&c.IsConnected))
                    {L("Нет физической связи с пучком; новая труба подключена к другой сети.");FlushLog();return;}
                    var choices=new List<Tuple<double,Pipe,XYZ,XYZ>>();
                    double search=U.Mm(Math.Max(50,Math.Min(5000,double.IsNaN(o.SearchMm)?600:o.SearchMm)));
                    foreach(var p in bundle)
                    {
                        var line=LineOf(p);
                        foreach(var pe in new[]{line.GetEndPoint(0),line.GetEndPoint(1)})
                        {
                            var connector=Nearest(p,pe);
                            if(connector==null||connector.IsConnected)continue;
                            foreach(var ne in new[]{a,b})
                            {
                                double dist=pe.DistanceTo(ne);
                                if(dist<=search)choices.Add(Tuple.Create(dist,p,pe,ne));
                            }
                        }
                    }
                    var ordered=choices.OrderBy(x=>x.Item1).ToList();
                    if(ordered.Count==0){L("Нет свободного конца пучка в радиусе поиска.");FlushLog();return;}
                    if(ordered.Count>1&&ordered[1].Item1-ordered[0].Item1<U.Mm(10))
                    {L("Неоднозначный выбор ведущей.");Fail("Не удалось однозначно определить ведущую трубу.");FlushLog();return;}
                    lead=ordered[0].Item2;le=ordered[0].Item3;ns=ordered[0].Item4;
                    L($"Ведущая по близости: {lead.Id.Value}");
                }
    
                    neEnd=ns.IsAlmostEqualTo(a)?b:a;
                var ll=LineOf(lead);
                lf=le.IsAlmostEqualTo(ll.GetEndPoint(0))?ll.GetEndPoint(1):ll.GetEndPoint(0);
                leadId=lead.Id;
            }
            _needsCheck=false;
            ClearDeferred();
            XYZ d0=Flat(le-lf).Normalize();
            var plans=new List<Follower>();
            List<BundleMember> nextMembers=null;
            _building=true;
            string stage="расчёт геометрии";
            try
            {
                // Plan every follower before touching the document.
                foreach(var f in bundle.Where(p=>p.Id!=leadId&&p.Id!=n.Id))
                {
                    var fl=LineOf(f);XYZ f0=fl.GetEndPoint(0),f1=fl.GetEndPoint(1);
                    bool first=Dot2(f0,d0)>Dot2(f1,d0);
                    XYZ fe=first?f0:f1,fo=first?f1:f0;
                    var cf=Nearest(f,fe);var far=Nearest(f,fo);
                    Require(cf!=null&&far!=null,$"ID {f.Id.Value}: не найдены коннекторы.");
                    if(o.Connect)Require(!f.Pinned&&f.GroupId==ElementId.InvalidElementId&&!cf.IsConnected,
                        $"ID {f.Id.Value}: конец занят либо труба закреплена/в группе.");
                    var g=MultiBuildGeometry.Calculate(Point(lf),Point(le),Point(ns),Point(neEnd),Point(fo),Point(fe),
                        o.KeepDz,min,U.Mm(Math.Max(50,Math.Min(5000,double.IsNaN(o.SearchMm)?600:o.SearchMm)))+U.Mm(1500),true,o.Connect);
                    var plan=new Follower{Pipe=f,Far=fo,OldEnd=fe,Corner=Xyz(g.Corner),Start=Xyz(g.Start),End=Xyz(g.End),EndFirst=first,
                        System=f.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId()??ElementId.InvalidElementId,
                        Level=f.ReferenceLevel?.Id??n.ReferenceLevel?.Id??ElementId.InvalidElementId,
                        Type=f.GetTypeId(),Diameter=f.Diameter,FarRefs=PhysicalRefs(far)};
                    Require(plan.System!=ElementId.InvalidElementId&&plan.Level!=ElementId.InvalidElementId,"Не определены система или уровень ведомой трубы.");
                    if(o.Connect&&Math.Abs(plan.Corner.Z-plan.Start.Z)>tol)
                        Require(Math.Abs(plan.Corner.Z-plan.Start.Z)>=min,"Перепад отметок слишком мал для вертикального участка без перекоса.");
                    if(o.Connect&&plan.Corner.DistanceTo(plan.Start)<=tol&&
                        (plan.Corner-plan.Far).Normalize().DotProduct((plan.End-plan.Start).Normalize())>0.999999&&
                        OnAxis(plan.End,plan.Far,plan.OldEnd,tol))
                    {
                        // Native Revit can merge coincident collinear pipes and invalidate
                        // the just-created ID. Extend the existing pipe instead.
                        Require((plan.End-plan.OldEnd).DotProduct((plan.OldEnd-plan.Far).Normalize())>=min,
                            "Прямое продолжение ведомой слишком короткое.");
                        plan.DirectExtend=true;
                    }
                    plans.Add(plan);
                    L($"План ID {f.Id.Value}: смещение {U.ToMm(g.Offset):0}; угол {P(plan.Corner)}; новая {P(plan.Start)} → {P(plan.End)}");
                }

                // Create new cross-element dependencies outside dynamic update.
                if(!Replaying&&o.Connect&&plans.Any(p=>!p.DirectExtend))
                {
                    if(lead==null)throw new InvalidOperationException("Для поворота нужна подтверждённая физическая связь с ведущей трубой.");
                    _needsCheck=true;
                    Defer(n,a,b);
                    L("DEFER fitting: "+n.Id.Value+"; build after native transaction");
                    return;
                }
                // A failed fitting rolls back all followers.
                using(var tx=new SubTransaction(doc))
                {
                    Require(tx.Start()==TransactionStatus.Started,"Не открылась под-транзакция.");
                    try
                    {
                        foreach(var f in plans)
                        {
                            stage="ID "+f.Pipe.Id.Value+": изменение исходной оси / прямое продолжение";
                            if(f.DirectExtend)
                            {
                                (f.Pipe.Location as LocationCurve).Curve=f.EndFirst?Line.CreateBound(f.End,f.Far):Line.CreateBound(f.Far,f.End);
                                f.NewPipe=f.Pipe;
                                doc.Regenerate();
                                L("EXTEND follower in place ID "+f.Pipe.Id.Value);
                                continue;
                            }
                            stage="ID "+f.Pipe.Id.Value+": создание новой трубы";
                            f.NewPipe=Pipe.Create(doc,f.System,f.Type,f.Level,f.Start,f.End);
                            stage="ID "+f.Pipe.Id.Value+": перенос диаметра и рабочего набора";
                            CopyPipeProperties(doc,f.Pipe,f.NewPipe,f.Diameter);
                            if(!o.Connect)continue;
                            stage="ID "+f.Pipe.Id.Value+": подрезка или удлинение до поворота";
                            (f.Pipe.Location as LocationCurve).Curve=f.EndFirst?Line.CreateBound(f.Corner,f.Far):Line.CreateBound(f.Far,f.Corner);
                            doc.Regenerate();
                            var cf=Nearest(f.Pipe,f.Corner);var cn=Nearest(f.NewPipe,f.Start);
                            Require(cf!=null&&cn!=null&&!cf.IsConnected&&!cn.IsConnected,"Конец ведомой занят после изменения геометрии.");
                            if(Math.Abs(f.Corner.Z-f.Start.Z)<=tol)
                            {
                                var oldDirection=(f.Corner-f.Far).Normalize();
                                var newDirection=(f.End-f.Start).Normalize();
                                if(oldDirection.DotProduct(newDirection)>0.999999)
                                {
                                    // A direct connection avoids forcing a union into a zero-length gap.
                                    cf.ConnectTo(cn);
                                    doc.Regenerate();
                                    Require(Connected(Nearest(f.Pipe,f.Corner),Nearest(f.NewPipe,f.Start)),
                                        "Не удалось соединить прямое продолжение.");
                                }
                                else {stage="ID "+f.Pipe.Id.Value+": создание отвода";AddElbow(doc,f,cf,cn);}
                            }
                            else
                            {
                                f.Vertical=Pipe.Create(doc,f.System,f.Type,f.Level,f.Corner,f.Start);
                                CopyPipeProperties(doc,f.Pipe,f.Vertical,f.Diameter);
                                doc.Regenerate();
                                AddElbow(doc,f,Nearest(f.Pipe,f.Corner),Nearest(f.Vertical,f.Corner));
                                AddElbow(doc,f,Nearest(f.Vertical,f.Start),Nearest(f.NewPipe,f.Start));
                            }
                        }
                        doc.Regenerate();
                        foreach(var f in plans)
                        {
                            stage="ID "+f.Pipe.Id.Value+": проверка геометрии и соединений";
                            var line=LineOf(f.NewPipe);
                            Require(line!=null&&OnAxis(line.GetEndPoint(0),f.Start,f.End,tol)&&OnAxis(line.GetEndPoint(1),f.Start,f.End,tol),
                                $"ID {f.Pipe.Id.Value}: фитинг исказил ось новой трубы.");
                            Require(Nearest(f.NewPipe,f.End).Origin.DistanceTo(f.End)<=tol,"Фитинг сместил дальний конец новой трубы.");
                            Require(Math.Abs(f.NewPipe.Diameter-f.Diameter)<=U.Mm(0.01),"Изменился диаметр ведомой.");
                            if(o.Connect)
                            {
                                var oldLine=LineOf(f.Pipe);
                                Require(oldLine!=null&&OnAxis(oldLine.GetEndPoint(0),f.Far,f.Corner,tol)&&OnAxis(oldLine.GetEndPoint(1),f.Far,f.Corner,tol),
                                    "Фитинг исказил исходную ось.");
                                var far=Nearest(f.Pipe,f.Far);
                                Require(far!=null&&far.Origin.DistanceTo(f.Far)<=tol,"Сместился дальний конец исходной трубы.");
                                var refs=PhysicalRefs(far);
                                Require(refs.Count==f.FarRefs.Count&&f.FarRefs.All(x=>refs.Any(y=>x.Item1==y.Item1&&x.Item2==y.Item2&&x.Item3.DistanceTo(y.Item3)<=tol)),
                                    "Изменилось исходное подключение.");
                                var allowed=f.JoinIds.Concat(f.Vertical==null?new ElementId[0]:new[]{f.Vertical.Id});
                                Require(f.DirectExtend||HasPath(f.Pipe,f.NewPipe,allowed),"Не подтверждено подключение новой трубы.");
                            }
                        }
                        Require(Nearest(n,a).Origin.DistanceTo(a)<=tol&&Nearest(n,b).Origin.DistanceTo(b)<=tol,
                            "Изменилась начерченная ведущая труба.");
                        Require(plans.Count+1==_members.Count,"Неполный пучок.");
                        nextMembers=new List<BundleMember>{Capture(n)};
                        nextMembers.AddRange(plans.Select(f=>Capture(f.NewPipe)));
                        Require(tx.Commit()==TransactionStatus.Committed,"Revit не подтвердил построение.");
                    }
                    catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
                    catch
                    {
                        if(tx.GetStatus()==TransactionStatus.Started&&tx.RollBack()!=TransactionStatus.RolledBack)
                            throw new InvalidOperationException("Revit не подтвердил откат под-транзакции.");
                        throw;
                    }
                }
                _previousBundle=new List<ElementId>(_bundle);
                _previousMembers=new List<BundleMember>(_members);
                _members=nextMembers;
                _bundle=_members.Select(m=>m.Id).ToList();
                _tentative=true;
                Built+=plans.Count;
                L($"SUCCESS: пучок {string.Join(", ",_bundle.Select(id=>id.Value))}");
            }
            catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
            catch(Exception ex)
            {
                L("ROLLBACK: "+stage+" | "+ex.ToString());
                Fail(stage+": "+ex.Message);
                CrashLog.Write(ex,"мультипостроение: весь пучок");
            }
            finally{_building=false;if(_log.Count>0)FlushLog();}
        }
    }
}
