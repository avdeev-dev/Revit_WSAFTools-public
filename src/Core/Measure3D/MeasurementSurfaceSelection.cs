using Autodesk.Revit.DB;
using Autodesk.Revit.UI.Selection;

namespace VKiPT.Utilities
{
    // One surface-pick operation. A loaded link is an additional source only,
    // never a replacement for selecting an element in the active document.
    internal sealed class MeasurementSurfaceSelection : ISelectionFilter
    {
        readonly Document document;
        readonly bool allowLinks;
        internal MeasurementSurfaceSelection(Document document,bool allowLinks)
        {this.document=document;this.allowLinks=allowLinks;}

        public bool AllowElement(Element element)
        {
            try
            {
                if(element==null||!element.IsValidObject||!element.Document.Equals(document))return false;
                return !(element is RevitLinkInstance link)||allowLinks&&link.GetLinkDocument()!=null;
            }
            catch{return false;}
        }

        public bool AllowReference(Reference reference,XYZ position)
        {
            try
            {
                if(reference==null||reference.ElementId==ElementId.InvalidElementId)return false;
                var host=document.GetElement(reference.ElementId);
                if(!AllowElement(host))return false;
                if(host is RevitLinkInstance link)
                {
                    if(!allowLinks||reference.LinkedElementId==ElementId.InvalidElementId)return false;
                    var target=link.GetLinkDocument()?.GetElement(reference.LinkedElementId);
                    // Nested link instances and invalid targets cannot be
                    // resolved safely by the measurement geometry adapter.
                    return target!=null&&target.IsValidObject&&!(target is RevitLinkInstance);
                }
                return reference.LinkedElementId==ElementId.InvalidElementId;
            }
            catch{return false;}
        }
    }
}
