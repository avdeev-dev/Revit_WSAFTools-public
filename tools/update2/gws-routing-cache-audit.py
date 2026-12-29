"""Static scope/cancellation guards; no Revit model or live geometry test."""
from pathlib import Path

root = Path(__file__).resolve().parents[2]
planner = (root / "src/Shared/GwsRoutePlanner.cs").read_text(encoding="utf-8")
analyzer = (root / "src/Core/GwsLength/GwsLengthAnalyzer.cs").read_text(encoding="utf-8")
command = (root / "src/Core/GwsLength/GwsLengthCommand.cs").read_text(encoding="utf-8")
checks = {
    "GWS expansion cache is per detached pair search and bounded":
        "new RouteExpansionCache(clearanceMm,metrics)" in planner and
        "if(expanded.Count<Capacity)expanded.Add(footprint,value);" in planner and
        "const int Capacity=4096;" in planner,
    "GWS bounded solver and cancellation remain in use":
        "Math.Max(0,cap-pair.extra),maxNodes,cancelRequested,expansionCache);" in planner and
        "if(nodes.Count>=maxNodes)" in planner and "foreach(var o in CheckedObstacles())" in planner,
    "GWS raw cache is exact and incomplete probes retry":
        "var key=Tuple.Create(x,y,lower,upper);" in planner and
        "if(evidence.Complete&&known.Count<Capacity&&budget.TryReserve())known.Add(key,evidence);" in planner and
        "const int Capacity=256;" in planner,
    "GWS vertical cache has one bounded operation-wide budget":
        "const int Capacity=16384;" in planner and
        "var verticalCacheBudget=new VerticalAxisCacheBudget();" in analyzer and
        "new VerticalAxisProbeCache(cacheBudget);" in analyzer and
        analyzer.count("verticalCacheBudget,out string")==2,
    "GWS axis collision verdict is recomputed per shaft, not cached":
        "obstacle.AxisEvidence.Get(x,y,lower,upper," in analyzer and
        "ClassifyVerticalAxis(rawEvidence.Complete,rawEvidence.Intersects,false,matched)" in analyzer,
    "GWS Solid probe remains separate from pure worker with cancellation":
        "VerticalAxisProbe ProbeVerticalObstacle(" in analyzer and
        "solid.IntersectWithCurve(line,opts)" in analyzer and
        "Task.Run(()=>GwsRoutePlanner.FindBestEndpointRoute(" in analyzer and
        "Autodesk.Revit" not in planner and
        "catch(OperationCanceledException){throw;}" in analyzer,
    "GWS source mutation still aborts guarded analysis":
        "revitApplication.DocumentChanged+=onChanged;" in command and
        "revitApplication.DocumentChanged-=onChanged;" in command and
        "!modelChanged" in command,
}
for name, passed in checks.items():
    if not passed:
        raise AssertionError(name)
    print("PASS:", name)
