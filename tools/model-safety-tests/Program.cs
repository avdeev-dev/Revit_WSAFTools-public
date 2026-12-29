using Autodesk.Revit.DB;
using VKiPT.Utilities;

static void Pass(bool ok, string description)
{
    if (!ok) throw new Exception("FAIL " + description);
    Console.WriteLine("PASS " + description);
}
static bool Reject(Action verify)
{
    try { verify(); return false; }
    catch (InvalidOperationException) { return true; }
}
static (Document doc, MEPCurve a, MEPCurve b, MEPCurve c, Connector a1, Connector a2, Connector b1, Connector b2, Connector c1) Network()
{
    var doc = new Document();
    MEPCurve Pipe(long id) { var pipe = new MEPCurve { Id = new ElementId(id) }; doc.Elements[pipe.Id] = pipe; return pipe; }
    Connector Port(MEPCurve owner, int id)
    { var port = new Connector { Owner = owner, Id = id }; owner.ConnectorManager.Connectors.Add(port); return port; }
    var a = Pipe(1); var b = Pipe(2); var c = Pipe(3);
    var a1 = Port(a, 1); var a2 = Port(a, 2); var b1 = Port(b, 1); var b2 = Port(b, 2); var c1 = Port(c, 1);
    a1.Connect(b1); b2.Connect(c1);
    return (doc,a,b,c,a1,a2,b1,b2,c1);
}
// All changed elements and their internal/external physical topology.
{
    var n = Network();
    var snapshot = ConnectorTopologySnapshot.Capture(n.doc, new [] { n.a.Id, n.b.Id });
    Pass(!Reject(() => snapshot.Verify(n.doc)), "unchanged internal and external topology accepted");
    n.a1.Disconnect(n.b1);
    Pass(Reject(() => snapshot.Verify(n.doc)), "disconnected internal edge rejected despite stale AllRefs");
}
{
    var n = Network();
    var snapshot = ConnectorTopologySnapshot.Capture(n.doc, new [] { n.a.Id, n.b.Id });
    n.b2.Disconnect(n.c1);
    Pass(Reject(() => snapshot.Verify(n.doc)), "disconnected external edge rejected");
}
{
    var n = Network();
    var snapshot = ConnectorTopologySnapshot.Capture(n.doc, new [] { n.a.Id });
    n.a2.Connect(n.c1);
    Pass(Reject(() => snapshot.Verify(n.doc)), "unexpected connection on formerly free port rejected");
}
{
    var n = Network();
    var snapshot = ConnectorTopologySnapshot.Capture(n.doc, new [] { n.a.Id });
    n.a1.Disconnect(n.b1); n.a1.Connect(n.b2);
    Pass(Reject(() => snapshot.Verify(n.doc)), "same neighboring element but different port rejected");
}
{
    var n = Network();
    var snapshot = ConnectorTopologySnapshot.Capture(n.doc, new [] { n.a.Id });
    n.a.ConnectorManager.Connectors.Remove(n.a2);
    Pass(Reject(() => snapshot.Verify(n.doc)), "missing unconnected port rejected");
}
{
    var n = Network();
    var snapshot = ConnectorTopologySnapshot.Capture(n.doc, new [] { n.a.Id });
    var system = new MEPSystem { Id = new ElementId(4) };
    n.a2.Connect(new Connector { Owner = system, Id = 1, ConnectorType = ConnectorType.Logical });
    Pass(!Reject(() => snapshot.Verify(n.doc)), "logical system references are not physical pipe topology");
    n.doc.Elements.Remove(n.a.Id);
    Pass(Reject(() => snapshot.Verify(n.doc)), "missing selected element rejected");
}
{
    var transaction = new Transaction();
    var guard = ModelEditSafety.Attach(transaction);
    Pass(transaction.Options.Clear && transaction.Options.Modal && transaction.Options.Guard == guard, "guard scoped to one transaction and rollback messages cleared");
    var failures = new FailuresAccessor();
    failures.Messages.Add(new FailureMessageAccessor { Severity = FailureSeverity.Warning });
    Pass(guard.PreprocessFailures(failures) == FailureProcessingResult.Continue, "ordinary warnings remain visible");
    failures.Messages.Add(new FailureMessageAccessor { Severity = FailureSeverity.Error, Description = "rejected edit" });
    Pass(guard.PreprocessFailures(failures) == FailureProcessingResult.ProceedWithRollBack && guard.Reason == "rejected edit", "engineering error rolls back, does not delete elements");
    failures.Messages.Clear();
    failures.Messages.Add(new FailureMessageAccessor { Severity = FailureSeverity.DocumentCorruption });
    Pass(guard.PreprocessFailures(failures) == FailureProcessingResult.ProceedWithRollBack, "corruption failure rolls back");
}

InsulationPolicyTests.Run();
