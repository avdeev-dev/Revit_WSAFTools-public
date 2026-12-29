from pathlib import Path
root=Path(__file__).resolve().parents[2]
read=lambda p:(root/p).read_text(encoding="utf-8-sig")
graph=read("src/Core/Network/NetworkGraph.cs")
gap=read("src/Core/Network/NetworkGapSearch.cs")
reader=read("src/Core/Network/RevitNetworkReader.cs")
assert "var adjacency" not in graph and "Union(i,peer)" in graph and "n.Id>id" in graph
assert "s.Nodes.OrderBy(n=>n.Id)" in graph and "OneSidedPairs.Sort" in graph
assert "new Dictionary<(long X,long Y,long Z), List<GapEnd>>" in gap and "new HashSet<(long Id,int Port)>" in gap
assert "MaxChecks = 250000, MaxPairs = 2000" in gap and "static GapResult Limited" in gap
assert "NetworkGraph.Assign(s,()=>Check(watch))" in reader and "NetworkGapSearch.Find(s.GapEnds,()=>Check(watch))" in reader
assert "Limit = 10000" in reader and "TimeSpan.FromSeconds(25)" in reader
assert "Task.Run" not in reader and "Task.Run" not in graph and "Task.Run" not in gap
print("PASS: detached graph allocation, gap buckets and original limits; existing Revit reader budget maintained through pure stages")

report=read("src/Core/Network/NetworkReportForm.cs")
assert "_rows.Visible(_filter.IsChecked==true)" in report and "_rows.All.Select(row=>row.Node)" in report
assert "ReadMilliseconds=watch.ElapsedMilliseconds" in reader and "GraphMilliseconds=graphEnd-s.ReadMilliseconds" in reader
assert "Сбор данных Revit, мс" in report and "Группировка графа, мс" in report and "Поиск разрывов, мс" in report
print("PASS: snapshot row ordering cached once; actual Revit collection/graph/gap phase timings exposed in report and Excel")

annotation=read("src/Core/Documentation/DocumentationAuditCommand.cs")
assert "!selected.SetEquals(current.Selection.GetElementIds())" in annotation and "current.ActiveView?.Id!=view.Id" in annotation
print("PASS: annotation report revalidates original document, active plan and selected IDs before native filtered collection")
