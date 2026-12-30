using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI.Selection;

namespace VKiPT.Utilities
{
    // One surface-pick operation. A loaded link is an additional source only,
    // never a replacement for selecting an element in the active document.
    internal sealed class MeasurementSurfaceSelection : ISelectionFilter
    {
        readonly Document document;
        readonly bool allowLinks,physicalOnly;
        internal MeasurementSurfaceSelection(Document document,bool allowLinks,bool physicalOnly=false)
        {this.document=document;this.allowLinks=allowLinks;this.physicalOnly=physicalOnly;}

        // Model categories contain physical BIM geometry, but also virtual
        // spatial/coordination objects. Explicitly exclude those without
        // narrowing architecture, structure and MEP to a brittle allowlist
        // (parts, generic families, DirectShape and finishes are valid).
        // Compare Revit IDs/type metadata, never localized category names,
        // never enumerate geometry, bounding boxes or collectors on hover.
        static readonly HashSet<long> NonPhysicalCategories=new HashSet<long>
        {
            (long)BuiltInCategory.OST_Levels,(long)BuiltInCategory.OST_Grids,
            (long)BuiltInCategory.OST_GridChains,(long)BuiltInCategory.OST_CLines,
            (long)BuiltInCategory.OST_ReferenceLines,(long)BuiltInCategory.OST_ReferencePoints,
            (long)BuiltInCategory.OST_Lines,(long)BuiltInCategory.OST_SketchLines,
            (long)BuiltInCategory.OST_CenterLines,(long)BuiltInCategory.OST_IOSConstructionLine,
            (long)BuiltInCategory.OST_SitePropertyLineSegment,
            (long)BuiltInCategory.OST_TextNotes,(long)BuiltInCategory.OST_ModelText,
            (long)BuiltInCategory.OST_Dimensions,
            (long)BuiltInCategory.OST_AreaSchemeLines,(long)BuiltInCategory.OST_RoomSeparationLines,
            (long)BuiltInCategory.OST_MEPSpaceSeparationLines,
            (long)BuiltInCategory.OST_VolumeOfInterest,(long)BuiltInCategory.OST_SectionBox,
            (long)BuiltInCategory.OST_CropBoundary,(long)BuiltInCategory.OST_Cameras,
            (long)BuiltInCategory.OST_Views,(long)BuiltInCategory.OST_GuideGrid,
            (long)BuiltInCategory.OST_Rooms,(long)BuiltInCategory.OST_Areas,
            (long)BuiltInCategory.OST_MEPSpaces,(long)BuiltInCategory.OST_HVAC_Zones,
            (long)BuiltInCategory.OST_MEPSystemZone,(long)BuiltInCategory.OST_AnalyticSpaces,
            (long)BuiltInCategory.OST_MassZone,(long)BuiltInCategory.OST_AreaSchemes,
            (long)BuiltInCategory.OST_ZoneSchemes,
            (long)BuiltInCategory.OST_ProjectBasePoint,(long)BuiltInCategory.OST_SharedBasePoint,
            (long)BuiltInCategory.OST_LinkBasePoint,(long)BuiltInCategory.OST_RvtLinks,
            (long)BuiltInCategory.OST_IOSModelGroups,(long)BuiltInCategory.OST_Assemblies,
            (long)BuiltInCategory.OST_DuctSystem,(long)BuiltInCategory.OST_PipingSystem,
            (long)BuiltInCategory.OST_ElectricalCircuit,(long)BuiltInCategory.OST_SwitchSystem,
            (long)BuiltInCategory.OST_PathOfTravelLines,(long)BuiltInCategory.OST_ConnectorElem,
            (long)BuiltInCategory.OST_AnalyticalNodes,(long)BuiltInCategory.OST_AnalyticalRigidLinks,
            (long)BuiltInCategory.OST_AnalyticalMember,(long)BuiltInCategory.OST_AnalyticalPanel,
            (long)BuiltInCategory.OST_AnalyticalOpening,
            (long)BuiltInCategory.OST_PointClouds,(long)BuiltInCategory.OST_Coordination_Model
        };
        static bool IsPhysical(Element element)
        {
            if(element.ViewSpecific||element is ElementType||element is View||
                element is DatumPlane||element is ReferencePlane||element is MultiSegmentGrid||
                element is CurveElement||element is SketchPlane||element is Sketch||
                element is ReferencePoint||element is BasePoint||element is InternalOrigin||
                element is SpatialElement||element is Autodesk.Revit.DB.Structure.AnalyticalElement||
                element is MEPSystem||element is ConnectorElement||
                element is Group||element is AssemblyInstance||element is RevitLinkInstance||
                element is ImportInstance||element is PointCloudInstance||
                element is CurtainGridLine||element is Opening||element is Autodesk.Revit.DB.Analysis.PathOfTravel||
                element is TextNote||element is ModelText||element is Dimension||
                element is IndependentTag||element is AnnotationSymbol||element is PropertyLine)
                return false;
            var category=element.Category;
            return category!=null&&category.CategoryType==CategoryType.Model&&
                !NonPhysicalCategories.Contains(category.Id.Value);
        }

        public bool AllowElement(Element element)
        {
            try
            {
                if(element==null||!element.IsValidObject||!element.Document.Equals(document))return false;
                if(element is RevitLinkInstance link)return allowLinks&&link.GetLinkDocument()!=null;
                return !physicalOnly||IsPhysical(element);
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
                    var linked=link.GetLinkDocument();
                    var target=linked?.GetElement(reference.LinkedElementId);
                    // A loaded container alone proves nothing about its target.
                    // Check the actual target, not a local element of the same ID.
                    // Nested links are unsupported by the geometry adapter.
                    // Do not filter by ElementReferenceType: PointOnElement
                    // can return FOREIGN/NONE on real linked faces, recovered
                    // after the click by the exact point/geometry adapter.
                    return target!=null&&target.IsValidObject&&!(target is RevitLinkInstance)&&
                        target.Document.Equals(linked)&&(!physicalOnly||IsPhysical(target));
                }
                return reference.LinkedElementId==ElementId.InvalidElementId;
            }
            catch{return false;}
        }
    }
}
