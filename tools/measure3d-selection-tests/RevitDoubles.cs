// Test doubles model the selection contract, not native cursor/selection behavior.
namespace Autodesk.Revit.DB
{
    public sealed class ElementId
    {
        readonly long value;
        public ElementId(long value){this.value=value;}
        public long Value=>value;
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
    // Distinct stand-in IDs, not copied Revit enum numbers. Both production
    // and test compare only enum identities; exact API names compile in net48.
    public enum BuiltInCategory
    {
        OST_Levels = -10000,
        OST_Grids = -10001,
        OST_GridChains = -10002,
        OST_CLines = -10003,
        OST_ReferenceLines = -10004,
        OST_ReferencePoints = -10005,
        OST_Lines = -10006,
        OST_SketchLines = -10007,
        OST_AreaSchemeLines = -10008,
        OST_RoomSeparationLines = -10009,
        OST_MEPSpaceSeparationLines = -10010,
        OST_VolumeOfInterest = -10011,
        OST_SectionBox = -10012,
        OST_CropBoundary = -10013,
        OST_Cameras = -10014,
        OST_Views = -10015,
        OST_GuideGrid = -10016,
        OST_Rooms = -10017,
        OST_Areas = -10018,
        OST_MEPSpaces = -10019,
        OST_HVAC_Zones = -10020,
        OST_MEPSystemZone = -10021,
        OST_AnalyticSpaces = -10022,
        OST_MassZone = -10023,
        OST_AreaSchemes = -10024,
        OST_ZoneSchemes = -10025,
        OST_ProjectBasePoint = -10026,
        OST_SharedBasePoint = -10027,
        OST_LinkBasePoint = -10028,
        OST_RvtLinks = -10029,
        OST_IOSModelGroups = -10030,
        OST_Assemblies = -10031,
        OST_DuctSystem = -10032,
        OST_PipingSystem = -10033,
        OST_ElectricalCircuit = -10034,
        OST_SwitchSystem = -10035,
        OST_PathOfTravelLines = -10036,
        OST_ConnectorElem = -10037,
        OST_AnalyticalNodes = -10038,
        OST_AnalyticalRigidLinks = -10039,
        OST_PointClouds = -10040,
        OST_Coordination_Model = -10041,
        OST_Walls = -10042,
        OST_Floors = -10043,
        OST_Ceilings = -10044,
        OST_Roofs = -10045,
        OST_StructuralFraming = -10046,
        OST_StructuralColumns = -10047,
        OST_StructuralFoundation = -10048,
        OST_Doors = -10049,
        OST_Windows = -10050,
        OST_PipeCurves = -10051,
        OST_PipeFitting = -10052,
        OST_DuctCurves = -10053,
        OST_DuctFitting = -10054,
        OST_CableTray = -10055,
        OST_CableTrayFitting = -10056,
        OST_Conduit = -10057,
        OST_ConduitFitting = -10058,
        OST_MechanicalEquipment = -10059,
        OST_PlumbingFixtures = -10060,
        OST_ElectricalEquipment = -10061,
        OST_GenericModel = -10062,
        OST_Parts = -10063,
        OST_Furniture = -10064,
        OST_Stairs = -10065,
        OST_StairsRailing = -10066,
        OST_PipeInsulations = -10067,
        OST_DuctInsulations = -10068,
        OST_FabricationPipework = -10069,
        OST_FabricationDuctwork = -10070,
        OST_FabricationContainment = -10071,
        OST_TextNotes = -10072,
        OST_Dimensions = -10073,
        OST_AnalyticalMember = -10074,
        OST_AnalyticalOpening = -20000,
        OST_AnalyticalPanel = -20001,
        OST_CenterLines = -20002,
        OST_IOSConstructionLine = -20003,
        OST_ModelText = -20004,
        OST_SitePropertyLineSegment = -20005
    }
    public enum CategoryType {Invalid,Model,Annotation,Internal,AnalyticalModel}
    public class Category
    {
        public ElementId Id {get;set;}
        public CategoryType CategoryType {get;set;}=CategoryType.Model;
    }
    public class Element
    {
        public Document Document {get;set;}
        public bool IsValidObject {get;set;}=true;
        public bool ViewSpecific {get;set;}
        public Category Category {get;set;}
    }
    public class ElementType:Element {}
    public class View:Element {}
    public class DatumPlane:Element {}
    public class Level:DatumPlane {}
    public class Grid:DatumPlane {}
    public class ReferencePlane:Element {}
    public class MultiSegmentGrid:Element {}
    public class CurveElement:Element {}
    public class SketchPlane:Element {}
    public class Sketch:Element {}
    public class ReferencePoint:Element {}
    public class BasePoint:Element {}
    public class InternalOrigin:Element {}
    public class SpatialElement:Element {}
    public class MEPSystem:Element {}
    public class ConnectorElement:Element {}
    public class Group:Element {}
    public class AssemblyInstance:Element {}
    public class ImportInstance:Element {}
    public class PointCloudInstance:Element {}
    public class CurtainGridLine:Element {}
    public class Opening:Element {}
    public class TextNote:Element {}
    public class ModelText:Element {}
    public class PropertyLine:Element {}
    public class Dimension:Element {}
    public class IndependentTag:Element {}
    public class AnnotationSymbol:Element {}
    public class FamilyInstance:Element {}
    public class DirectShape:Element {}
    public class RevitLinkInstance:Element
    {
        public Document Linked {get;set;}
        public Document GetLinkDocument()=>Linked;
    }
    public enum ElementReferenceType {REFERENCE_TYPE_NONE,REFERENCE_TYPE_LINEAR,REFERENCE_TYPE_SURFACE,REFERENCE_TYPE_FOREIGN}
    public sealed class Reference
    {
        public ElementId ElementId {get;set;}
        public ElementId LinkedElementId {get;set;}=ElementId.InvalidElementId;
        public ElementReferenceType ElementReferenceType {get;set;}
    }
    public sealed class XYZ {}
}
namespace Autodesk.Revit.DB.Structure
{
    public class AnalyticalElement:Autodesk.Revit.DB.Element {}
}
namespace Autodesk.Revit.DB.Analysis
{
    public class PathOfTravel:Autodesk.Revit.DB.Element {}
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
