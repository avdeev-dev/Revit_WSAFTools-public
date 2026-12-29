"""Static regression guards for the GWS API/worker cancellation boundary.

This complements, but cannot replace, the Revit 2024 live cancellation test.
"""
from pathlib import Path

root = Path(__file__).resolve().parents[2]
command = (root / "src/Core/GwsLength/GwsLengthCommand.cs").read_text(encoding="utf-8")
analyzer = (root / "src/Core/GwsLength/GwsLengthAnalyzer.cs").read_text(encoding="utf-8")
renderer = (root / "src/Core/GwsLength/GwsLengthRenderer.cs").read_text(encoding="utf-8")

checks = {
    "GWS analysis receives guarded progress": "guardedProgress, () => progress.CancelRequested" in command,
    "GWS rendering receives guarded progress": "settings, guardedProgress," in command,
    "GWS each Phase and Report validates context before and after": all(
        text in command for text in (
            "verify();progress.Phase(text,total);verify();",
            "verify();progress.Report(current);verify();",
        )
    ),
    "GWS linked document instance and transform are validated": all(
        text in command for text in (
            "source.Doc.IsValidObject",
            "source.Instance.GetLinkDocument()==source.Doc",
            "w.Item1.Instance.GetTotalTransform().AlmostEqual(w.Item2)",
        )
    ) and "foreach(var source in shaftSources)watchSource?.Invoke(source);" in analyzer,
    "GWS detects model changes and unregisters handler": all(
        text in command for text in ("revitApplication.DocumentChanged+=onChanged;", "!modelChanged",
                                     "revitApplication.DocumentChanged-=onChanged;")
    ),
    "GWS worker is isolated and drained": all(
        text in analyzer for text in (
            "static RoutePlan SearchDetached(RoutePoint",
            "Task.Run(()=>GwsRoutePlanner.FindBestEndpointRoute(",
            "()=>token.IsCancellationRequested",
            "if(!worker.IsCompleted)cancel.Cancel();",
            "worker.GetAwaiter().GetResult();",
        )
    ),
    "GWS cancellation not swallowed by geometry fallback":
        analyzer.count("catch(OperationCanceledException){throw;}") >= 2,
    "GWS vertical collision uses actual solids in API context and rejects fabricated path":
        "CheckVerticalAxis(plan.Points.First()" in analyzer and "CheckVerticalAxis(plan.Points.Last()" in analyzer and
        "solid.IntersectWithCurve(line,opts)" in analyzer and "candidate.Plan=null;" in analyzer and
        "route.VerticalEvidence!=VerticalAxisEvidence.Blocked" in renderer,
    "GWS partial obstacle geometry and route limits are explicit":
        "!obstacle.SolidsComplete" in analyzer and "plan.EndpointPairsLimited" in analyzer and
        "plan.ShortestWithinSearchProven" in analyzer,
    "GWS delete-old step checks cancellation":
        "DeleteOld(doc, view, schema,Checkpoint)" in renderer and "if (ids.Count > 0) doc.Delete(ids);" in renderer,
    "GWS commit verifies cancellation and context":
        "if(progress.CancelRequested)throw new OperationCanceledException(\"Расчёт отменён.\");\n                            VerifyContext();\n                            if (transaction.Commit()" in command,
}
for name, passed in checks.items():
    if not passed:
        raise AssertionError(name)
    print("PASS:", name)
