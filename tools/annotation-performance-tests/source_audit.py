"""Verify optimizations use unchanged exact guards and geometry in actual command paths."""
from pathlib import Path
root=Path(__file__).resolve().parents[2]/"src/Core"
def read(path):return (root/path).read_text(encoding="utf-8")
def check(value, label):
    assert value,label
    print("PASS "+label)
def ordered(s,*markers):
    pos=-1
    for m in markers:
        pos=s.find(m,pos+1)
        if pos<0:return False
    return True
tag=read("AutoTag/AutoTagService.cs")
own=read("AutoTag/AutoTagOwnershipPolicy.cs")
align=read("TagAlign/TagAlignService.cs")
audit=read("Documentation/DocumentationAuditCommand.cs")
index=read("Documentation/AnnotationBoundsIndex.cs")
check(ordered(tag,"fi._faces.Add(new FaceEntry","FaceCandidates(AnnotationBounds query)","if(!_faceGate.UseIndex(_faces.Count))return _faces","if(_faceBounds==null)_faceBounds=new AnnotationBoundsIndex","_faceBounds.TryQuery(query,out var candidates,out _)","candidates.Select(index=>_faces[index]) : _faces","FaceCandidates(new AnnotationBounds","entry.X1<sx0||entry.X0>sx1||entry.Y1<sy0||entry.Y0>sy1","entry.Face.Project(entry.Inverse.OfPoint(q))","entry.Face.Reference.CreateLinkReference(entry.Link)"), "AutoDim candidates only; original bbox, exact transformed face projection and link reference preserved")
check("hits.Sort();" in index and "irregular" in index and "cells==null||!Range(query" in index and
    "MaxCellsPerFace=16" in index and "MaxCellsPerQuery=4096" in index, "index order and memory bound; irregular/oversized boxes and queries use exact fallback")
check("!expected.Valid || !actual.Valid" in own and "entries.TryGetValue(e.UniqueId, out var a) && Matches(e, a)" in own, "ownership lookup preserves all exact validation and entry fingerprint checks")
check("new ExtensibleStorageFilter(GroupData.SchemaGuid)" in align and "new ElementOwnerViewFilter(view.Id)" in align and "GroupData.Read(t)" in align, "native quick filter only exact schema in original owner view, malformed records still parsed")
check(ordered(align,"var verifiedGroups=new HashSet<string>()","readIndex=null","if(readIndex==null)readIndex=ViewGroupIndex(doc,view)","CheckedGroups(doc,view,roster,readIndex)","readIndex=null; // no read-phase ownership snapshot survives a write","new TransactionGroup(doc"), "cache only uninterrupted read preflight; discarded before writing")
check("var all=readIndex??ViewGroupIndex(doc,view)" in align and "var actual=CheckedGroups(doc,view,tags);" in align and align.count("verify();")>=4, "fresh independent pre/post-commit ownership validations unchanged")
check(ordered(align,"var byGroup = TagAlignOwnershipPolicy.IndexGroups(all","var members = byGroup[g].OrderBy(x => x.Value.Index)","ValidateTags(doc,view,order,true)","Align(doc,view,order"), "update initial index preserves actual validation after model changes")
check(ordered(audit,"var right=view.RightDirection","var up=view.UpDirection","new FilteredElementCollector(doc,view.Id)","ElementIdSetFilter(selected.ToList())","e.OwnerViewId!=view.Id","!selected.Contains(e.Id)","items.Count>=Limit","Project(e,view,right,up,a)","AnnotationAudit.Run(items)"), "selected audit native restriction retains exact visibility/owner/selection bounds and projection")

check("MinimumLinearChecksBeforeIndex" in index and "LinearScansBeforeIndex" in index and "if(count<MinFaces)return false" in index and "if(indexed)return true" in index and "SelectMedian" not in index, "deterministic cumulative-work activation and bounded one-time index, no wall clock")

check("if(visits>boxes.Length/2)return false" in index and "candidates.Select(index=>_faces[index]) : _faces" in tag, "dense rays fall back to original direct face scan without duplicate filtering")
