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
        static int _previousBuilt;
        static ContinuationProof _tentativeProof;
        static bool _pendingUnconfirmedNativeCommit;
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
            public List<Tuple<ElementId,int,XYZ>> RefsA,RefsB;
        }
        static ElementId SystemType(Pipe p)=>p.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId()??ElementId.InvalidElementId;
        static BundleMember Capture(Pipe p)
        {
            var line=LineOf(p);
            if(line==null)throw new InvalidOperationException("Не найдена прямая ось ID "+p.Id.Value);
            var a=line.GetEndPoint(0);var b=line.GetEndPoint(1);
            var ca=ConnectorAt(p,a,U.Mm(1));var cb=ConnectorAt(p,b,U.Mm(1));
            if(ca==null||cb==null||ca.Id==cb.Id)throw new InvalidOperationException("Не подтверждены коннекторы концов ID "+p.Id.Value);
            return new BundleMember{Id=p.Id,Unique=p.UniqueId,A=a,B=b,Type=p.GetTypeId(),System=SystemType(p),
                Diameter=p.Diameter,FreeA=!ca.IsConnected,FreeB=!cb.IsConnected,RefsA=PhysicalRefs(ca),RefsB=PhysicalRefs(cb)};
        }
        static Pipe Resolve(Document doc,BundleMember member)
        {
            var p=doc.GetElement(member.Id) as Pipe;
            return p!=null&&p.IsValidObject&&p.UniqueId==member.Unique&&LineOf(p)!=null?p:null;
        }
        static bool AllPresent(Document doc,List<BundleMember> members)=>members.Count>=2&&members.All(m=>Resolve(doc,m)!=null);
        static bool MemberMatches(Document doc,BundleMember member,double tol)
        {
            var pipe=Resolve(doc,member);if(pipe==null)return false;
            var line=LineOf(pipe);
            if(pipe.GetTypeId()!=member.Type||SystemType(pipe)!=member.System||Math.Abs(pipe.Diameter-member.Diameter)>U.Mm(0.01)||
                !MultiBuildIntegrity.SameUnorientedSegment(Point(line.GetEndPoint(0)),Point(line.GetEndPoint(1)),Point(member.A),Point(member.B),tol))return false;
            if(Flat(member.B-member.A).GetLength()>tol&&!MultiBuildIntegrity.MatchesIndividualSlope(Point(line.GetEndPoint(0)),Point(line.GetEndPoint(1)),Point(member.B-member.A),
                MultiBuildIntegrity.Slope(Point(member.A),Point(member.B))))return false;
            var a=ConnectorAt(pipe,member.A,tol);var b=ConnectorAt(pipe,member.B,tol);
            return a!=null&&b!=null&&a.Id!=b.Id&& !a.IsConnected==member.FreeA&& !b.IsConnected==member.FreeB&&
                SameRefs(member.RefsA,PhysicalRefs(a),tol)&&SameRefs(member.RefsB,PhysicalRefs(b),tol);
        }
        static bool AllMatch(Document doc,List<BundleMember> members)=>members.Count>=2&&members.All(m=>MemberMatches(doc,m,U.Mm(1)));
        static void RestorePreviousIfRolledBack(Document doc)
        {
            // Previous members are a rollback checkpoint, not a way to silently
            // substitute a different bundle after arbitrary edits/deletions.
            // Direct native extensions keep IDs, even when the host rolls back
            // or undoes their geometry. Confirm the full earlier snapshot.
            if(!_tentative||AllMatch(doc,_members)||!AllMatch(doc,_previousMembers))return;
            var previousIds=new HashSet<ElementId>(_previousBundle);
            if(_members.Any(m=>!previousIds.Contains(m.Id)&&Resolve(doc,m)!=null))return;
            _members=new List<BundleMember>(_previousMembers);
            _bundle=new List<ElementId>(_previousBundle);
            _tentative=false;_tentativeProof=null;Built=_previousBuilt;
            L("RESTORE previous complete bundle after rollback: "+string.Join(",",_bundle.Select(x=>x.Value)));
        }
        static bool Extension(BundleMember m,Pipe p,XYZ a,XYZ b,double tol,double min,out XYZ far,out XYZ oldEnd,out XYZ newEnd)
        {
            far=oldEnd=newEnd=null;
            if(p.GetTypeId()!=m.Type||SystemType(p)!=m.System||Math.Abs(p.Diameter-m.Diameter)>U.Mm(0.01))return false;
            if(!MultiBuildGeometry.TryExtension(Point(m.A),Point(m.B),Point(a),Point(b),tol,min,out bool atB,out var end)||
                !(atB?m.FreeB:m.FreeA))return false;
            far=atB?m.A:m.B;oldEnd=atB?m.B:m.A;newEnd=Xyz(end);
            if(!MultiBuildIntegrity.MatchesIndividualSlope(Point(a),Point(b),Point(oldEnd-far),MultiBuildIntegrity.Slope(Point(far),Point(oldEnd))))return false;
            var currentFar=ConnectorAt(p,far,tol);var currentEnd=ConnectorAt(p,newEnd,tol);
            // A geometrically plausible replacement with different physical
            // connections is not a continuation of this specific member.
            if(currentFar==null||currentEnd==null||currentFar.Id==currentEnd.Id||currentEnd.IsConnected||
                !SameRefs(atB?m.RefsA:m.RefsB,PhysicalRefs(currentFar),tol))return false;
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
            _needsCheck=_tentative=false;_tentativeProof=null;_previousBuilt=0;_pendingUnconfirmedNativeCommit=false;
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

        static Connector ConnectorAt(Pipe p,XYZ pt,double tolerance)
        {
            var matches=p.ConnectorManager.Connectors.Cast<Connector>().Where(c=>c.ConnectorType==ConnectorType.End&&c.Origin.DistanceTo(pt)<=tolerance).ToArray();
            return matches.Length==1?matches[0]:null;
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
                            if (ow == null || ow is MEPSystem || ow.Id==n.Id || ow.Id==c.Owner.Id || r.ConnectorType != ConnectorType.End || !c.IsConnectedTo(r) || !r.IsConnectedTo(c)) continue;
                            // Check candidate endpoints before deduplicating owner IDs;
                            // a second port on the same bundle pipe is ambiguous too.
                            if (ow is Pipe bp && bundle.Contains(bp.Id))
                            {
                                if(match!=null&&(match.Id!=bp.Id||leadEnd.Id!=r.Id||newEnd.Id!=c0.Id))
                                    throw new InvalidOperationException("Новая труба соединяет несколько концов пучка; автоматическое продолжение неоднозначно.");
                                match=bp;leadEnd=r;newEnd=c0;
                                continue;
                            }
                            if(!seen.Add(ow.Id))continue;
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
                    try
                    {
                        RestorePreviousIfRolledBack(doc);
                        // A native host can change geometry/connections after the
                        // updater's subtransaction was committed. Do not silently
                        // adopt that altered state for the next continuation.
                        if(_tentative&&!_needsCheck&&_tentativeProof!=null)_tentativeProof.Verify(doc);
                    }
                    catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
                    catch(Exception ex)
                    {
                        _pendingUnconfirmedNativeCommit=true;
                        Fail("Revit изменил пучок после нативной операции: "+ex.Message+". Если операция сохранена, проверьте её и при необходимости отмените штатным Undo.");
                    }
                    if(Active&&_needsCheck)ReplayDeferred(doc);
                    if(Active&&!AllPresent(doc,_members))
                    {
                        var missing=_members.Where(m=>Resolve(doc,m)==null).Select(m=>m.Id.Value);
                        Fail("После завершения операции Revit недоступны трубы пучка: "+string.Join(", ",missing)+
                            ". Безопасная замена ведущей не определена.");
                    }
                    _needsCheck=_tentative=false;_tentativeProof=null;
                    FlushLog();
                }
            }
            string reason=_pendingFailure;
            if(reason==null)return;
            bool unconfirmed=_pendingUnconfirmedNativeCommit;
            Stop(app);
            TaskDialog.Show("Мультипостроение — остановлено",
                (unconfirmed?"Нативная операция уже завершилась, её результат требует проверки. ":"Не удалось корректно достроить весь пучок. Незавершённое достраивание отменено; начерченная вручную труба остаётся. ")+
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
            int beforePreviousBuilt=_previousBuilt;
            var beforeProof=_tentativeProof;
            Replaying=true;
            bool committed=false;
            try
            {
                using(var group=new TransactionGroup(doc,"Мультипостроение — достройка пучка"))
                {
                    Require(group.Start()==TransactionStatus.Started,"Не удалось начать восстановление пучка.");
                    using(var tx=new Transaction(doc,"Мультипостроение — достройка пучка"))
                    {
                        Require(tx.Start()==TransactionStatus.Started,"Не удалось открыть транзакцию восстановления.");
                        var guard=ModelEditSafety.Attach(tx);
                        // No distance-only association on a delayed callback.
                        OnPipeChanged(doc,n,true,false);
                        if(Active&&Built>beforeBuilt)
                        {
                            Require(tx.Commit()==TransactionStatus.Committed,"Revit не подтвердил восстановление пучка. "+guard.Reason);
                            Require(_tentativeProof!=null,"Не сохранена проверка восстановленного пучка.");
                            _tentativeProof.Verify(doc);
                            committed=group.Assimilate()==TransactionStatus.Committed;
                            Require(committed,"Revit не подтвердил завершение восстановления пучка.");
                        }
                        else Require(tx.RollBack()==TransactionStatus.RolledBack,"Revit не подтвердил отмену восстановления.");
                    }
                }
                if(committed)L("RECOVERED committed candidate "+id.Value);
                else if(Active)Fail("Не подтверждена связь отложенного участка с исходным пучком. Повторно выберите пучок.");
            }
            catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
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
                    Built=beforeBuilt;_tentative=beforeTentative;_previousBuilt=beforePreviousBuilt;_tentativeProof=beforeProof;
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
            public double Diameter,Offset,IndividualSlope;
            public Pipe NewPipe,Vertical;
            public List<PhysicalLink> OriginalLinks;
            public List<ElementId> JoinIds=new List<ElementId>();
            public List<Tuple<ElementId,int,XYZ>> FarRefs=new List<Tuple<ElementId,int,XYZ>>();
        }

        static List<Tuple<ElementId,int,XYZ>> PhysicalRefs(Connector c)
        {
            var result=new List<Tuple<ElementId,int,XYZ>>();
            if(c==null)return result;
            foreach(Connector r in c.AllRefs)
                if(r.Owner!=null&&r.Owner.Id!=c.Owner.Id&&!(r.Owner is MEPSystem)&&ConnectorTopologySnapshot.Physical(r)&&c.IsConnectedTo(r))
                    result.Add(Tuple.Create(r.Owner.Id,r.Id,r.Origin));
            return result;
        }

        static bool SameRefs(List<Tuple<ElementId,int,XYZ>> expected,List<Tuple<ElementId,int,XYZ>> actual,double tolerance)
            =>expected.Count==actual.Count&&expected.All(x=>actual.Any(y=>x.Item1==y.Item1&&x.Item2==y.Item2&&x.Item3.DistanceTo(y.Item3)<=tolerance))&&
                actual.All(x=>expected.Any(y=>x.Item1==y.Item1&&x.Item2==y.Item2&&x.Item3.DistanceTo(y.Item3)<=tolerance));

        sealed class PhysicalLink
        {
            public MultiBuildIntegrity.PortLink Link;
            public XYZ PeerOrigin;
        }
        static List<PhysicalLink> ReadPhysicalLinks(Document doc,IEnumerable<ElementId> ids)
        {
            var result=new List<PhysicalLink>();
            foreach(var id in ids.Distinct())
            {
                var element=doc.GetElement(id);
                Require(element!=null&&element.IsValidObject,"Не найден элемент проверяемого соединения ID "+id.Value);
                var manager=ConnectorTopologySnapshot.Manager(element);
                Require(manager!=null,"Нет соединителей ID "+id.Value);
                foreach(Connector c in manager.Connectors)
                {
                    if(!ConnectorTopologySnapshot.Physical(c)||!c.IsConnected)continue;
                    foreach(Connector peer in c.AllRefs)
                    {
                        if(!ConnectorTopologySnapshot.Physical(peer)||peer.Owner==null||peer.Owner.Id==id||peer.Owner is MEPSystem||!c.IsConnectedTo(peer))continue;
                        Require(peer.IsConnectedTo(c),"Не подтверждена двусторонняя физическая связь.");
                        result.Add(new PhysicalLink{Link=new MultiBuildIntegrity.PortLink(id.Value,c.Id,peer.Owner.Id.Value,peer.Id),PeerOrigin=peer.Origin});
                    }
                }
            }
            return result;
        }
        static void VerifyFollowerTopology(Document doc,Follower f,bool connect,double tolerance)
        {
            var pieces=new HashSet<ElementId>(f.JoinIds){f.Pipe.Id,f.NewPipe.Id};
            if(f.Vertical!=null)pieces.Add(f.Vertical.Id);
            var ids=new HashSet<long>(pieces.Select(x=>x.Value));
            var actual=ReadPhysicalLinks(doc,pieces);
            var external=actual.Where(x=>!ids.Contains(x.Link.Peer)).ToArray();
            Require(external.Length==f.OriginalLinks.Count&&f.OriginalLinks.All(x=>external.Any(y=>x.Link.Equals(y.Link)&&x.PeerOrigin.DistanceTo(y.PeerOrigin)<=tolerance))&&
                external.All(x=>f.OriginalLinks.Any(y=>x.Link.Equals(y.Link)&&x.PeerOrigin.DistanceTo(y.PeerOrigin)<=tolerance)),
                "Изменены исходные физические подключения или создана посторонняя связь.");
            var inner=actual.Where(x=>ids.Contains(x.Link.Peer)).Select(x=>x.Link).ToArray();
            if(!connect||f.DirectExtend)Require(inner.Length==0,"Неожиданное соединение в режиме без нового стыка.");
            else Require(MultiBuildIntegrity.IsSimplePath(ids,f.Pipe.Id.Value,f.NewPipe.Id.Value,inner),"Не подтверждена однозначная непрерывная цепочка ведомой без ответвлений.");
            var newEnd=ConnectorAt(f.NewPipe,f.End,tolerance);
            Require(newEnd!=null&&!newEnd.IsConnected,"Конец новой ведомой трубы неожиданно подключён либо недоступен.");
            if(!connect)
            {
                var source=LineOf(f.Pipe);var start=ConnectorAt(f.NewPipe,f.Start,tolerance);
                Require(source!=null&&MultiBuildIntegrity.SameUnorientedSegment(Point(source.GetEndPoint(0)),Point(source.GetEndPoint(1)),Point(f.Far),Point(f.OldEnd),tolerance)&&
                    start!=null&&!start.IsConnected,"Режим без подключения изменил исходную трубу или создал связь.");
            }
        }

        // Detached accepted-result snapshot used across regeneration/commit;
        // the transaction-group path can roll back any late Revit changes.
        sealed class ContinuationProof
        {
            readonly List<BundleMember> pipes;
            readonly List<Tuple<ElementId,string>> identities;
            readonly ConnectorTopologySnapshot topology;
            public ContinuationProof(Document doc,IEnumerable<ElementId> ids)
            {
                identities=ids.Distinct().Select(id=>Tuple.Create(id,doc.GetElement(id).UniqueId)).ToList();
                pipes=identities.Select(x=>doc.GetElement(x.Item1)).OfType<Pipe>().Select(Capture).ToList();
                topology=ConnectorTopologySnapshot.Capture(doc,identities.Select(x=>x.Item1));
            }
            public void Verify(Document doc)
            {
                Require(identities.All(x=>doc.GetElement(x.Item1)?.UniqueId==x.Item2),"Заменён или удалён элемент построенного пучка.");
                Require(pipes.All(p=>MemberMatches(doc,p,U.Mm(1))),"Изменились оси, уклоны, типы или физические концы построенного пучка.");
                topology.Verify(doc);
            }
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
            ContinuationProof nextProof=null;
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
                    var cf=ConnectorAt(f,fe,tol);var far=ConnectorAt(f,fo,tol);
                    Require(cf!=null&&far!=null&&cf.Id!=far.Id,$"ID {f.Id.Value}: коннекторы концов не подтверждены.");
                    var originalMember=_members.Single(m=>m.Id==f.Id&&m.Unique==f.UniqueId);
                    Require(MemberMatches(doc,originalMember,tol),$"ID {f.Id.Value}: ведомая изменилась вне продолжения ведущей. Повторно выберите пучок.");
                    if(o.Connect)Require(!f.Pinned&&f.GroupId==ElementId.InvalidElementId&&!cf.IsConnected,
                        $"ID {f.Id.Value}: конец занят либо труба закреплена/в группе.");
                    var g=MultiBuildGeometry.Calculate(Point(lf),Point(le),Point(ns),Point(neEnd),Point(fo),Point(fe),
                        o.KeepDz,min,U.Mm(Math.Max(50,Math.Min(5000,double.IsNaN(o.SearchMm)?600:o.SearchMm)))+U.Mm(1500),true,o.Connect);
                    var plan=new Follower{Pipe=f,Far=fo,OldEnd=fe,Corner=Xyz(g.Corner),Start=Xyz(g.Start),End=Xyz(g.End),EndFirst=first,
                        System=f.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId()??ElementId.InvalidElementId,
                        Level=f.ReferenceLevel?.Id??n.ReferenceLevel?.Id??ElementId.InvalidElementId,
                        Type=f.GetTypeId(),Diameter=f.Diameter,FarRefs=PhysicalRefs(far),Offset=g.Offset,
                        IndividualSlope=MultiBuildIntegrity.Slope(Point(fo),Point(fe)),OriginalLinks=ReadPhysicalLinks(doc,new[]{f.Id})};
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
                    L($"План ID {f.Id.Value}: смещение {U.ToMm(g.Offset):0}; индивидуальный уклон {plan.IndividualSlope*1000:0.###}‰; угол {P(plan.Corner)}; новая {P(plan.Start)} → {P(plan.End)}");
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
                // The manually drawn leader and its preceding pipe may not be
                // inadvertently reconnected by Revit while building followers.
                var leaderIds=lead==null?new[]{n.Id}:new[]{n.Id,lead.Id};
                var leaderTopology=ConnectorTopologySnapshot.Capture(doc,leaderIds);
                var leaderMembers=leaderIds.Distinct().Select(id=>Capture((Pipe)doc.GetElement(id))).ToList();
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
                            var cf=ConnectorAt(f.Pipe,f.Corner,tol);var cn=ConnectorAt(f.NewPipe,f.Start,tol);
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
                                AddElbow(doc,f,ConnectorAt(f.Pipe,f.Corner,tol),ConnectorAt(f.Vertical,f.Corner,tol));
                                AddElbow(doc,f,ConnectorAt(f.Vertical,f.Start,tol),ConnectorAt(f.NewPipe,f.Start,tol));
                            }
                        }
                        doc.Regenerate();
                        foreach(var f in plans)
                        {
                            stage="ID "+f.Pipe.Id.Value+": проверка геометрии и соединений";
                            var line=LineOf(f.NewPipe);
                            Require(line!=null&&OnAxis(line.GetEndPoint(0),f.Start,f.End,tol)&&OnAxis(line.GetEndPoint(1),f.Start,f.End,tol),
                                $"ID {f.Pipe.Id.Value}: фитинг исказил ось новой трубы.");
                            Require(ConnectorAt(f.NewPipe,f.End,tol)!=null,"Фитинг сместил дальний конец новой трубы.");
                            Require(MultiBuildIntegrity.MatchesIndividualSlope(Point(line.GetEndPoint(0)),Point(line.GetEndPoint(1)),Point(f.End-f.Start),f.IndividualSlope),
                                "Фитинг изменил индивидуальный уклон новой трубы.");
                            Require(MultiBuildIntegrity.MatchesOffset(Point(line.GetEndPoint(0)),Point(line.GetEndPoint(1)),Point(ns),Point(neEnd),f.Offset,tol),
                                "Изменилась межосевая дистанция ведомой трубы.");
                            Require(Math.Abs(f.NewPipe.Diameter-f.Diameter)<=U.Mm(0.01)&&f.NewPipe.GetTypeId()==f.Type&&SystemType(f.NewPipe)==f.System,"Изменились диаметр, тип или система ведомой.");
                            if(o.Connect)
                            {
                                var oldLine=LineOf(f.Pipe);
                                Require(oldLine!=null&&OnAxis(oldLine.GetEndPoint(0),f.Far,f.Corner,tol)&&OnAxis(oldLine.GetEndPoint(1),f.Far,f.Corner,tol),
                                    "Фитинг исказил исходную ось.");
                                Require(MultiBuildIntegrity.MatchesIndividualSlope(Point(oldLine.GetEndPoint(0)),Point(oldLine.GetEndPoint(1)),Point(f.OldEnd-f.Far),f.IndividualSlope),
                                    "Изменился индивидуальный уклон исходной трубы.");
                                var far=ConnectorAt(f.Pipe,f.Far,tol);
                                Require(far!=null,"Сместился дальний конец исходной трубы.");
                                Require(SameRefs(f.FarRefs,PhysicalRefs(far),tol),"Изменилось исходное подключение.");
                            }
                            VerifyFollowerTopology(doc,f,o.Connect,tol);
                        }
                        Require(ConnectorAt(n,a,tol)!=null&&ConnectorAt(n,b,tol)!=null,"Изменилась начерченная ведущая труба.");
                        leaderTopology.Verify(doc);
                        Require(leaderMembers.All(m=>MemberMatches(doc,m,tol)),"Изменено положение или свойства ведущей трубы.");
                        Require(plans.Count+1==_members.Count,"Неполный пучок.");
                        nextMembers=new List<BundleMember>{Capture(n)};
                        nextMembers.AddRange(plans.Select(f=>Capture(f.NewPipe)));
                        nextProof=new ContinuationProof(doc,leaderIds.Concat(plans.SelectMany(f=>new[]{f.Pipe.Id,f.NewPipe.Id}.Concat(f.JoinIds).Concat(f.Vertical==null?new ElementId[0]:new[]{f.Vertical.Id}))));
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
                _tentative=true;_tentativeProof=nextProof;_previousBuilt=Built;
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
