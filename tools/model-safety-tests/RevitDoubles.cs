// Minimal Revit API doubles for executing the production topology/rollback policy.
// These are deliberately NOT a Revit engine, geometry test or native transaction test.
namespace Autodesk.Revit.DB
{
    public record ElementId(long Value);
    public enum ConnectorType { End, Curve, Physical, Logical }
    public enum FailureSeverity { Warning, Error, DocumentCorruption }
    public enum FailureProcessingResult { Continue, ProceedWithRollBack }
    public interface IFailuresPreprocessor { FailureProcessingResult PreprocessFailures(FailuresAccessor accessor); }
    public class FailureMessageAccessor
    {
        public FailureSeverity Severity;
        public string Description = "";
        public FailureSeverity GetSeverity() => Severity;
        public string GetDescriptionText() => Description;
    }
    public class FailuresAccessor
    {
        public List<FailureMessageAccessor> Messages = new();
        public IEnumerable<FailureMessageAccessor> GetFailureMessages() => Messages;
    }
    public class FailureHandlingOptions
    {
        public IFailuresPreprocessor Guard;
        public bool Clear, Modal;
        public void SetFailuresPreprocessor(IFailuresPreprocessor guard) => Guard = guard;
        public void SetClearAfterRollback(bool value) => Clear = value;
        public void SetForcedModalHandling(bool value) => Modal = value;
    }
    public class Transaction
    {
        public FailureHandlingOptions Options = new();
        public FailureHandlingOptions GetFailureHandlingOptions() => Options;
        public void SetFailureHandlingOptions(FailureHandlingOptions options) => Options = options;
    }
    public class Document
    {
        public Dictionary<ElementId, Element> Elements = new();
        public Element GetElement(ElementId id) => Elements.GetValueOrDefault(id);
    }
    public class Element
    {
        public ElementId Id;
        public bool IsValidObject = true;
    }
    public class MEPSystem : Element { }
    public class ConnectorManager { public List<Connector> Connectors = new(); }
    public class MEPModel { public ConnectorManager ConnectorManager = new(); }
    public class MEPCurve : Element { public ConnectorManager ConnectorManager = new(); }
    public class FabricationPart : Element { public ConnectorManager ConnectorManager = new(); }
    public class FamilyInstance : Element { public MEPModel MEPModel = new(); }
    public class Connector
    {
        public Element Owner;
        public int Id;
        public ConnectorType ConnectorType = ConnectorType.End;
        public List<Connector> AllRefs = new();
        public HashSet<Connector> Connected = new();
        public bool IsConnected => Connected.Count > 0;
        public bool IsConnectedTo(Connector other) => Connected.Contains(other);
        public void Connect(Connector other)
        {
            Connected.Add(other); other.Connected.Add(this);
            AllRefs.Add(other); other.AllRefs.Add(this);
        }
        // Keep AllRefs deliberately stale, showing why IsConnectedTo is necessary.
        public void Disconnect(Connector other)
        {
            Connected.Remove(other); other.Connected.Remove(this);
        }
    }
}
