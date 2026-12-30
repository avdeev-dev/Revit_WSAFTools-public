using System;
using System.Linq;
using VKiPT.Utilities.Network;
using VKiPT.Utilities.Documentation;

static class Program
{
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("FAILED: " + name);
        Console.WriteLine("PASS: " + name);
    }
    static NetworkNode Node(long id, params long[] links)
    {
        var n = new NetworkNode { Id = id, Ports = 2 };
        foreach (long link in links) n.Links.Add(link);
        return n;
    }
    static GapEnd End(long id,double x,double y=0,double direction=1,long system=1,double diameter=50)
    {
        return new GapEnd{Id=id,Port=1,SystemType=system,Position=new Vec3(x,y,0),Direction=new Vec3(direction,0,0),Diameter=diameter};
    }
    static int Pairs(GapEnd a,GapEnd b) => NetworkGapSearch.Find(new[]{a,b}).Pairs.Count;
    static void GapTests()
    {
        Check(Pairs(End(1,-10),End(2,10,direction:-1))==1,"gap across negative cell boundary");
        Check(Pairs(End(1,0),End(2,0,direction:-1))==1,"coincident unconnected ends");
        Check(Pairs(End(1,0),End(2,100,direction:-1))==1,"inclusive distance limit");
        Check(Pairs(End(1,0),End(2,101,direction:-1))==0,"too far");
        Check(Pairs(End(1,0),End(2,10,4,-1))==0,"lateral offset");
        Check(Pairs(End(1,0),End(2,10,direction:1))==0,"same direction");
        Check(Pairs(End(1,10),End(2,0,direction:-1))==0,"back to back");
        Check(Pairs(End(1,0),End(2,10,direction:-1,system:2))==0,"different systems");
        Check(Pairs(End(1,0),End(2,10,direction:-1,diameter:52))==0,"different diameters");
        var same=End(1,10,direction:-1);same.Port=2;
        Check(Pairs(End(1,0),same)==0,"same owner");
        var bad=NetworkGapSearch.Find(new[]{End(1,0,system:0),End(2,10,direction:-1)});
        Check(bad.Skipped==1 && bad.Pairs.Count==0,"unknown system");
        var ambiguous=NetworkGapSearch.Find(new[]{End(1,0),End(2,10,direction:-1),End(3,20,direction:-1)});
        Check(ambiguous.Pairs.Count==2 && ambiguous.Pairs.TrueForAll(p=>p.Ambiguous),"ambiguous pairs");
        var dense=new System.Collections.Generic.List<GapEnd>();
        for(int i=1;i<=800;i++)dense.Add(End(i,0));
        var limited=NetworkGapSearch.Find(dense);
        Check(limited.Limited && limited.Pairs.Count==0,"bounded dense search");
    }
    static AnnotationItem Rect(long id,double x0,double y0,double x1,double y1)
    { return new AnnotationItem{Id=id,HasBounds=true,X0=x0,Y0=y0,X1=x1,Y1=y1,Kind="test"}; }
    static void AnnotationTests()
    {
        var a=Rect(3000000001L,0,0,2,2);
        var b=Rect(2,1,1,3,3);
        Check(AnnotationAudit.Run(new[]{a,b}).Findings.Count==1,"annotation overlap 64-bit ID");
        Check(AnnotationAudit.Run(new[]{a,Rect(4,2,0,3,2)}).Findings.Count==0,"annotation touch not overlap");
        Check(AnnotationAudit.Run(new[]{a,Rect(4,1,5,3,7)}).Findings.Count==0,"annotation separate Y");
        Check(AnnotationAudit.Run(new[]{a,Rect(4,0.5,0.5,1,1)}).Findings.Count==1,"annotation contained");
        a.Target=b.Target=23;a.Type=b.Type=42;
        Check(AnnotationAudit.Run(new[]{a,b}).Findings.Count==2,"duplicate and overlap");
        b.HasBounds=false;
        var r=AnnotationAudit.Run(new[]{a,b});
        Check(r.MissingBounds==1 && r.Findings.Count==1,"duplicate without bounds");
        b.Type=43;
        Check(AnnotationAudit.Run(new[]{a,b}).Findings.Count==0,"different tag type");
        var dense=new System.Collections.Generic.List<AnnotationItem>();
        for(int i=1;i<=120;i++)dense.Add(Rect(i,0,0,2,2));
        var limit=AnnotationAudit.Run(dense);
        Check(limit.Limited&&limit.Findings.Count==0,"annotation limits discard partial list");
        var vertical=Enumerable.Range(1,5000).Select(i=>Rect(i,0,i*2,2,i*2+2)).ToList();
        var verticalReport=AnnotationAudit.Run(vertical);
        Check(!verticalReport.Limited&&verticalReport.Items==5000&&verticalReport.Findings.Count==0,
            "annotation spatial index 5000 vertically touching disjoint bounds");
        var horizontal=Enumerable.Range(1,5000).Select(i=>Rect(i,i*2,0,i*2+2,2)).ToList();
        var horizontalReport=AnnotationAudit.Run(horizontal);
        Check(!horizontalReport.Limited&&horizontalReport.Items==5000&&horizontalReport.Findings.Count==0,
            "annotation spatial index 5000 horizontally touching disjoint bounds");
        var random=new Random(214);
        var scattered=Enumerable.Range(1,300).Select(i=>
        {
            double x=random.Next(-100,101),y=random.Next(-100,101);
            return Rect(i,x,y,x+random.Next(1,20),y+random.Next(1,20));
        }).ToList();
        scattered.Add(Rect(400,-1e100,-1e100,1e100,1e100));
        var expected=(from x in scattered from y in scattered
            where x.Id<y.Id&&x.X0<y.X1&&x.X1>y.X0&&x.Y0<y.Y1&&x.Y1>y.Y0
            orderby x.Id,y.Id select (x.Id,y.Id)).ToList();
        var actual=AnnotationAudit.Run(scattered.AsEnumerable().Reverse());
        Check(!actual.Limited&&actual.Findings.Select(f=>(f.A,f.B)).SequenceEqual(expected),
            "annotation spatial index exact brute-force overlaps and stable order with extreme bounds");
        Check(AnnotationAudit.MaxChecks==250000&&AnnotationAudit.MaxFindings==5000,
            "annotation spatial safety cutoffs retained");

    }

    static void PlacementTests()
    {
        var p=AnnotationPlacement.Candidates(20,5,1,true);
        Check(p.Count==80,"placement bounded candidates");
        bool sorted=true;
        for(int i=1;i<p.Count;i++)
            if(AnnotationPlacement.Distance(p[i-1].Item1,p[i-1].Item2,20,5)>AnnotationPlacement.Distance(p[i].Item1,p[i].Item2,20,5))sorted=false;
        Check(sorted,"placement nearest first");
        Check(AnnotationPlacement.Candidates(0,5,1,true).Count==0 && AnnotationPlacement.Candidates(20,double.NaN,1,true).Count==0,"invalid bounds");
        Check(AnnotationPlacement.Distance(-10,-2,20,5)==0,"anchor inside bounds");
        var q=AnnotationPlacement.Candidates(40,10,2,true);
        bool scaled=q.Count==p.Count;
        for(int i=0;i<p.Count&&scaled;i++) scaled=Math.Abs(q[i].Item1-2*p[i].Item1)<1e-9 && Math.Abs(q[i].Item2-2*p[i].Item2)<1e-9;
        Check(scaled,"placement scale invariance");
    }

    static void DimensionTests()
    {
        var d=new DimensionCoverage();
        const long id=3000000001L;
        d.Add(id,1,0,false);
        Check(d.Has(id,-2,0) && !d.Has(id,0,1),"dimension coverage direction and 64-bit IDs");
        Check(!d.Has(id,1,0,true),"unanchored dimension not jog coverage");
        d.Add(id,0,1,true);
        Check(d.Has(id,0,-1,true) && !d.Has(id,1,1),"second direction and diagonal");
        d.Add(2,0,0,true);
        Check(!d.Has(2,1,0)&&!d.Has(id,double.NaN,1),"invalid direction");
        var offsets=new System.Collections.Generic.List<double>(DimensionPlacement.Offsets(8,4,20));
        Check(offsets.Count==12&&offsets[0]==8&&offsets[1]==-28&&offsets[2]==12&&offsets[3]==-32,"alternating offsets from group edges");
        Check(new System.Collections.Generic.List<double>(DimensionPlacement.Offsets(0,4,20)).Count==0,"invalid offsets");
        Check(DimensionPlacement.PreferFirst(0,100,1,10)&&!DimensionPlacement.PreferFirst(1,10,0,100)&&DimensionPlacement.PreferFirst(0,10,0,20),"support priority across sides");
    }

    static void SectionTests()
    {
        var e=new SectionEnvelope();
        Check(!e.Expand(3,10)&&!e.Add(double.NaN,0,0),"section invalid input");
        e.Add(-5,2,10);e.Add(20,4,30);
        Check(e.Expand(3,10)&&e.X0==-8&&e.X1==23&&e.Y0==-2&&e.Y1==8&&e.Z0==7&&e.Z1==33,"section bounds and minimum extent");
        var a=new SectionEnvelope();a.Add(-8,-2,7);a.Add(23,8,33);
        Check(e.Near(a,0),"section matching bounds");
        a.Add(25,8,33);Check(!e.Near(a,1)&&e.Near(a,2),"section tolerance");
        Check(SectionNames.Unique(new[]{"Разрез 1","разрез 2"},"Разрез {n}",n=>"Разрез "+n)=="Разрез 3","section unique case insensitive");
        Check(SectionNames.Unique(new[]{"Разрез"},"",n=>" ")=="Разрез (2)","section blank name");
        Check(SectionNames.Unique(new[]{"A"},"A {n}",n=>"A")=="A (2)","section repeated mask bounded");
    }

    static void SheetTests()
    {
        var p=new SheetPacking(new SheetRect(0,0,100,80),5,0);
        Check(p.Find(45,35,out var a)&&a.L==0&&a.T==80,"sheet first upper left");p.Add(a);
        Check(p.Find(45,35,out var b)&&b.L==50&&b.T==80,"sheet gap and second column");p.Add(b);
        Check(p.Find(95,35,out var c)&&c.L==0&&c.T==40,"sheet second row");p.Add(c);
        Check(!p.Find(10,10,out _),"sheet full");
        Check(!p.Find(101,10,out _)&&!p.Find(double.NaN,10,out _),"oversized and invalid");
        Check(!p.Accepts(new SheetRect(0,70,2,72)),"overlap rejected");
        Check(!p.Accepts(new SheetRect(-1,0,2,2)),"out of bounds");
        var q=new SheetPacking(new SheetRect(0,0,10,10),0,0);
        Check(q.Find(5,10,out var d),"zero gap first");q.Add(d);
        Check(q.Find(5,10,out var e)&&e.L==5,"touch without gap");
        Check(new SheetRect(0,0,2,2).Union(new SheetRect(-1,-2,3,1)).H==4,"label union");
    }

    static void SafetyTests()
    {
        var p=new System.Collections.Generic.List<Tuple<double,double>>{Tuple.Create(-1.0,0.0),Tuple.Create(0.0,0.0),Tuple.Create(1.0,0.0),Tuple.Create(9.0,0.0)};
        var groups=DocumentationSafety.Cluster(p,1);
        Check(groups.Count==2&&groups[0].Count==3,"transitive cluster across cell boundary");
        Check(DocumentationSafety.Cluster(p,0).Count==4,"zero distance disables clustering");
        var sparse=new System.Collections.Generic.List<Tuple<double,double>>();
        for(int i=0;i<10000;i++)sparse.Add(Tuple.Create(i*10.0,0.0));
        Check(DocumentationSafety.Cluster(sparse,1).Count==10000,"10000 sparse points");
        var dense=new System.Collections.Generic.List<Tuple<double,double>>();
        for(int i=0;i<2100;i++)dense.Add(Tuple.Create(0.0,0.0));
        bool limited=false;
        try{DocumentationSafety.Cluster(dense,1);}catch(InvalidOperationException){limited=true;}
        Check(limited,"dense cluster limit");
        Check(DocumentationSafety.UniqueName("A",n=>n=="A"||n=="A (2)")=="A (3)","export collision naming");
        Check(DocumentationSafety.UniqueName("A",n=>false)=="A","export original filename");
    }

    static void Main()
    {
        var s = new NetworkSnapshot();
        NetworkGraph.Assign(s);
        Check(s.Groups == 0 && s.Edges == 0, "empty");
        const long large = 3000000001L;
        var a = Node(large, 2, 2, large, 999);
        var b = Node(2, 3);
        var c = Node(3, large);
        var d = Node(8);
        d.Open = 1; d.Boundary = 1;
        s.Nodes.AddRange(new[] { a, d, c, b });
        NetworkGraph.Assign(s);
        Check(s.Groups == 2 && s.Edges == 3, "cycle, duplicate, self, outside, one-sided");
        Check(a.Group == b.Group && b.Group == c.Group && d.Group != b.Group, "64-bit IDs, groups");
        Check(b.Group == 1 && d.Group == 2, "deterministic numbering");
        Check(d.Observation && !s.Incomplete, "open and boundary not scan failures");
        c.Unknown = 1;
        Check(s.Incomplete && c.Observation, "incomplete snapshot");
        s.Nodes.Reverse();
        NetworkGraph.Assign(s);
        Check(b.Group == 1 && s.Edges == 3, "repeat assignment");
        var chain = new NetworkSnapshot();
        for (int i = 1; i <= 10000; i++) chain.Nodes.Add(Node(i, i + 1));
        NetworkGraph.Assign(chain);
        Check(chain.Groups == 1 && chain.Edges == 9999, "10000 nodes");
        GapTests();
        AnnotationTests();
        PlacementTests();
        DimensionTests();
        SectionTests();
        SheetTests();
        SafetyTests();
        DwgOutputFilesTests.Run(Check);
        ExportNameMaskTests.Run(Check);
        BundleTests.Run(Check);
        HotUpdateTests.Run(Check);
        PipeSpacingTests.Run(Check);
        PipeSpacingOptionsTests.Run(Check);
        CommandStripStateTests.Run(Check);
        StripPlacementGateTests.Run(Check);
        AdaptiveLayoutPolicyTests.Run(Check);
        LoiRulesTests.Run(Check);
        ViewNamingRulesTests.Run(Check);
        TagShelfEdgeTests.Run(Check);
        InheritElevationTests.Run(Check);
        VisLinkNameTests.Run(Check);
        QuickCommandPreferencesTests.Run(Check);
        LinkVisibilityPresetsTests.Run(Check);
        QuickViewPreferencesTests.Run(Check);
        QuickContextPolicyTests.Run(Check);
        TaskDateGroupTests.Run(Check);
        GitHubTransportTests.Run(Check);
        GwsRoutePlannerTests.Run(Check);
        RiserContinuityTests.Run(Check);
        MultiBuildGeometryTests.Run(Check);
        FindSelectedBoundsTests.Run(Check);
        ToastStackLayoutTests.Run(Check);
        LegendPlacementGuardTests.Run(Check);
        OpeningBoxBoundsTests.Run(Check);
        VfScopePolicyTests.Run(Check);
        RetiredFishTests.Run(Check);
        VisibilityOperationIndexTests.Run(Check);
    }
}
