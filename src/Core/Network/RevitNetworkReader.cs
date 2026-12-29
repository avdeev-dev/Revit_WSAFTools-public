using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;

namespace VKiPT.Utilities.Network
{
    internal static class RevitNetworkReader
    {
        internal const int Limit = 10000;
        static readonly TimeSpan Budget = TimeSpan.FromSeconds(25);
        static readonly List<BuiltInCategory> Categories = new List<BuiltInCategory>
        {
            BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_FlexPipeCurves,
            BuiltInCategory.OST_PipeFitting, BuiltInCategory.OST_PipeAccessory
        };

        internal static NetworkSnapshot Read(Document doc, ICollection<ElementId> selected)
        {
            var watch = Stopwatch.StartNew();
            var s = new NetworkSnapshot { Scope = selected == null ? "Активная модель" : "Выбранные элементы" };
            using (var collector = selected == null ? new FilteredElementCollector(doc) : new FilteredElementCollector(doc, selected))
            {
                var ids = collector.WhereElementIsNotElementType().WherePasses(new ElementMulticategoryFilter(Categories)).ToElementIds();
                if (ids.Count > Limit) throw new InvalidOperationException("Более 10 000 элементов. Выберите меньший участок.");
                var scope = new HashSet<long>(ids.Select(id => id.Value));
                foreach (var id in ids)
                {
                    Check(watch);
                    var n = new NetworkNode { Id = id.Value };
                    s.Nodes.Add(n);
                    try
                    {
                        var e = doc.GetElement(id);
                        if (e == null) throw new InvalidOperationException("Элемент недоступен.");
                        n.Name = e.Name ?? "";
                        n.Category = e.Category?.Name ?? "";
                        ConnectorManager manager = e is MEPCurve curve ? curve.ConnectorManager :
                            (e as FamilyInstance)?.MEPModel?.ConnectorManager;
                        if (manager == null) throw new InvalidOperationException("Нет диспетчера коннекторов.");
                        foreach (Connector port in manager.Connectors)
                        {
                            Check(watch);
                            if (port == null) continue;
                            try
                            {
                                if (!Physical(port)) continue;
                                n.Ports++;
                                if (!port.IsConnected)
                                {
                                    n.Open++;
                                    CaptureGap(s, e, port);
                                    Note(s, n, port, "Открытый конец", "Соединение отсутствует; возможно предусмотрено проектом.");
                                    continue;
                                }
                                bool found = false, boundary = false;
                                foreach (Connector other in port.AllRefs)
                                {
                                    Check(watch);
                                    if (other == null || !Physical(other)) continue;
                                    var owner = other.Owner;
                                    if (owner == null || !port.IsConnectedTo(other)) continue;
                                    bool sameDocument=Equals(owner.Document,doc);
                                    if(sameDocument&&owner.Id.Value==n.Id)continue;
                                    found = true;
                                    if (sameDocument&&scope.Contains(owner.Id.Value)) n.Links.Add(owner.Id.Value);
                                    else boundary = true;
                                }
                                if (boundary)
                                {
                                    n.Boundary++;
                                    Note(s, n, port, "Граница области", "Физическая связь за пределами графа или в другом документе.");
                                }
                                if (!found)
                                {
                                    n.Unknown++;
                                    Note(s, n, port, "Не определено", "IsConnected=true, но физическая ссылка не подтверждена.");
                                }
                            }
                            catch (TimeoutException) { throw; }
                            catch (Exception ex)
                            {
                                n.Unknown++;
                                Note(s, n, port, "Не определено", ex.Message);
                            }
                        }
                        if (n.Ports == 0) Note(s, n, null, "Нет данных", "Нет распознанных физических коннекторов трубопроводов.");
                    }
                    catch (TimeoutException) { throw; }
                    catch (Exception ex) { n.Unknown++; Note(s, n, null, "Не определено", ex.Message); }
                }
            }
            Check(watch);
            s.ReadMilliseconds=watch.ElapsedMilliseconds;
            NetworkGraph.Assign(s,()=>Check(watch));
            Check(watch);
            long graphEnd=watch.ElapsedMilliseconds;
            s.GraphMilliseconds=graphEnd-s.ReadMilliseconds;
            s.Gaps = NetworkGapSearch.Find(s.GapEnds,()=>Check(watch));
            Check(watch);
            s.GapMilliseconds=watch.ElapsedMilliseconds-graphEnd;
            s.GapEnds.Clear();
            return s;
        }

        static void CaptureGap(NetworkSnapshot s, Element e, Connector port)
        {
            try
            {
                if (e is Pipe && (e.Location as LocationCurve)?.Curve is Line &&
                    port.ConnectorType == ConnectorType.End && port.Shape == ConnectorProfileType.Round)
                {
                    var system = e.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsElementId();
                    if (system != null && system.Value > 0)
                    {
                        var p = port.Origin;
                        var d = port.CoordinateSystem.BasisZ.Normalize();
                        var endpoint = new GapEnd
                        {
                            Id = e.Id.Value, Port = port.Id, SystemType = system.Value,
                            Position = new Vec3(Mm(p.X), Mm(p.Y), Mm(p.Z)),
                            Direction = new Vec3(d.X,d.Y,d.Z), Diameter = Mm(2 * port.Radius)
                        };
                        if (endpoint.Valid) { s.GapEnds.Add(endpoint); return; }
                    }
                }
            }
            catch { /* Insufficient geometry is not evidence of a break. */ }
            s.GapExcluded++;
        }

        static double Mm(double value) => UnitUtils.ConvertFromInternalUnits(value, UnitTypeId.Millimeters);

        static void Check(Stopwatch watch)
        {
            if (watch.Elapsed > Budget) throw new TimeoutException("Лимит времени анализа. Выберите меньший участок; частичный отчёт не выводится.");
        }

        static bool Physical(Connector c)
        {
            if (c.Domain != Domain.DomainPiping) return false;
            var type = c.ConnectorType;
            return type == ConnectorType.End || type == ConnectorType.Curve || type == ConnectorType.Physical;
        }

        static void Note(NetworkSnapshot s, NetworkNode n, Connector c, string state, string detail)
        {
            var item = new NetworkNote { Id = n.Id, State = state, Detail = detail };
            try
            {
                if (c != null)
                {
                    var p = c.Origin;
                    item.X = UnitUtils.ConvertFromInternalUnits(p.X, UnitTypeId.Millimeters);
                    item.Y = UnitUtils.ConvertFromInternalUnits(p.Y, UnitTypeId.Millimeters);
                    item.Z = UnitUtils.ConvertFromInternalUnits(p.Z, UnitTypeId.Millimeters);
                }
            }
            catch { /* Coordinates optional. */ }
            s.Notes.Add(item);
        }
    }
}
