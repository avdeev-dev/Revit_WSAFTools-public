using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.DirectContext3D;
using Autodesk.Revit.DB.ExternalService;

namespace VKiPT.Utilities
{
    internal sealed class MeasurementGraphicLine
    {
        internal XYZ A{get;set;}
        internal XYZ B{get;set;}
        internal string Label{get;set;}
        internal int Color{get;set;}
    }

    /// <summary>Session-only DirectContext3D graphics. All Show/Clear/Dispose calls
    /// belong to the existing Revit API/ExternalEvent context; no transaction,
    /// element, model geometry, view properties or document's active servers are changed.
    /// </summary>
    internal sealed class MeasurementGraphics : IDisposable
    {
        // Revit cannot remove an external server after it has executed in a
        // still-open document. Re-use this one stable application-wide server;
        // its BCL delegate survives Core-only updates without loading another
        // server, and its scene is cleared and deactivated between sessions.
        static readonly Guid ServerId=new Guid("e6a97615-4f02-4c9f-b9f7-af243a77eb1e");
        const string BridgeSlot="WFAS.Tools.Measure3D.Graphics.Bridge.1";
        readonly Guid owner=Guid.NewGuid();
        Func<Guid,Document,long,double[],string[],bool> bridge;
        bool disposed;
        internal string LastWarning{get;private set;}="";

        static MultiServerService Service()=>ExternalServiceRegistry.GetService(ExternalServices.BuiltInExternalServices.DirectContext3DService) as MultiServerService;
        static MeasurePoint3 Point(XYZ v)=>new MeasurePoint3(v.X,v.Y,v.Z);
        static XYZ Point(MeasurePoint3 v)=>new XYZ(v.X,v.Y,v.Z);
        static bool SameDocument(Document a,Document b)=>ReferenceEquals(a,b)||(a!=null&&b!=null&&a.Equals(b));

        Func<Guid,Document,long,double[],string[],bool> EnsureBridge(MultiServerService service)
        {
            var domain=AppDomain.CurrentDomain;
            if(service.IsRegisteredServerId(ServerId))
            {
                var existing=domain.GetData(BridgeSlot) as Func<Guid,Document,long,double[],string[],bool>;
                if(existing==null)throw new InvalidOperationException("Сервер измерений уже занят; перезапустите Revit.");
                return existing;
            }
            var server=new GraphicsServer();
            Func<Guid,Document,long,double[],string[],bool> publish=server.Publish;
            service.AddServer(server);
            // Store only a BCL delegate, not a Core-specific type/token.
            domain.SetData(BridgeSlot,publish);
            return publish;
        }
        internal void Show(Document doc,View3D view,IReadOnlyList<MeasurementGraphicLine> lines)
        {
            if(disposed)throw new ObjectDisposedException(nameof(MeasurementGraphics));
            if(doc==null||!doc.IsValidObject||view==null||!view.IsValidObject||view.IsTemplate||!SameDocument(doc,view.Document))
                throw new InvalidOperationException("Измерение можно показать только в исходном 3D-виде.");
            if(lines==null||lines.Count==0){Clear();return;}
            if(lines.Count>MeasurementGraphicPrimitives.MaximumLines)throw new InvalidOperationException("Слишком много линий измерений.");
            var data=new double[lines.Count*7];var labels=new string[lines.Count];bool unsupported=false;
            for(int i=0;i<lines.Count;i++)
            {
                var line=lines[i];
                if(line==null||line.A==null||line.B==null)throw new InvalidOperationException("Некорректная геометрия измерения.");
                var detached=new MeasurementDetachedLine(Point(line.A),Point(line.B),line.Color,line.Label??"");
                if(!MeasurementGraphicPrimitives.Valid(detached))throw new InvalidOperationException("Некорректная геометрия измерения.");
                int p=7*i;data[p]=detached.A.X;data[p+1]=detached.A.Y;data[p+2]=detached.A.Z;data[p+3]=detached.B.X;data[p+4]=detached.B.Y;data[p+5]=detached.B.Z;data[p+6]=detached.Color;
                labels[i]=MeasurementGraphicPrimitives.Supported(detached.Label)?detached.Label:"";
                unsupported|=labels[i]!=detached.Label;
            }
            Clear();LastWarning=unsupported?"Часть подписей доступна только в окне измерения.":"";
            try
            {
                var service=Service();
                if(service==null)throw new InvalidOperationException("DirectContext3D недоступен.");
                // A document-specific set of servers overrides application-level
                // servers. Never edit it: doing so would touch other add-ins or
                // model settings. Still provide the computed values in the WPF window.
                var docIds=service.GetActiveServerIds(doc);
                if(docIds!=null&&docIds.Count>0&&!docIds.Contains(ServerId))
                    throw new InvalidOperationException("Для модели задан отдельный набор графических серверов. Результат доступен в окне измерения.");
                bridge=EnsureBridge(service);
                if(!bridge(owner,doc,view.Id.Value,data,labels))
                    throw new InvalidOperationException("Другой сеанс измерений ещё активен.");
                var current=service.GetActiveServerIds().ToList();
                if(!current.Contains(ServerId)){current.Add(ServerId);service.SetActiveServers(current);}
            }
            catch(Exception ex)
            {
                Clear();LastWarning="Временная графика не показана: "+ex.Message;
            }
        }
        internal void Clear()
        {
            LastWarning="";
            if(bridge==null)return;
            bool cleared;
            try{cleared=bridge(owner,null,0,null,null);}catch(Exception ex){LastWarning="Очистка измерений: "+ex.Message;return;}
            // A stale (old Core) UI instance must never deactivate a newer owner.
            if(!cleared){bridge=null;return;}
            try
            {
                var service=Service();
                if(service==null)return; // scene is already empty
                if(service.IsRegisteredServerId(ServerId))
                {
                    var current=service.GetActiveServerIds().ToList();
                    if(current.Remove(ServerId))service.SetActiveServers(current);
                    // May legitimately fail until every used document is closed.
                    // Keep the registered delegate inert in that case, re-use it later.
                    try{service.RemoveServer(ServerId);}catch(Autodesk.Revit.Exceptions.ArgumentException){}catch(Autodesk.Revit.Exceptions.InvalidOperationException){}
                }
                if(!service.IsRegisteredServerId(ServerId))
                {
                    var domain=AppDomain.CurrentDomain;
                    if(ReferenceEquals(domain.GetData(BridgeSlot),bridge))domain.SetData(BridgeSlot,null);
                    bridge=null;
                }
            }
            catch(Exception ex){LastWarning="Графика очищена; сервер измерений будет отключён при следующем запуске: "+ex.Message;}
        }
        public void Dispose(){if(disposed)return;Clear();disposed=true;}

        // Immutable snapshot: Document is used solely as an identity token;
        // no element, view extent, geometry, parameter or collector is accessed
        // on the render thread. A frame's geometry is detached scalar data.
        sealed class Scene
        {
            internal readonly Document Document;
            internal readonly long ViewId;
            internal readonly MeasurementDetachedLine[] Lines;
            internal readonly MeasurePoint3 Min,Max,Origin;
            internal Scene(Document doc,long viewId,double[] packed,string[] labels)
            {
                Document=doc;ViewId=viewId;Lines=new MeasurementDetachedLine[labels.Length];
                for(int i=0;i<labels.Length;i++)
                {
                    int p=7*i;var l=new MeasurementDetachedLine(new MeasurePoint3(packed[p],packed[p+1],packed[p+2]),new MeasurePoint3(packed[p+3],packed[p+4],packed[p+5]),(int)packed[p+6],labels[i]);
                    if(!MeasurementGraphicPrimitives.Valid(l))throw new ArgumentException("Некорректная линия.");Lines[i]=l;
                }
                var pts=Lines.SelectMany(l=>new[]{l.A,l.B}).ToArray();
                Origin=pts[0];Min=new MeasurePoint3(pts.Min(p=>p.X),pts.Min(p=>p.Y),pts.Min(p=>p.Z));Max=new MeasurePoint3(pts.Max(p=>p.X),pts.Max(p=>p.Y),pts.Max(p=>p.Z));
            }
            // Only compare identity from the view that the documented server
            // callback supplies. Never dereference any model geometry in rendering.
            internal bool Matches(View v)
            {
                try{return v is View3D&&v.Id.Value==ViewId&&SameDocument(v.Document,Document);}catch{return false;}
            }
        }
        sealed class GraphicsServer : IDirectContext3DServer
        {
            readonly object gate=new object();
            Scene scene;
            Guid lease,lastLease;
            int errorLogged;
            internal bool Publish(Guid sender,Document doc,long viewId,double[] packed,string[] labels)
            {
                lock(gate)
                {
                    if(doc==null)
                    {
                        if(lease!=sender&&(lease!=Guid.Empty||lastLease!=sender))return false;
                        lastLease=sender;lease=Guid.Empty;Volatile.Write(ref scene,null);return true;
                    }
                    if(lease!=Guid.Empty&&lease!=sender)return false;
                    if(labels==null||labels.Length<1||labels.Length>MeasurementGraphicPrimitives.MaximumLines||packed==null||packed.Length!=labels.Length*7)return false;
                    var next=new Scene(doc,viewId,packed,labels);
                    lastLease=lease=sender;Volatile.Write(ref scene,next);Interlocked.Exchange(ref errorLogged,0);return true;
                }
            }
            public Guid GetServerId()=>ServerId;
            public ExternalServiceId GetServiceId()=>ExternalServices.BuiltInExternalServices.DirectContext3DService;
            public string GetName()=>"WFAS Измерения 3D";
            public string GetDescription()=>"Временные линии и размеры 3D";
            public string GetVendorId()=>"WFAS";
            public string GetApplicationId()=>"WFAS_Tools";
            public string GetSourceId()=>"Measure3D";
            public bool UsesHandles()=>false;
            public bool UseInTransparentPass(View view)=>false;
            public bool CanExecute(View view){var s=Volatile.Read(ref scene);return s!=null&&s.Matches(view);}
            public Outline GetBoundingBox(View view)
            {
                var s=Volatile.Read(ref scene);
                if(s==null||(view!=null&&!s.Matches(view)))return new Outline(new XYZ(-.001,-.001,-.001),new XYZ(.001,.001,.001));
                // Keep zero-length contact measurements selectable as points; no
                // exaggerated static envelope for camera-sized annotation glyphs.
                var d=new MeasurePoint3(.001,.001,.001);return new Outline(Point(s.Min-d),Point(s.Max+d));
            }
            public void RenderScene(View view,DisplayStyle displayStyle)
            {
                var s=Volatile.Read(ref scene);
                if(s==null||!s.Matches(view))return;
                try
                {
                    if(!DrawContext.IsAvailable()||DrawContext.IsInterrupted()||DrawContext.IsTransparentPass())return;
                    MeasurePoint3 right=default(MeasurePoint3),up=default(MeasurePoint3),forward=default(MeasurePoint3),eye=default(MeasurePoint3);
                    double perPixel=0,targetDistance=0;bool perspective=false;
                    // If camera extents are unavailable during a view transition,
                    // submit the exact segment without the camera-facing labels.
                    try
                    {
                        using(var camera=DrawContext.GetCamera())using(var rectangle=DrawContext.GetViewRectangle())
                        {
                            forward=Point(camera.ViewDirection).Unit();up=Point(camera.UpDirection).Unit();right=forward.Cross(up).Unit();
                            double pixels=Math.Abs((double)rectangle.Bottom-rectangle.Top);
                            perPixel=pixels>0?Math.Abs(camera.VerticalExtent)/pixels:0;
                            eye=Point(camera.EyePosition);targetDistance=camera.TargetDistance;perspective=camera.ProjectionMethod==ProjectionMethod.Perspective;
                        }
                    }
                    catch{perPixel=0;}
                    var frame=MeasurementGraphicPrimitives.Build(s.Lines,right,up,forward,eye,perPixel,targetDistance,perspective);
                    if(frame.Strokes.Count==0&&frame.Triangles.Count==0)return;
                    // CPU preparation was outside the lock. Synchronize only the
                    // final bounded buffers/flush with scene publication. A clear
                    // that has completed cannot subsequently flush an old scene.
                    lock(gate)
                    {
                        if(!ReferenceEquals(Volatile.Read(ref scene),s)||!s.Matches(view)||DrawContext.IsInterrupted())return;
                        // Exact line fallback first. Filled, contrasted view-
                        // sized graphics follow; no render resources survive.
                        if(frame.Strokes.Count>0)DrawLines(s.Origin,frame.Strokes);
                        if(frame.Triangles.Count>0)DrawTriangles(s.Origin,frame.Triangles);
                    }
                }
                catch(Exception ex)
                {
                    // A vendor rendering/driver failure must not escape out to
                    // Revit. Avoid writing the same error on every rendered frame.
                    if(Interlocked.Exchange(ref errorLogged,1)==0)System.Diagnostics.Trace.WriteLine("WFAS Measure3D render: "+ex.Message);
                }
            }
            static ColorWithTransparency Ink(int color)
            {
                switch(color)
                {
                    case 1:return new ColorWithTransparency(103,181,255,0);
                    case 2:return new ColorWithTransparency(54,231,168,0);
                    case MeasurementGraphicPrimitives.DarkInk:return new ColorWithTransparency(17,26,38,0);
                    case MeasurementGraphicPrimitives.LightInk:return new ColorWithTransparency(250,252,255,0);
                    case MeasurementGraphicPrimitives.WitnessInk:return new ColorWithTransparency(143,164,188,0);
                    default:return new ColorWithTransparency(255,190,85,0);
                }
            }
            static void DrawLines(MeasurePoint3 origin,List<MeasurementStroke> strokes)
            {
                int count=strokes.Count;int vertexCount=2*count;
                // Positions are relative to the first point. This avoids loss
                // of GPU float precision for large linked/shared coordinates.
                int vertexFloats=vertexCount*VertexPositionColored.GetSizeInFloats();int indexShorts=count*IndexLine.GetSizeInShortInts();
                using(var vb=new VertexBuffer(vertexFloats))using(var ib=new IndexBuffer(indexShorts))
                using(var format=new VertexFormat(VertexFormatBits.PositionColored))using(var effect=new EffectInstance(VertexFormatBits.PositionColored))
                {
                    vb.Map(vertexFloats);
                    try
                    {
                        var stream=vb.GetVertexStreamPositionColored();
                        foreach(var stroke in strokes)
                        {
                            var c=Ink(stroke.Color);
                            stream.AddVertex(new VertexPositionColored(Point(stroke.A-origin),c));
                            stream.AddVertex(new VertexPositionColored(Point(stroke.B-origin),c));
                        }
                    }
                    finally{vb.Unmap();}
                    ib.Map(indexShorts);
                    try
                    {
                        var stream=ib.GetIndexStreamLine();
                        for(int i=0;i<count;i++)stream.AddLine(new IndexLine(2*i,2*i+1));
                    }
                    finally{ib.Unmap();}
                    DrawContext.SetWorldTransform(Transform.CreateTranslation(Point(origin)));
                    try{DrawContext.FlushBuffer(vb,vertexCount,ib,indexShorts,format,effect,PrimitiveType.LineList,0,count);}
                    finally{DrawContext.SetWorldTransform(Transform.Identity);}
                }
            }
            static void DrawTriangles(MeasurePoint3 origin,List<MeasurementTriangle> triangles)
            {
                // DC3D index buffers use short ints. Keep every native buffer
                // well below the signed 16-bit vertex index limit even under
                // the bounded stress case (64 long component labels).
                const int trianglesPerBuffer=10000;
                DrawContext.SetWorldTransform(Transform.CreateTranslation(Point(origin)));
                try
                {
                    for(int offset=0;offset<triangles.Count;offset+=trianglesPerBuffer)
                    {
                        if(DrawContext.IsInterrupted())return;
                        int count=Math.Min(trianglesPerBuffer,triangles.Count-offset);
                        int vertexCount=3*count;
                        int vertexFloats=vertexCount*VertexPositionColored.GetSizeInFloats();
                        int indexShorts=count*IndexTriangle.GetSizeInShortInts();
                        using(var vb=new VertexBuffer(vertexFloats))using(var ib=new IndexBuffer(indexShorts))
                        using(var format=new VertexFormat(VertexFormatBits.PositionColored))using(var effect=new EffectInstance(VertexFormatBits.PositionColored))
                        {
                            vb.Map(vertexFloats);
                            try
                            {
                                var stream=vb.GetVertexStreamPositionColored();
                                for(int i=offset;i<offset+count;i++)
                                {
                                    var t=triangles[i];var c=Ink(t.Color);
                                    stream.AddVertex(new VertexPositionColored(Point(t.A-origin),c));
                                    stream.AddVertex(new VertexPositionColored(Point(t.B-origin),c));
                                    stream.AddVertex(new VertexPositionColored(Point(t.C-origin),c));
                                }
                            }
                            finally{vb.Unmap();}
                            ib.Map(indexShorts);
                            try
                            {
                                var stream=ib.GetIndexStreamTriangle();
                                for(int i=0;i<count;i++)stream.AddTriangle(new IndexTriangle(3*i,3*i+1,3*i+2));
                            }
                            finally{ib.Unmap();}
                            DrawContext.FlushBuffer(vb,vertexCount,ib,indexShorts,format,effect,PrimitiveType.TriangleList,0,count);
                        }
                    }
                }
                finally{DrawContext.SetWorldTransform(Transform.Identity);}
            }
        }
    }
}
