// Test doubles model the selection contract, not native cursor/selection behavior.
namespace Autodesk.Revit.DB
{
    public sealed class ElementId
    {
        readonly long value;
        public ElementId(long value){this.value=value;}
        public static ElementId InvalidElementId {get;}=new ElementId(-1);
        public override bool Equals(object obj)=>obj is ElementId id&&id.value==value;
        public override int GetHashCode()=>value.GetHashCode();
        public static bool operator ==(ElementId a,ElementId b)=>object.Equals(a,b);
        public static bool operator !=(ElementId a,ElementId b)=>!(a==b);
    }
    public sealed class Document
    {
        public readonly Dictionary<ElementId,Element> Elements=new();
        public Element GetElement(ElementId id)=>Elements.TryGetValue(id,out var e)?e:null;
    }
    public class Element
    {
        public Document Document {get;set;}
        public bool IsValidObject {get;set;}=true;
    }
    public class RevitLinkInstance:Element
    {
        public Document Linked {get;set;}
        public Document GetLinkDocument()=>Linked;
    }
    public sealed class Reference
    {
        public ElementId ElementId {get;set;}
        public ElementId LinkedElementId {get;set;}=ElementId.InvalidElementId;
    }
    public sealed class XYZ {}
}
namespace Autodesk.Revit.UI.Selection
{
    using Autodesk.Revit.DB;
    public interface ISelectionFilter
    {
        bool AllowElement(Element e);
        bool AllowReference(Reference r,XYZ p);
    }
}
