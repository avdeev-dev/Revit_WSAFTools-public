using Autodesk.Revit.DB;
using VKiPT.Utilities;
int count=0;
void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);count++;}
var doc=new Document();var linkDoc=new Document();
var host=new Element {Document=doc};var linked=new Element {Document=linkDoc};var invalid=new Element {Document=linkDoc,IsValidObject=false};
var nested=new RevitLinkInstance {Document=linkDoc,Linked=new Document()};
var link=new RevitLinkInstance {Document=doc,Linked=linkDoc};var unloaded=new RevitLinkInstance {Document=doc};
doc.Elements[new ElementId(10)]=host;doc.Elements[new ElementId(20)]=link;doc.Elements[new ElementId(30)]=unloaded;
linkDoc.Elements[new ElementId(10)]=linked;linkDoc.Elements[new ElementId(11)]=invalid;linkDoc.Elements[new ElementId(12)]=nested;
var ar=new Reference {ElementId=new ElementId(20),LinkedElementId=new ElementId(10)};
var hr=new Reference {ElementId=new ElementId(10)};
var off=new MeasurementSurfaceSelection(doc,false);var on=new MeasurementSurfaceSelection(doc,true);
Check(off.AllowElement(host)&&off.AllowReference(hr,null),"unchecked permits host");
Check(!off.AllowElement(link)&&!off.AllowReference(ar,null),"unchecked excludes linked references");
Check(on.AllowElement(host)&&on.AllowReference(hr,null),"checked preserves host even on matching local ID");
Check(on.AllowElement(link)&&on.AllowReference(ar,null),"checked admits loaded linked reference in same pick");
Check(!on.AllowElement(unloaded)&&!on.AllowReference(new Reference{ElementId=new ElementId(30),LinkedElementId=new ElementId(10)},null),"unloaded link rejected");
Check(!on.AllowReference(new Reference{ElementId=new ElementId(20)},null),"whole link without linked element rejected");
Check(!on.AllowReference(new Reference{ElementId=new ElementId(20),LinkedElementId=new ElementId(11)},null),"invalid linked target rejected");
Check(!on.AllowReference(new Reference{ElementId=new ElementId(20),LinkedElementId=new ElementId(12)},null),"nested link rejected");
Check(!on.AllowReference(new Reference{ElementId=new ElementId(20),LinkedElementId=new ElementId(13)},null),"missing linked element rejected");
Check(!on.AllowElement(linked)&&!on.AllowReference(new Reference{ElementId=new ElementId(999)},null),"foreign or deleted host rejected");
Check(!on.AllowReference(null,null)&&!on.AllowReference(new Reference{ElementId=ElementId.InvalidElementId},null),"missing references rejected");
Check(!on.AllowReference(new Reference{ElementId=new ElementId(10),LinkedElementId=new ElementId(10)},null),"inconsistent host/linked identity rejected");
Console.WriteLine($"{count} mixed surface selection checks passed (Revit doubles; live selection not tested)");

// Two-point mode adds a physical-element policy without altering the
// existing default filter used by height and native dimensions.
var physicalOff=new MeasurementSurfaceSelection(doc,false,physicalOnly:true);
var physicalOn=new MeasurementSurfaceSelection(doc,true,physicalOnly:true);
long nextId=100;
Category Cat(BuiltInCategory bic,CategoryType kind=CategoryType.Model)
    =>new Category{Id=new ElementId((long)bic),CategoryType=kind};
Reference Register(Element e,BuiltInCategory bic,bool inLink=false,CategoryType kind=CategoryType.Model,
    ElementReferenceType refType=ElementReferenceType.REFERENCE_TYPE_SURFACE)
{
    var model=inLink?linkDoc:doc;
    e.Document=model;e.Category=Cat(bic,kind);
    var id=new ElementId(nextId++);model.Elements[id]=e;
    return inLink?new Reference{ElementId=new ElementId(20),LinkedElementId=id,ElementReferenceType=refType}
        :new Reference{ElementId=id,ElementReferenceType=refType};
}
var physicalCats=new[]{BuiltInCategory.OST_Walls,BuiltInCategory.OST_Floors,BuiltInCategory.OST_Ceilings,
    BuiltInCategory.OST_Roofs,BuiltInCategory.OST_StructuralFraming,BuiltInCategory.OST_StructuralColumns,
    BuiltInCategory.OST_StructuralFoundation,BuiltInCategory.OST_Doors,BuiltInCategory.OST_Windows,
    BuiltInCategory.OST_PipeCurves,BuiltInCategory.OST_PipeFitting,BuiltInCategory.OST_DuctCurves,
    BuiltInCategory.OST_DuctFitting,BuiltInCategory.OST_CableTray,BuiltInCategory.OST_CableTrayFitting,
    BuiltInCategory.OST_Conduit,BuiltInCategory.OST_ConduitFitting,BuiltInCategory.OST_MechanicalEquipment,
    BuiltInCategory.OST_PlumbingFixtures,BuiltInCategory.OST_ElectricalEquipment,BuiltInCategory.OST_GenericModel,
    BuiltInCategory.OST_Parts,BuiltInCategory.OST_Furniture,BuiltInCategory.OST_Stairs,BuiltInCategory.OST_StairsRailing,
    BuiltInCategory.OST_PipeInsulations,BuiltInCategory.OST_DuctInsulations,BuiltInCategory.OST_FabricationPipework,
    BuiltInCategory.OST_FabricationDuctwork,BuiltInCategory.OST_FabricationContainment};
foreach(var bic in physicalCats)
{
    var e=new Element();var r=Register(e,bic);
    var lr=Register(new Element(),bic,true);
    Check(physicalOn.AllowElement(e)&&physicalOff.AllowElement(e)&&physicalOn.AllowReference(r,null)
        &&physicalOff.AllowReference(r,null)&&physicalOn.AllowReference(lr,null)&&!physicalOff.AllowReference(lr,null),
        "physical model category host+link "+bic);
}
var generic=Register(new FamilyInstance(),BuiltInCategory.OST_GenericModel);
var finish=Register(new DirectShape(),BuiltInCategory.OST_GenericModel,true);
Check(physicalOn.AllowReference(generic,null)&&physicalOn.AllowReference(finish,null),"model generic families and linked direct shape (e.g. AR finish)");
Check(physicalOn.AllowElement(link)&&!physicalOff.AllowElement(link)&&!physicalOn.AllowElement(unloaded),"physical mode admits loaded link container only to resolve its target");
foreach(var referenceType in Enum.GetValues<ElementReferenceType>())
{
    var hr2=Register(new Element(),BuiltInCategory.OST_Walls,refType:referenceType);
    var lr2=Register(new Element(),BuiltInCategory.OST_Floors,true,refType:referenceType);
    Check(physicalOn.AllowReference(hr2,null)&&physicalOn.AllowReference(lr2,null),"real model element survives reference-kind "+referenceType);
}
// Some virtual categories are reported as Model in Revit. Their IDs must
// reject even a generic Element; no localized names or geometry queries.
var virtualCats=new[]{BuiltInCategory.OST_Levels,BuiltInCategory.OST_Grids,BuiltInCategory.OST_GridChains,
    BuiltInCategory.OST_CLines,BuiltInCategory.OST_ReferenceLines,BuiltInCategory.OST_ReferencePoints,
    BuiltInCategory.OST_Lines,BuiltInCategory.OST_SketchLines,BuiltInCategory.OST_CenterLines,
    BuiltInCategory.OST_IOSConstructionLine,BuiltInCategory.OST_SitePropertyLineSegment,
    BuiltInCategory.OST_TextNotes,BuiltInCategory.OST_ModelText,BuiltInCategory.OST_Dimensions,
    BuiltInCategory.OST_AreaSchemeLines,
    BuiltInCategory.OST_RoomSeparationLines,BuiltInCategory.OST_MEPSpaceSeparationLines,
    BuiltInCategory.OST_VolumeOfInterest,BuiltInCategory.OST_SectionBox,BuiltInCategory.OST_CropBoundary,
    BuiltInCategory.OST_Cameras,BuiltInCategory.OST_Views,BuiltInCategory.OST_GuideGrid,
    BuiltInCategory.OST_Rooms,BuiltInCategory.OST_Areas,BuiltInCategory.OST_MEPSpaces,
    BuiltInCategory.OST_HVAC_Zones,BuiltInCategory.OST_MEPSystemZone,BuiltInCategory.OST_AnalyticSpaces,
    BuiltInCategory.OST_MassZone,BuiltInCategory.OST_AreaSchemes,BuiltInCategory.OST_ZoneSchemes,
    BuiltInCategory.OST_ProjectBasePoint,BuiltInCategory.OST_SharedBasePoint,BuiltInCategory.OST_LinkBasePoint,
    BuiltInCategory.OST_RvtLinks,BuiltInCategory.OST_IOSModelGroups,BuiltInCategory.OST_Assemblies,
    BuiltInCategory.OST_DuctSystem,BuiltInCategory.OST_PipingSystem,BuiltInCategory.OST_ElectricalCircuit,
    BuiltInCategory.OST_SwitchSystem,BuiltInCategory.OST_PathOfTravelLines,BuiltInCategory.OST_ConnectorElem,
    BuiltInCategory.OST_AnalyticalNodes,BuiltInCategory.OST_AnalyticalRigidLinks,
    BuiltInCategory.OST_AnalyticalMember,BuiltInCategory.OST_AnalyticalPanel,BuiltInCategory.OST_AnalyticalOpening,
    BuiltInCategory.OST_PointClouds,
    BuiltInCategory.OST_Coordination_Model};
foreach(var bic in virtualCats)
{
    var e=new Element();var r=Register(e,bic);
    var lr=Register(new Element(),bic,true,refType:ElementReferenceType.REFERENCE_TYPE_FOREIGN);
    Check(!physicalOn.AllowElement(e)&&!physicalOn.AllowReference(r,null)&&!physicalOn.AllowReference(lr,null),
        "virtual model category rejected host+link "+bic);
}
var excludedTypes=new Func<Element>[]{()=>new ElementType(),()=>new View(),()=>new Level(),()=>new Grid(),
    ()=>new ReferencePlane(),()=>new MultiSegmentGrid(),()=>new CurveElement(),()=>new SketchPlane(),
    ()=>new Sketch(),()=>new ReferencePoint(),()=>new BasePoint(),()=>new InternalOrigin(),()=>new SpatialElement(),
    ()=>new Autodesk.Revit.DB.Structure.AnalyticalElement(),()=>new MEPSystem(),()=>new ConnectorElement(),
    ()=>new Group(),()=>new AssemblyInstance(),()=>new ImportInstance(),()=>new PointCloudInstance(),
    ()=>new CurtainGridLine(),()=>new Opening(),()=>new Autodesk.Revit.DB.Analysis.PathOfTravel(),
    ()=>new TextNote(),()=>new ModelText(),()=>new Dimension(),()=>new IndependentTag(),
    ()=>new AnnotationSymbol(),()=>new PropertyLine()};
foreach(var make in excludedTypes)
{
    var e=make();var r=Register(e,BuiltInCategory.OST_GenericModel);
    var lr=Register(make(),BuiltInCategory.OST_GenericModel,true);
    Check(!physicalOn.AllowElement(e)&&!physicalOn.AllowReference(r,null)&&!physicalOn.AllowReference(lr,null),
        "nonphysical class rejected even with model category host+link "+e.GetType().Name);
}
foreach(var kind in Enum.GetValues<CategoryType>().Where(x=>x!=CategoryType.Model))
{
    var e=new Element();var r=Register(e,BuiltInCategory.OST_GenericModel,kind:kind);
    var lr=Register(new Element(),BuiltInCategory.OST_GenericModel,true,kind:kind);
    Check(!physicalOn.AllowElement(e)&&!physicalOn.AllowReference(r,null)&&!physicalOn.AllowReference(lr,null),
        "non-model category kind rejected host+link "+kind);
}
var specific=new Element{ViewSpecific=true};
var specificRef=Register(specific,BuiltInCategory.OST_GenericModel);
var linkedSpecific=Register(new Element{ViewSpecific=true},BuiltInCategory.OST_GenericModel,true);
Check(!physicalOn.AllowElement(specific)&&!physicalOn.AllowReference(specificRef,null)&&!physicalOn.AllowReference(linkedSpecific,null),"view-specific model-category presentation elements rejected");
Check(!physicalOn.AllowReference(hr,null)&&!physicalOn.AllowReference(ar,null),"uncategorized host/link targets rejected only in physical mode");
var unknownLinked=Register(new Element(),BuiltInCategory.OST_GenericModel,true);
linkDoc.Elements[unknownLinked.LinkedElementId].Document=doc;
Check(!physicalOn.AllowReference(unknownLinked,null),"inconsistent linked document identity rejected");
var sameId=new ElementId(10);
host.Category=Cat(BuiltInCategory.OST_PipeCurves);
linked.Category=Cat(BuiltInCategory.OST_Levels);
Check(physicalOn.AllowReference(hr,null)&&!physicalOn.AllowReference(ar,null),"linked virtual target rejected despite physical host with identical local ID");
Check(!physicalOn.AllowReference(new Reference{ElementId=new ElementId(20)},null)
    &&!physicalOn.AllowReference(new Reference{ElementId=new ElementId(20),LinkedElementId=new ElementId(11)},null)
    &&!physicalOn.AllowReference(new Reference{ElementId=new ElementId(20),LinkedElementId=new ElementId(12)},null),"physical mode still excludes whole, invalid and nested links");
Check(on.AllowReference(ar,null)&&off.AllowReference(hr,null)&&on.AllowReference(specificRef,null),"legacy height/native filter unchanged by opt-in physical gate");
Console.WriteLine($"{count} total selection contract checks passed (Revit doubles; live selection not tested)");
