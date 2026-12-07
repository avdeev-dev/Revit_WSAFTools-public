using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
#if !PIPE_SPACING_TEST
using System.Diagnostics;
using Font=System.Drawing.Font;
using Size=System.Drawing.Size;
using SizeF=System.Drawing.SizeF;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using G=VKiPT.Utilities.Shared.PipeSpacingGeometry;
using DI=VKiPT.Utilities.Shared.PipeSpacingDocumentIdentity;
using VKiPT.Utilities.Shared;
using WF=System.Windows.Forms;

namespace VKiPT.Utilities
{
    [Transaction(TransactionMode.Manual)]
    public sealed class PipeSpacingCommand:IExternalCommand
    {
        const string Title="Выставить зазор у труб";
        const double Foot=304.8,Tol=0.1/Foot;
        sealed class PipeFilter:ISelectionFilter
        {
            public bool AllowElement(Element e)=>e is Pipe || e is Group;
            public bool AllowReference(Autodesk.Revit.DB.Reference r,XYZ p)=>false;
        }
        sealed class AnchorPipeFilter:ISelectionFilter
        {
            readonly HashSet<ElementId> allowed;
            internal AnchorPipeFilter(IEnumerable<ElementId> ids){allowed=new HashSet<ElementId>(ids);}
            public bool AllowElement(Element e)=>allowed.Contains(e.Id)&&(e is Pipe||e is Group);
            public bool AllowReference(Autodesk.Revit.DB.Reference r,XYZ p)=>false;
        }
        sealed class Snapshot
        {
            internal Pipe Pipe;
            internal XYZ A,B;
            internal G.Segment Axis;
            internal double Diameter;
        }
        static G.Point Project(XYZ p,View v)=>new G.Point(p.DotProduct(v.RightDirection),p.DotProduct(v.UpDirection));
        static Line Axis(Pipe p)=>(p.Location as LocationCurve)?.Curve as Line;
        // Never disconnect/reconnect a pipe manually. Let Revit solve its constraints,
        // and reject any result whose physical graph or group membership changes.
        static ConnectorManager Manager(Element e)
        {
            if(e is MEPCurve mc)return mc.ConnectorManager;
            if(e is FamilyInstance fi)return fi.MEPModel?.ConnectorManager;
            if(e is FabricationPart fp)return fp.ConnectorManager;
            return null;
        }
        static bool Physical(Connector c)=>c.ConnectorType==ConnectorType.End||
            c.ConnectorType==ConnectorType.Curve||c.ConnectorType==ConnectorType.Physical;
        static Group ParentGroup(Document doc,Element e)
        {
            Group root=null;
            for(int i=0;e.GroupId!=ElementId.InvalidElementId;i++)
            {
                if(i>=16||!(doc.GetElement(e.GroupId) is Group group))
                    throw new InvalidOperationException("Не удалось определить родительскую группу.");
                root=group;e=group;
            }
            return root;
        }
        static Element Root(Document doc,Element e)=> (Element)ParentGroup(doc,e)??e;
        static List<Pipe> GroupPipes(Document doc,Group group)
        {
            var result=new List<Pipe>();var todo=new Queue<ElementId>(group.GetMemberIds());
            var seen=new HashSet<ElementId>();
            while(todo.Count>0)
            {
                var id=todo.Dequeue();if(!seen.Add(id))continue;
                if(seen.Count>5000)throw new InvalidOperationException("Слишком большая группа. Выберите трубу через Tab.");
                var e=doc.GetElement(id);
                if(e is Pipe p)result.Add(p);
                else if(e is Group nested)foreach(var member in nested.GetMemberIds())todo.Enqueue(member);
            }
            return result;
        }
        sealed class Port
        {
            internal bool Connected;
            internal readonly Dictionary<(long,int),double> Peers=new Dictionary<(long,int),double>();
        }
        sealed class ElementState
        {
            internal long Id,Group,Type;
            internal string Unique;
            internal HashSet<long> Members;
            internal readonly Dictionary<int,Port> Ports=new Dictionary<int,Port>();
            internal bool Connected=>Ports.Values.Any(p=>p.Connected);
            internal IEnumerable<long> Neighbors=>Ports.Values.SelectMany(p=>p.Peers.Keys).Select(k=>k.Item1).Distinct();
        }
        static ElementState ReadState(Document doc,Element e)
        {
            if(e==null||!e.IsValidObject)throw new InvalidOperationException("Элемент контролируемой сети отсутствует.");
            var state=new ElementState{Id=e.Id.Value,Group=e.GroupId.Value,Type=e.GetTypeId().Value,Unique=e.UniqueId};
            if(e is Group group)state.Members=new HashSet<long>(group.GetMemberIds().Select(id=>id.Value));
            var manager=Manager(e);
            if(manager==null)return state;
            foreach(Connector c in manager.Connectors)
            {
                if(!Physical(c))continue;
                var port=new Port();
                state.Ports.Add(c.Id,port);
                if(!c.IsConnected)continue;
                foreach(Connector other in c.AllRefs)
                {
                    if(!Physical(other)||other.Owner==null||other.Owner.Id==e.Id)continue;
                    // Revit Document wrappers are not compared by managed reference.
                    // GetHashCode is stable for wrappers of the same document in this Revit session.
                    var ownerDocument=other.Owner.Document;
                    if(ownerDocument==null||!DI.SameDocument(doc.GetHashCode(),ownerDocument.GetHashCode()))continue;
                    if(!c.IsConnectedTo(other))continue;
                    port.Peers.Add((other.Owner.Id.Value,other.Id),c.Origin.DistanceTo(other.Origin));
                }
                // Only a physical peer in the current document makes this a movable connection.
                // External/link references are not physical host-model edges and are ignored.
                port.Connected=port.Peers.Count>0;
            }
            return state;
        }
        sealed class NetworkSnapshot
        {
            internal readonly Dictionary<long,ElementState> States=new Dictionary<long,ElementState>();
            internal static NetworkSnapshot Capture(Document doc,IEnumerable<ElementId> seeds)
            {
                var graph=new NetworkSnapshot();var todo=new Queue<long>();var queued=new HashSet<long>();
                var clock=Stopwatch.StartNew();
                void Enqueue(long id)
                {
                    if(id==ElementId.InvalidElementId.Value||!queued.Add(id))return;
                    if(queued.Count>5000)throw new InvalidOperationException("Контролируемая сеть/группы превышают 5000 элементов. Операция отменена.");
                    todo.Enqueue(id);
                }
                foreach(var id in seeds)Enqueue(id.Value);
                while(todo.Count>0)
                {
                    if(clock.ElapsedMilliseconds>10000)throw new InvalidOperationException("Слишком сложная сеть: превышено время проверки соединений.");
                    var id=todo.Dequeue();
                    var state=ReadState(doc,doc.GetElement(new ElementId(id)));
                    graph.States.Add(id,state);
                    Enqueue(state.Group);
                    if(state.Members!=null)foreach(var member in state.Members)Enqueue(member);
                    foreach(var next in state.Neighbors)Enqueue(next);
                }
                // Refuse any boundary that cannot be inspected on both sides.
                foreach(var state in graph.States.Values)
                foreach(var port in state.Ports)
                foreach(var peer in port.Value.Peers)
                {
                    if(!graph.States.TryGetValue(peer.Key.Item1,out var other)||
                       !other.Ports.TryGetValue(peer.Key.Item2,out var back)||
                       !back.Peers.ContainsKey((state.Id,port.Key)))
                        throw new InvalidOperationException("Неподдерживаемое или неоднозначное соединение элемента "+state.Id+".");
                }
                return graph;
            }
            internal bool HasConnectedMembers(long id)
            {
                var pending=new Stack<long>();pending.Push(id);var seen=new HashSet<long>();
                while(pending.Count>0)
                {
                    var next=pending.Pop();if(!seen.Add(next))continue;
                    var state=States[next];if(state.Connected)return true;
                    if(state.Members!=null)foreach(var member in state.Members)pending.Push(member);
                }
                return false;
            }
            internal void Verify(Document doc)
            {
                var clock=Stopwatch.StartNew();
                foreach(var old in States.Values)
                {
                    if(clock.ElapsedMilliseconds>10000)throw new InvalidOperationException("Превышено время повторной проверки сети.");
                    var now=ReadState(doc,doc.GetElement(new ElementId(old.Id)));
                    if(old.Unique!=now.Unique||old.Group!=now.Group||old.Type!=now.Type||
                       (old.Members==null)!=(now.Members==null)||
                       (old.Members!=null&&!old.Members.SetEquals(now.Members))||old.Ports.Count!=now.Ports.Count)
                        throw new InvalidOperationException("Изменился состав группы, тип или набор соединителей элемента "+old.Id+".");
                    foreach(var p in old.Ports)
                    {
                        if(!now.Ports.TryGetValue(p.Key,out var q)||p.Value.Connected!=q.Connected||p.Value.Peers.Count!=q.Peers.Count)
                            throw new InvalidOperationException("Изменилось соединение элемента "+old.Id+".");
                        if(!PipeSpacingMovePlan.SamePeers(p.Value.Peers,q.Peers,Tol))
                            throw new InvalidOperationException("Нарушена физическая связь элемента "+old.Id+" (соединитель "+p.Key+").");
                    }
                }
            }
        }

        // Optional rigid collinear run through directly connected pipes, couplings,
        // fittings and valves. Non-collinear branches are left to Revit's solver.
        static IEnumerable<Element> StraightRun(Document doc,NetworkSnapshot graph,Pipe start)
        {
            var axis=Axis(start);var origin=axis.GetEndPoint(0);var dir=axis.Direction;
            bool Collinear(Element e)
            {
                if(!(e is Pipe p))return false;
                var l=Axis(p);if(l==null||l.Direction.CrossProduct(dir).GetLength()>1e-6)return false;
                return (l.GetEndPoint(0)-origin).CrossProduct(dir).GetLength()<=Tol&&
                       (l.GetEndPoint(1)-origin).CrossProduct(dir).GetLength()<=Tol;
            }
            bool Fitting(Element e)=>e is FamilyInstance&&e.Category!=null&&
                (e.Category.Id.Value==(long)BuiltInCategory.OST_PipeFitting||e.Category.Id.Value==(long)BuiltInCategory.OST_PipeAccessory);
            var seen=new HashSet<long>();var queue=new Queue<long>();seen.Add(start.Id.Value);queue.Enqueue(start.Id.Value);
            while(queue.Count>0)
            {
                var id=queue.Dequeue();yield return doc.GetElement(new ElementId(id));
                foreach(var next in graph.States[id].Neighbors)
                {
                    if(seen.Contains(next))continue;
                    var e=doc.GetElement(new ElementId(next));
                    bool ok=Collinear(e)||Fitting(e)&&graph.States[next].Neighbors.Any(x=>x!=id&&Collinear(doc.GetElement(new ElementId(x))));
                    if(ok&&seen.Add(next))queue.Enqueue(next);
                }
            }
        }
        sealed class StrictFailures:IFailuresPreprocessor
        {
            internal string Reason="";
            public FailureProcessingResult PreprocessFailures(FailuresAccessor a)
            {
                foreach(var failure in a.GetFailureMessages())
                {
                    if(failure.GetSeverity()==FailureSeverity.Warning)
                    {
                        // Suppress only warnings raised inside this pipe-spacing transaction.
                        // Errors and document-corruption failures still roll the operation back.
                        Debug.WriteLine("Pipe spacing warning suppressed: "+failure.GetDescriptionText());
                        try{a.DeleteWarning(failure);}
                        catch(Exception ex){Reason=ex.Message;return FailureProcessingResult.ProceedWithRollBack;}
                        continue;
                    }
                    Reason=failure.GetDescriptionText();
                    return FailureProcessingResult.ProceedWithRollBack;
                }
                return FailureProcessingResult.Continue;
            }
        }
        sealed class Options
        {
            internal double Gap;
            internal bool Connected,Groups,WholeRun,ChooseFixedPipe;
        }
        static string SettingsPath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"VKiPT_Utilities","pipe_spacing.ini");
        static Options LoadOptions()
        {
            var saved=PipeSpacingOptionsCodec.Defaults;
            try{if(File.Exists(SettingsPath))saved=PipeSpacingOptionsCodec.Decode(File.ReadAllText(SettingsPath,Encoding.UTF8));}
            catch(Exception ex){CrashLog.Write(ex,"зазор: чтение настроек");}
            return new Options{Gap=saved.GapMillimeters,Connected=saved.MoveConnected,Groups=saved.MoveGroups,
                WholeRun=saved.MoveWholeRun,ChooseFixedPipe=saved.ChooseFixedPipe};
        }
        static void SaveOptions(Options value)
        {
            string temp=null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
                var saved=new PipeSpacingOptions(value.Gap,value.Connected,value.Groups,value.WholeRun,value.ChooseFixedPipe);
                temp=SettingsPath+"."+Guid.NewGuid().ToString("N")+".tmp";
                File.WriteAllText(temp,PipeSpacingOptionsCodec.Encode(saved),new UTF8Encoding(false));
                if(File.Exists(SettingsPath))File.Replace(temp,SettingsPath,null);else File.Move(temp,SettingsPath);
            }
            catch(Exception ex){CrashLog.Write(ex,"зазор: сохранение настроек");}
            finally{try{if(temp!=null&&File.Exists(temp))File.Delete(temp);}catch{}}
        }
        static double Diameter(Pipe p)
        {
            var param=p.get_Parameter(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER);
            double d=param!=null&&param.StorageType==StorageType.Double?param.AsDouble():0;
            if(!G.Finite(d)||d<=0)throw new InvalidOperationException("Не определён наружный диаметр трубы "+p.Id.Value);
            return d;
        }
        static Options Ask(IntPtr owner,Options saved)
        {
            var d=new FluentDialog(owner,Title,560,470,420,340);
            var body=new System.Windows.Controls.StackPanel();
            var value=new FluentNumberField(d,body,"Межосевое расстояние, мм",saved.Gap,1,100000,1);
            var connected=d.Check("",saved.Connected);connected.Content=d.Text("Перемещать подключённые трубы (с проверкой соединений)");body.Children.Add(connected);
            var groups=d.Check("",saved.Groups);groups.Content=d.Text("Перемещать экземпляры групп целиком");body.Children.Add(groups);
            var whole=d.Check("",saved.WholeRun&&saved.Connected);whole.Content=d.Text("Вместе с соосным участком и его деталями");body.Children.Add(whole);
            connected.Checked+=(s,e)=>whole.IsEnabled=true;connected.Unchecked+=(s,e)=>{whole.IsEnabled=false;whole.IsChecked=false;};
            var fixedPipe=d.Check("",saved.ChooseFixedPipe);fixedPipe.Content=d.Text("Выбирать неподвижную трубу вручную");body.Children.Add(fixedPipe);
            body.Children.Add(d.Text("Если флажок снят, неподвижная труба выбирается автоматически: самая левая для вертикальных труб или самая нижняя для горизонтальных на экране.",12,d.Muted));
            Options answer=null;
            d.SetBody(d.Scroll(body));d.SetActions("Далее",()=>{
                if(!value.Validate(d,out var gap))return false;
                answer=new Options{Gap=gap,Connected=connected.IsChecked==true,Groups=groups.IsChecked==true,
                    WholeRun=connected.IsChecked==true&&whole.IsChecked==true,ChooseFixedPipe=fixedPipe.IsChecked==true};return true;
            });
            return d.ShowDialog()==true?answer:null;
        }
        public Result Execute(ExternalCommandData data,ref string message,ElementSet elements)
            =>ExecuteCore(data,ref message,elements,false);
        internal static Result ExecuteAuto(ExternalCommandData data,ref string message,ElementSet elements)
            =>ExecuteCore(data,ref message,elements,true);
        static Result ExecuteCore(ExternalCommandData data,ref string message,ElementSet elements,bool quick)
        {
            var ui=data.Application;var uidoc=ui.ActiveUIDocument;var doc=uidoc?.Document;
            if(doc==null||doc.IsFamilyDocument||!(doc.ActiveView is ViewPlan view)||view.IsTemplate)
            {message="Откройте рабочий план проекта.";return Result.Cancelled;}
            try
            {
                var answer=quick?LoadOptions():Ask(ui.MainWindowHandle,LoadOptions());if(answer==null)return Result.Cancelled;
                if(!quick)SaveOptions(answer);
                var picked=uidoc.Selection.PickObjects(ObjectType.Element,new PipeFilter(),"Выберите трубы для выравнивания и нажмите Готово");
                var selectedRoots=picked.Select(r=>r.ElementId).Distinct().ToList();
                var expanded=new List<ElementId>();
                var anchorCandidates=new HashSet<ElementId>(selectedRoots);
                foreach(var id in selectedRoots)
                {
                    var e=doc.GetElement(id);
                    if(e is Pipe p){expanded.Add(p.Id);anchorCandidates.Add(p.Id);}
                    else if(e is Group group)
                    {
                        var pipes=GroupPipes(doc,group);
                        if(pipes.Count!=1)throw new InvalidOperationException("В группе "+id.Value+" не одна труба. Выберите нужные трубы внутри группы через Tab.");
                        expanded.Add(pipes[0].Id);anchorCandidates.Add(pipes[0].Id);
                    }
                    else throw new InvalidOperationException("Выберите трубы или группы с одной трубой.");
                }
                var ids=expanded.Distinct().ToList();
                if(ids.Count<2||ids.Count>200)throw new InvalidOperationException("Выберите от 2 до 200 труб.");
                long anchorId=0;
                if(answer.ChooseFixedPipe)
                {
                    var anchorRef=uidoc.Selection.PickObject(ObjectType.Element,new AnchorPipeFilter(anchorCandidates),"Выберите неподвижную трубу из выбранных");
                    var anchorElement=doc.GetElement(anchorRef.ElementId);
                    Pipe anchorPipe=anchorElement as Pipe;
                    if(anchorPipe==null&&anchorElement is Group anchorGroup)
                    {
                        var anchorPipes=GroupPipes(doc,anchorGroup);
                        if(anchorPipes.Count==1)anchorPipe=anchorPipes[0];
                    }
                    if(anchorPipe==null||!ids.Contains(anchorPipe.Id))
                        throw new InvalidOperationException("Неподвижную трубу нужно выбрать из набора выбранных труб.");
                    anchorId=anchorPipe.Id.Value;
                }
                var snapshots=new List<Snapshot>();
                foreach(var id in ids)
                {
                    if(!(doc.GetElement(id) is Pipe p))throw new InvalidOperationException("Выбор должен содержать только трубы основной модели.");
                    var l=Axis(p);
                    if(l==null||!l.IsBound)throw new InvalidOperationException("Поддерживаются только прямые трубы.");
                    var a=l.GetEndPoint(0);var b=l.GetEndPoint(1);
                    var axis=new G.Segment(id.Value,Project(a,view),Project(b,view));
                    if(!axis.Valid)throw new InvalidOperationException("Вертикальные стояки не поддерживаются.");
                    // Spacing is defined in the active plan projection. A vertical slope is preserved
                    // because the complete 3D pipe is translated along the plan's horizontal normal.
                    snapshots.Add(new Snapshot{Pipe=p,A=a,B=b,Axis=axis,Diameter=Diameter(p)});
                }
                double gap=answer.Gap/Foot;
                G.Point n;
                var axes=snapshots.Select(s=>s.Axis).ToList();
                var moves=answer.ChooseFixedPipe?G.Plan(axes,gap,anchorId,out n):G.Plan(axes,gap,out n);
                var byId=snapshots.ToDictionary(s=>s.Axis.Id);
                for(int i=1;i<moves.Count;i++)
                {
                    var p=byId[moves[i-1].Id];var q=byId[moves[i].Id];
                    if(gap+Tol<(p.Diameter+q.Diameter)/2)
                        throw new InvalidOperationException("Межосевое расстояние меньше суммы наружных радиусов соседних труб.");
                }
                var moving=moves.Where(m=>Math.Abs(m.Offset)>Tol).ToList();
                if(moving.Count==0)return Result.Succeeded;
                XYZ normal=view.RightDirection*n.X+view.UpDirection*n.Y;
                if(Math.Abs(normal.Z)>1e-8)throw new InvalidOperationException("Поддерживается только горизонтальная плоскость плана.");
                var network=NetworkSnapshot.Capture(doc,snapshots.Select(s=>s.Pipe.Id));
                var plan=new PipeSpacingMovePlan(Tol);
                var runChecks=new Dictionary<long,(XYZ a,XYZ b,double offset)>();
                var groupChecks=new Dictionary<long,(XYZ point,double offset)>();
                foreach(var m in moves)
                {
                    var pipe=byId[m.Id].Pipe;
                    var root=Root(doc,pipe);
                    double offset=Math.Abs(m.Offset)<=Tol?0:m.Offset;
                    plan.Add(root.Id.Value,offset);
                    if(offset==0)continue;
                    if(pipe.Pinned||root.Pinned)throw new InvalidOperationException("Труба или группа "+root.Id.Value+" закреплена.");
                    if(root is Group&&!answer.Groups)throw new InvalidOperationException("Разрешите перемещение экземпляров групп.");
                    if(network.States[m.Id].Connected&&!answer.Connected)throw new InvalidOperationException("Разрешите перемещение подключённых труб.");
                    if(answer.WholeRun&&network.States[m.Id].Connected)
                    {
                        foreach(var e in StraightRun(doc,network,pipe))
                        {
                            var unit=Root(doc,e);
                            if(e.Pinned||unit.Pinned)throw new InvalidOperationException("Элемент прямого участка "+e.Id.Value+" закреплён.");
                            if(unit is Group&&!answer.Groups)throw new InvalidOperationException("Прямой участок включает группу. Разрешите перемещение групп.");
                            plan.Add(unit.Id.Value,offset);
                            if(e is Pipe q)
                            {
                                var l=Axis(q);if(l==null)throw new InvalidOperationException("Прямой участок изменился.");
                                if(runChecks.TryGetValue(q.Id.Value,out var prior)&&Math.Abs(prior.offset-offset)>Tol)
                                    throw new InvalidOperationException("Соосный участок требует разных смещений. Отключите перемещение участка целиком.");
                                runChecks[q.Id.Value]=(l.GetEndPoint(0),l.GetEndPoint(1),offset);
                            }
                        }
                    }
                }
                var units=plan.Units.Where(u=>Math.Abs(u.Value)>Tol).ToList();
                foreach(var unit in units)
                {
                    var e=doc.GetElement(new ElementId(unit.Key));
                    if(e==null||e.Pinned)throw new InvalidOperationException("Элемент перемещения отсутствует или закреплён.");
                    if(!answer.Connected&&network.HasConnectedMembers(unit.Key))
                        throw new InvalidOperationException("Перемещаемая группа или участок содержит подключённые элементы. Разрешите перемещение подключённых труб.");
                    if(e is Group group)
                    {
                        if(!(group.Location is LocationPoint lp))throw new InvalidOperationException("Не удалось определить положение экземпляра группы.");
                        groupChecks.Add(unit.Key,(lp.Point,unit.Value));
                    }
                }
                bool Exact(Line l,XYZ a0,XYZ b0,double offset)
                {
                    if(l==null)return false;
                    XYZ d=normal*offset,a=l.GetEndPoint(0),b=l.GetEndPoint(1);
                    return a.DistanceTo(a0+d)<=Tol&&b.DistanceTo(b0+d)<=Tol ||
                           a.DistanceTo(b0+d)<=Tol&&b.DistanceTo(a0+d)<=Tol;
                }
                void Verify()
                {
                    foreach(var m in moves)
                    {
                        var old=byId[m.Id];var p=doc.GetElement(new ElementId(m.Id)) as Pipe;var l=p==null?null:Axis(p);
                        if(!Exact(l,old.A,old.B,Math.Abs(m.Offset)>Tol?m.Offset:0)||
                           Math.Abs((Project(l.GetEndPoint(0),view)+Project(l.GetEndPoint(1),view)).Dot(n)/2-m.Target)>Tol)
                            throw new InvalidOperationException("Целевой зазор, отметка или длина трубы "+m.Id+" не сохранены.");
                    }
                    foreach(var run in runChecks)
                    {
                        var p=doc.GetElement(new ElementId(run.Key)) as Pipe;
                        if(p==null||!Exact(Axis(p),run.Value.a,run.Value.b,run.Value.offset))
                            throw new InvalidOperationException("Прямой участок изменился непредвиденным образом: "+run.Key+".");
                    }
                    foreach(var g in groupChecks)
                    {
                        if(!(doc.GetElement(new ElementId(g.Key)) is Group group)||!(group.Location is LocationPoint lp)||
                           lp.Point.DistanceTo(g.Value.point+normal*g.Value.offset)>Tol)
                            throw new InvalidOperationException("Не подтверждено положение группы "+g.Key+".");
                    }
                    network.Verify(doc);
                }
                using(var tg=new TransactionGroup(doc,Title))
                {
                    if(tg.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать операцию.");
                    using(var tx=new Transaction(doc,Title))
                    {
                        if(tx.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать транзакцию.");
                        var guard=new StrictFailures();var fo=tx.GetFailureHandlingOptions();
                        fo.SetFailuresPreprocessor(guard);fo.SetClearAfterRollback(true);tx.SetFailureHandlingOptions(fo);
                        foreach(var batch in plan.Batches())
                            ElementTransformUtils.MoveElements(doc,batch.Item2.Select(id=>new ElementId(id)).ToList(),normal*batch.Item1);
                        doc.Regenerate();Verify();
                        if(tx.Commit()!=TransactionStatus.Committed)
                            throw new InvalidOperationException("Revit отменил перемещение. "+guard.Reason);
                    }
                    // Commit can run additional auto-join/constraint resolution.
                    // Keep the group open until the committed result has been checked.
                    Verify();
                    if(tg.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit не подтвердил операцию.");
                }
                return Result.Succeeded;
            }
            catch(Autodesk.Revit.Exceptions.OperationCanceledException){return Result.Cancelled;}
            catch(Exception ex){CrashLog.Write(ex,Title);message=ex.Message;TaskDialog.Show(Title,ex.Message);return Result.Failed;}
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class AutoPipeSpacingCommand:IExternalCommand
    {
        public Result Execute(ExternalCommandData data,ref string message,ElementSet elements)
            =>PipeSpacingCommand.ExecuteAuto(data,ref message,elements);
    }
}

#endif

namespace VKiPT.Utilities
{
    // Revit-independent conflict detection for rigid move units, including anchor.
    internal sealed class PipeSpacingMovePlan
    {
        readonly double _tol;
        readonly Dictionary<long,double> _units=new Dictionary<long,double>();
        internal PipeSpacingMovePlan(double tol){_tol=tol;}
        internal IEnumerable<KeyValuePair<long,double>> Units=>_units;
        internal void Add(long unit,double offset)
        {
            if(double.IsNaN(offset)||double.IsInfinity(offset))throw new ArgumentException("Недопустимое смещение.");
            if(Math.Abs(offset)<=_tol)offset=0;
            if(_units.TryGetValue(unit,out var existing))
            {
                if(Math.Abs(existing-offset)>_tol)
                    throw new InvalidOperationException("Элемент/группа "+unit+" требует разных смещений. Сохранить группу или прямой участок и выставить этот зазор одновременно невозможно.");
                return;
            }
            _units.Add(unit,offset);
        }
        internal static bool SamePeers(Dictionary<(long,int),double> before,Dictionary<(long,int),double> after,double tol)
        {
            if(before.Count!=after.Count)return false;
            foreach(var p in before)
                if(!after.TryGetValue(p.Key,out var distance)||double.IsNaN(distance)||double.IsInfinity(distance)||distance>p.Value+tol)return false;
            return true;
        }
        internal IEnumerable<Tuple<double,List<long>>> Batches()
        {
            // Exact equal offsets only; avoid accumulating tolerances across a batch.
            return _units.Where(x=>x.Value!=0).GroupBy(x=>x.Value).OrderBy(g=>g.Key)
                .Select(g=>Tuple.Create(g.Key,g.Select(x=>x.Key).OrderBy(x=>x).ToList()));
        }
    }
}
