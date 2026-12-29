using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    /// <summary>Engineering edits must never resolve failures by deleting model elements.</summary>
    internal sealed class ModelEditSafety : IFailuresPreprocessor
    {
        internal string Reason { get; private set; } = "";

        internal static ModelEditSafety Attach(Transaction transaction)
        {
            var guard = new ModelEditSafety();
            var options = transaction.GetFailureHandlingOptions();
            options.SetFailuresPreprocessor(guard);
            options.SetClearAfterRollback(true);
            options.SetForcedModalHandling(true);
            transaction.SetFailureHandlingOptions(options);
            return guard;
        }

        public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
        {
            foreach (var failure in accessor.GetFailureMessages())
            {
                if (failure.GetSeverity() == FailureSeverity.Warning)
                    continue; // preserve Revit warnings; never silently delete engineering elements
                Reason = failure.GetDescriptionText();
                return FailureProcessingResult.ProceedWithRollBack;
            }
            return FailureProcessingResult.Continue;
        }
    }

    /// <summary>A bounded, exact snapshot of all physical ports and incident edges of the edited elements.
    /// No API objects are retained across regeneration or transaction boundaries.</summary>
    internal sealed class ConnectorTopologySnapshot
    {
        readonly HashSet<(long owner, int port)> _ports = new HashSet<(long, int)>();
        readonly HashSet<(long owner, int port, long peer, int peerPort)> _edges = new HashSet<(long, int, long, int)>();
        readonly ElementId[] _ids;

        ConnectorTopologySnapshot(IEnumerable<ElementId> ids) { _ids = ids.Distinct().ToArray(); }

        internal static bool Physical(Connector connector) => connector != null &&
            (connector.ConnectorType == ConnectorType.End || connector.ConnectorType == ConnectorType.Curve ||
             connector.ConnectorType == ConnectorType.Physical);

        internal static ConnectorManager Manager(Element element)
        {
            if (element is MEPCurve curve) return curve.ConnectorManager;
            if (element is FamilyInstance family) return family.MEPModel?.ConnectorManager;
            if (element is FabricationPart part) return part.ConnectorManager;
            return null;
        }

        internal static ConnectorTopologySnapshot Capture(Document doc, IEnumerable<ElementId> ids)
        {
            var snapshot = new ConnectorTopologySnapshot(ids);
            foreach (var id in snapshot._ids)
            {
                var element = doc.GetElement(id);
                if (element == null || !element.IsValidObject)
                    throw new InvalidOperationException($"Элемент {id.Value} недоступен для проверки соединений.");
                var manager = Manager(element);
                if (manager == null) continue;
                foreach (Connector connector in manager.Connectors)
                {
                    if (!Physical(connector)) continue;
                    snapshot._ports.Add((id.Value, connector.Id));
                    if (!connector.IsConnected) continue;
                    foreach (Connector peer in connector.AllRefs)
                    {
                        if (!Physical(peer) || peer.Owner == null || peer.Owner.Id == id || peer.Owner is MEPSystem)
                            continue;
                        if (!connector.IsConnectedTo(peer)) continue;
                        snapshot._edges.Add((id.Value, connector.Id, peer.Owner.Id.Value, peer.Id));
                    }
                }
            }
            return snapshot;
        }

        internal void Verify(Document doc)
        {
            var actual = Capture(doc, _ids);
            if (!_ports.SetEquals(actual._ports) || !_edges.SetEquals(actual._edges))
            {
                int lost = _edges.Except(actual._edges).Count();
                int added = actual._edges.Except(_edges).Count();
                throw new InvalidOperationException($"Операция отменена: изменились соединители или топология сети (исчезло связей: {lost}, новых: {added}).");
            }
        }
    }
}
