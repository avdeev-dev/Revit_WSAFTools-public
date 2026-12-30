using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using VKiPT.Utilities;

int count = 0;
void Check(bool ok, string label)
{
    if (!ok) throw new Exception(label);
    Console.WriteLine("PASS " + label); count++;
}
(UIApplication ui, View3D view) Fixture()
{
    var doc = new Document();
    var view = new View3D { Document = doc, Id = new ElementId(101) };
    var ui = new UIApplication { ActiveUIDocument = new UIDocument { Document = doc, ActiveView = view } };
    RevitCommandId.Missing = false;
    RevitCommandId.LastLookup = PostableCommand.LinearDimension;
    return (ui,view);
}
void Denied(string label, Action<UIApplication,View3D> configure, string expected, int canPost = 0)
{
    var f = Fixture(); configure(f.ui, f.view);
    try { MeasurementNativeDimension.Post(f.ui, f.view); }
    catch (InvalidOperationException ex)
    {
        Check(f.ui.PostCalls == 0 && f.ui.CanPostCalls == canPost && ex.Message.Contains(expected), label);
        return;
    }
    throw new Exception("Unexpectedly dispatched: " + label);
}
Denied("no active document", (u,v)=>u.ActiveUIDocument=null, "исходный пространственный вид");
Denied("stale view", (u,v)=>v.IsValidObject=false, "исходный пространственный вид");
Denied("template", (u,v)=>v.IsTemplate=true, "исходный пространственный вид");
Denied("family", (u,v)=>v.Document.IsFamilyDocument=true, "исходный пространственный вид");
Denied("changed document", (u,v)=>u.ActiveUIDocument.Document=new Document(), "исходный пространственный вид");
Denied("changed view", (u,v)=>u.ActiveUIDocument.ActiveView=new View3D{Id=new ElementId(202)}, "исходный пространственный вид");
Denied("perspective", (u,v)=>v.IsPerspective=true, "ортогональную проекцию");
Denied("read-only document", (u,v)=>v.Document.IsReadOnly=true, "нельзя изменить документ");
Denied("existing transaction", (u,v)=>v.Document.IsModifiable=true, "нельзя изменить документ");
Denied("native command ID missing", (u,v)=>RevitCommandId.Missing=true, "недоступен");
Denied("CanPost denial", (u,v)=>u.CanPost=false, "недоступен", 1);
var good = Fixture();
MeasurementNativeDimension.Post(good.ui, good.view);
Check(RevitCommandId.LastLookup == PostableCommand.AlignedDimension && good.ui.CanPostCalls == 1 && good.ui.PostCalls == 1 &&
      ReferenceEquals(good.ui.Checked, good.ui.Posted), "exact aligned dimension command posted once after CanPost");
void PostRejected(Exception error, string expected, string label)
{
    var f = Fixture(); f.ui.PostError = error;
    try { MeasurementNativeDimension.Post(f.ui,f.view); }
    catch (InvalidOperationException ex)
    {
        Check(ex.Message.Contains(expected) && ReferenceEquals(ex.InnerException,error) && f.ui.PostCalls == 1, label);
        return;
    }
    throw new Exception("Unexpectedly successful: " + label);
}
PostRejected(new Autodesk.Revit.Exceptions.ArgumentException(), "не принял команду", "native post not accepted");
PostRejected(new Autodesk.Revit.Exceptions.InvalidOperationException(), "ожидает другую команду", "native command queue busy");
Console.WriteLine($"{count} adapter dispatch checks passed (test doubles, not live Revit)");
