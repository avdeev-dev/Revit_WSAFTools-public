// Minimal read-only API doubles: not a Revit engine, native dialog or transaction test.
namespace Autodesk.Revit.DB
{
    public record ElementId(long Value) { public static ElementId InvalidElementId=new(-1); }
    public enum StorageType{None,String,Integer,Double,ElementId}
    public class Element
    {
        public ElementId Id,TypeId=ElementId.InvalidElementId;
        public ElementId GetTypeId()=>TypeId;
    }
    public class ElementType:Element{}
    public class Parameter
    {
        public ElementId Id;
        public StorageType StorageType;
        public bool IsReadOnly;
        public string Value;
        public string AsString()=>Value;
        public string AsValueString()=>Value;
    }
    public class Document{public List<Element> Elements=new();}
    public class FilteredElementCollector:IDisposable,IEnumerable<Element>
    {
        readonly Document doc;
        public FilteredElementCollector(Document value){doc=value;}
        public FilteredElementCollector WhereElementIsNotElementType()=>this;
        public IEnumerator<Element> GetEnumerator()=>doc.Elements.Where(e=>e is not ElementType).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()=>GetEnumerator();
        public void Dispose(){}
    }
}
namespace VKiPT.Utilities
{
    public class FpError{public long Id;public string What,Reason;}
}
