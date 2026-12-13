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
                if (!ExperimentalMode.Enabled || !MultiBuild.Active) return;
                var doc = data.GetDocument();
                foreach (var id in data.GetAddedElementIds())
                    try { if (doc.GetElement(id) is Pipe p) MultiBuild.OnPipeAdded(doc, p); }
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
            _bundle = pipes.Select(p => p.Id).ToList();
            _docIdentity = doc.GetHashCode();
            _previousBundle.Clear();
            _pendingFailure = null;
            Built = 0;
            var id = Id(app);
            try { if (UpdaterRegistry.IsUpdaterRegistered(id)) UpdaterRegistry.UnregisterUpdater(id); } catch { }
            UpdaterRegistry.RegisterUpdater(new MultiBuildUpdater(id), true);
            UpdaterRegistry.AddTrigger(id, new ElementCategoryFilter(BuiltInCategory.OST_PipeCurves), Element.GetChangeTypeElementAddition());
            Active = true;
            UpdateButton();
            return null;
        }

        public static void Stop(UIApplication app)
        {
            try { var id = Id(app); if (UpdaterRegistry.IsUpdaterRegistered(id)) UpdaterRegistry.UnregisterUpdater(id); } catch { }
            Active = false;
            _bundle = new List<ElementId>();
            _previousBundle.Clear();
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
            try { Directory.CreateDirectory(Path.GetDirectoryName(LogPath)); File.WriteAllLines(LogPath, _log); } catch { }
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
            string reason=_pendingFailure;
            if(reason==null)return;
            Stop(app);
            TaskDialog.Show("Мультипостроение — остановлено",
                "Не удалось корректно достроить весь пучок. Созданные инструментом участки отменены; начерченная вручную труба остаётся. "+
                "Проверьте длину участка, отметки и типы фитингов. Для продолжения снова выберите полный пучок.\n\n"+reason+
                "\n\nЖурнал: "+LogPath);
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
            public bool EndFirst;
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

        internal static void OnPipeAdded(Document doc, Pipe n)
        {
            if(!Active||_building||doc.GetHashCode()!=_docIdentity||_bundle.Contains(n.Id))return;
            // If Revit rolled back/undid the previous native transaction, restore the previous complete bundle.
            if(_bundle.Any(id=>!(doc.GetElement(id) is Pipe))&&_previousBundle.Count==_bundle.Count&&
                _previousBundle.All(id=>doc.GetElement(id) is Pipe))
                _bundle=new List<ElementId>(_previousBundle);
            var bundle=_bundle.Select(doc.GetElement).OfType<Pipe>().Where(p=>p.IsValidObject&&LineOf(p)!=null).ToList();
            if(bundle.Count!=_bundle.Count||bundle.Count<2){Fail("Исходный пучок изменён или удалён.");return;}
            var nl=LineOf(n);if(nl==null)return;
            XYZ a=nl.GetEndPoint(0),b=nl.GetEndPoint(1);
            if(Flat(b-a).GetLength()<U.Mm(20))return;
            var o=MultiBuildOptions.Load();
            _log.Clear();
            L($"{DateTime.Now:HH:mm:ss} новая ID {n.Id.Value}: {P(a)} → {P(b)}; пучок: {string.Join(", ",_bundle.Select(x=>x.Value))}");
            Pipe lead=LeadByConnection(n,new HashSet<ElementId>(_bundle),out var lc,out var nc);
            XYZ le=null,ns=null;
            if(lead!=null)
            {
                var line=LineOf(lead);
                le=lc.Origin.DistanceTo(line.GetEndPoint(0))<=lc.Origin.DistanceTo(line.GetEndPoint(1))?line.GetEndPoint(0):line.GetEndPoint(1);
                ns=nc.Origin.DistanceTo(a)<=nc.Origin.DistanceTo(b)?a:b;
                L($"Ведущая по соединению: {lead.Id.Value}");
            }
            else
            {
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

            XYZ neEnd=ns.IsAlmostEqualTo(a)?b:a;
            var ll=LineOf(lead);
            XYZ lf=le.IsAlmostEqualTo(ll.GetEndPoint(0))?ll.GetEndPoint(1):ll.GetEndPoint(0);
            XYZ d0=Flat(le-lf).Normalize();
            double min=Math.Max(U.Mm(30),doc.Application.ShortCurveTolerance*2),tol=U.Mm(1);
            var plans=new List<Follower>();
            _building=true;
            try
            {
                // Plan every follower before touching the document.
                foreach(var f in bundle.Where(p=>p.Id!=lead.Id))
                {
                    var fl=LineOf(f);XYZ f0=fl.GetEndPoint(0),f1=fl.GetEndPoint(1);
                    bool first=Dot2(f0,d0)>Dot2(f1,d0);
                    XYZ fe=first?f0:f1,fo=first?f1:f0;
                    var cf=Nearest(f,fe);var far=Nearest(f,fo);
                    Require(cf!=null&&far!=null,$"ID {f.Id.Value}: не найдены коннекторы.");
                    if(o.Connect)Require(!f.Pinned&&f.GroupId==ElementId.InvalidElementId&&!cf.IsConnected,
                        $"ID {f.Id.Value}: конец занят либо труба закреплена/в группе.");
                    var g=MultiBuildGeometry.Calculate(Point(lf),Point(le),Point(ns),Point(neEnd),Point(fo),Point(fe),
                        o.KeepDz,min,U.Mm(Math.Max(50,Math.Min(5000,double.IsNaN(o.SearchMm)?600:o.SearchMm)))+U.Mm(1500));
                    var plan=new Follower{Pipe=f,Far=fo,OldEnd=fe,Corner=Xyz(g.Corner),Start=Xyz(g.Start),End=Xyz(g.End),EndFirst=first,
                        System=f.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId()??ElementId.InvalidElementId,
                        Level=f.ReferenceLevel?.Id??n.ReferenceLevel?.Id??ElementId.InvalidElementId,
                        Type=f.GetTypeId(),Diameter=f.Diameter,FarRefs=PhysicalRefs(far)};
                    Require(plan.System!=ElementId.InvalidElementId&&plan.Level!=ElementId.InvalidElementId,"Не определены система или уровень ведомой трубы.");
                    if(o.Connect&&Math.Abs(plan.Corner.Z-plan.Start.Z)>tol)
                        Require(Math.Abs(plan.Corner.Z-plan.Start.Z)>=min,"Перепад отметок слишком мал для вертикального участка без перекоса.");
                    plans.Add(plan);
                    L($"План ID {f.Id.Value}: смещение {U.ToMm(g.Offset):0}; угол {P(plan.Corner)}; новая {P(plan.Start)} → {P(plan.End)}");
                }

                // Revit permits SubTransaction inside IUpdater. A failed fitting rolls back all followers.
                using(var tx=new SubTransaction(doc))
                {
                    Require(tx.Start()==TransactionStatus.Started,"Не открылась под-транзакция.");
                    try
                    {
                        foreach(var f in plans)
                        {
                            f.NewPipe=Pipe.Create(doc,f.System,f.Type,f.Level,f.Start,f.End);
                            CopyPipeProperties(doc,f.Pipe,f.NewPipe,f.Diameter);
                            if(!o.Connect)continue;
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
                                else AddElbow(doc,f,cf,cn);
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
                                Require(HasPath(f.Pipe,f.NewPipe,allowed),"Не подтверждено подключение новой трубы.");
                            }
                        }
                        Require(Nearest(n,ns).Origin.DistanceTo(ns)<=tol&&Nearest(n,neEnd).Origin.DistanceTo(neEnd)<=tol,
                            "Изменилась начерченная ведущая труба.");
                        Require(plans.Count+1==bundle.Count,"Неполный пучок.");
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
                _bundle=new List<ElementId>{n.Id};
                _bundle.AddRange(plans.Select(f=>f.NewPipe.Id));
                Built+=plans.Count;
                L($"SUCCESS: пучок {string.Join(", ",_bundle.Select(id=>id.Value))}");
            }
            catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
            catch(Exception ex)
            {
                L("ROLLBACK: "+ex.Message);
                Fail(ex.Message);
                CrashLog.Write(ex,"мультипостроение: весь пучок");
            }
            finally{_building=false;if(_log.Count>0)FlushLog();}
        }
    }
}
