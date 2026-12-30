using VKiPT.Utilities;
int passed=0;
void Check(bool ok,string name){if(!ok)throw new Exception("FAIL "+name);passed++;Console.WriteLine("PASS "+name);}
MeasurePoint3 P(double x,double y,double z)=>new MeasurePoint3(x,y,z);
var right=P(1,0,0);var up=P(0,0,1);var forward=P(0,1,0);var eye=P(0,-20,0);
MeasurementDetachedLine L(MeasurePoint3 a,MeasurePoint3 b,int c=0,string t="")=>new MeasurementDetachedLine(a,b,c,t);
MeasurementGraphicFrame Draw(IEnumerable<MeasurementDetachedLine> lines,double scale=.01,bool perspective=false,MeasurePoint3? axis=null,MeasurePoint3? camera=null)
    =>MeasurementGraphicPrimitives.Build(lines,right,up,axis??forward,camera??eye,scale,20,perspective);
bool Equal(MeasurePoint3 a,MeasurePoint3 b)=>(a-b).Norm<1e-8;
bool Finite(MeasurementTriangle t)=>t.A.IsFinite&&t.B.IsFinite&&t.C.IsFinite;
IEnumerable<MeasurePoint3> Vertices(IEnumerable<MeasurementTriangle> triangles)=>triangles.SelectMany(t=>new[]{t.A,t.B,t.C});
double Extent(IEnumerable<MeasurementTriangle> tris,MeasurePoint3 axis)
{
    var v=Vertices(tris).Select(p=>p.Dot(axis)).ToArray();return v.Max()-v.Min();
}
bool Close(double a,double b)=>Math.Abs(a-b)<1e-7;
var a=P(10,20,30);var b=P(20,25,32);var line=L(a,b,2,"1234 мм");
var drawn=Draw(new[]{line});
Check(drawn.Strokes.Count==1&&drawn.Triangles.Count>24,"measured number rendered as filled, bold vector glyphs");
Check(Equal(drawn.Strokes[0].A,a)&&Equal(drawn.Strokes[0].B,b),"actual segment endpoints are not moved by labels");
Check(drawn.Strokes[0].Color==2&&drawn.Triangles.All(Finite),"floor color retained and all finite coordinates");
Check(drawn.Triangles.Any(x=>x.Color==MeasurementGraphicPrimitives.DarkInk)&&drawn.Triangles.Any(x=>x.Color==MeasurementGraphicPrimitives.LightInk),"contrasting dark outline and white ink");
Check(drawn.Triangles.Skip(16).All(x=>Math.Abs(x.A.Y-x.B.Y)<1e-9&&Math.Abs(x.A.Y-x.C.Y)<1e-9),"badge and label glyphs lie in camera-facing planes");
Check(drawn.Triangles.All(x=>(x.B-x.A).Cross(x.C-x.A).Dot(forward)<0),"opaque triangles wound toward orthographic eye");

var plain=Draw(new[]{L(P(0,0,0),P(4,0,0))});
Check(plain.Strokes.Count==1&&plain.Triangles.Count==16,"no-label exact line, two filled strips and outlined endpoints");
Check(Close(Extent(plain.Triangles.Take(2),up),.01*MeasurementGraphicPrimitives.OutlinePixels)
    &&Close(Extent(plain.Triangles.Skip(2).Take(2),up),.01*MeasurementGraphicPrimitives.LinePixels),"camera-facing line has 5px dark halo and 2.6px colored core");
Check(Extent(plain.Triangles.Skip(4).Take(2),up)>.10,"endpoint diamond is visibly larger than thin cross");
var witness=Draw(new[]{L(P(0,0,0),P(4,0,0),1)});
Check(witness.Strokes[0].Color==MeasurementGraphicPrimitives.WitnessInk&&witness.Triangles.Count==12
    &&Close(Extent(witness.Triangles.Skip(2).Take(2),up),.014),"unlabelled blue witness is dimmer and thinner, without a second numeric badge");
var zoomed=Draw(new[]{L(P(0,0,0),P(4,0,0))},.02);
Check(Close(Extent(zoomed.Triangles.Take(2),up)/Extent(plain.Triangles.Take(2),up),2),"line thickness follows orthographic zoom");

var contact=Draw(new[]{L(a,a,0,"0 мм")});
Check(contact.Strokes.Count==0&&contact.Triangles.Count>6&&contact.Triangles.All(Finite),"zero clearance draws highlighted endpoint and zero badge without degenerate line");
var small=Draw(new[]{L(P(0,0,0),P(.01,0,0),0,"3,0 мм")});
var large=Draw(new[]{L(P(0,0,0),P(4,0,0),0,"3,0 мм")});
Check(Close(Extent(small.Triangles.Skip(16).Take(2),up),Extent(large.Triangles.Skip(16).Take(2),up))
    &&Extent(small.Triangles.Skip(16).Take(2),up)>.30,"short clearances use same readable label size as longer segments");
var horizontal=large;
Check(Vertices(horizontal.Triangles.Skip(16).Take(2)).All(p=>p.Z>0),"badge is above horizontal dimension, not on its stroke");
var vertical=Draw(new[]{L(P(0,0,0),P(0,0,4),2,"1200 мм")});
Check(Vertices(vertical.Triangles.Skip(16).Take(2)).All(p=>p.X>0),"vertical badge is right of line with clear gap");
var repeated=Draw(new[]{L(P(0,0,0),P(4,0,0),0,"3,0 мм"),L(P(0,0,0),P(4,0,0),1,"3,0 мм")});
Check(Vertices(repeated.Triangles.Skip(horizontal.Triangles.Count+16).Take(2)).All(p=>p.Z<0),"second overlapping badge tries alternate nearby side");

var bad=Draw(new[]{L(a,P(double.NaN,0,0)),L(a,P(double.PositiveInfinity,0,0)),L(a,b,5)});
Check(bad.Strokes.Count==0&&bad.Triangles.Count==0,"invalid coordinates and colors are dropped");
Check(MeasurementGraphicPrimitives.Supported("ΔZ −123,5 мм")&&MeasurementGraphicPrimitives.Supported("1\u202f234.5 мм"),"numeric labels include delta signs decimal and narrow-space grouping");
Check(!MeasurementGraphicPrimitives.Supported("Невозможно")&&!MeasurementGraphicPrimitives.Supported(new string('1',25)),"unsupported prose and oversize labels refused rather than misrepresented");
Check(Draw(new[]{L(a,b,0,"Невозможно")}).Triangles.Count==16,"unsupported label leaves accurate segment and markers");
var absent=Draw(new[]{line},scale:0);
var invalidCamera=Draw(new[]{line},axis:P(0,0,0));
Check(absent.Strokes.Count==1&&absent.Triangles.Count==0&&invalidCamera.Strokes.Count==1&&invalidCamera.Triangles.Count==0,"camera unavailable returns exact base segment only");
var near=Draw(new[]{L(P(0,0,0),P(4,0,0),0,"100 мм")},.001,true);
var far=Draw(new[]{L(P(0,20,0),P(4,20,0),0,"100 мм")},.001,true);
Check(Close(Extent(far.Triangles.Skip(4).Take(2),up)/Extent(near.Triangles.Skip(4).Take(2),up),2),"perspective marker scales with camera distance");
var behind=Draw(new[]{L(P(0,-50,0),P(4,-50,0),0,"100 мм")},.001,true);
Check(behind.Strokes.Count==1&&behind.Triangles.Count==0,"behind-camera labels omitted");
var endOn=Draw(new[]{L(P(0,0,0),P(0,4,0),0,"1200 мм")});
Check(endOn.Strokes.Count==1&&endOn.Triangles.Count>12&&endOn.Triangles.All(Finite),"end-on line retains exact geometry and visible point/label without invalid triangle strip");

var farOrigin=Draw(new[]{L(P(100000000,100000000,100),P(100000000.1,100000000,101),1,"304.8 мм")});
Check(farOrigin.Strokes.Count==1&&farOrigin.Triangles.Count>16&&farOrigin.Triangles.All(Finite),"large shared coordinates retained as finite doubles");
var stress=Draw(Enumerable.Repeat(L(a,b,1,new string('8',24)),1000));
Check(stress.Strokes.Count==MeasurementGraphicPrimitives.MaximumLines&&stress.Triangles.Count<=MeasurementGraphicPrimitives.MaximumTriangles&&stress.Triangles.Count==MeasurementGraphicPrimitives.MaximumLines*(16+8+24*14),"bounded line/name/filled geometry counts under dense inputs");
Check(stress.Triangles.All(x=>(x.B-x.A).Cross(x.C-x.A).Norm>1e-18),"stress no degenerate native triangle primitive");
Console.WriteLine($"TOTAL PASS {passed}");
