using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using VKiPT.Utilities.Documentation;

namespace VKiPT.Utilities
{
    internal sealed class SelectionSection
    {
        internal BoundingBoxXYZ Box;
        internal int Included, Skipped;
        internal double MarginMm;
        internal List<string> Similar = new List<string>();
        internal bool SimilarCheckLimited;
    }

    internal static class SelectionSectionBuilder
    {
        static readonly HashSet<long> Categories = new HashSet<long>
        {
            (long)BuiltInCategory.OST_PipeCurves,(long)BuiltInCategory.OST_FlexPipeCurves,
            (long)BuiltInCategory.OST_PipeFitting,(long)BuiltInCategory.OST_PipeAccessory,
            (long)BuiltInCategory.OST_PipeInsulations,(long)BuiltInCategory.OST_PlumbingFixtures,
            (long)BuiltInCategory.OST_MechanicalEquipment,(long)BuiltInCategory.OST_Sprinklers,
            (long)BuiltInCategory.OST_DuctCurves,(long)BuiltInCategory.OST_DuctFitting,
            (long)BuiltInCategory.OST_DuctAccessory,(long)BuiltInCategory.OST_DuctInsulations
        };
        internal static bool Supported(Element e)=>e!=null&&e.Category!=null&&Categories.Contains(e.Category.Id.Value)&&!(e is ElementType);

        static IEnumerable<XYZ> Corners(BoundingBoxXYZ b)
        {
            foreach(double x in new[]{b.Min.X,b.Max.X})
            foreach(double y in new[]{b.Min.Y,b.Max.Y})
            foreach(double z in new[]{b.Min.Z,b.Max.Z})yield return b.Transform.OfPoint(new XYZ(x,y,z));
        }
        internal static SelectionSection Build(Document doc,ViewPlan plan,ICollection<ElementId> ids,bool transverse,bool flip,double marginMm)
        {
            if(ids==null||ids.Count==0||ids.Count>2000)throw new InvalidOperationException("Выберите от 1 до 2000 элементов.");
            if(double.IsNaN(marginMm)||double.IsInfinity(marginMm)||marginMm<0||marginMm>5000)
                throw new InvalidOperationException("Запас должен быть от 0 до 5000 мм.");
            XYZ d=transverse?plan.UpDirection:plan.RightDirection;
            d=new XYZ(d.X,d.Y,0);
            if(d.GetLength()<1e-9)throw new InvalidOperationException("Не определено направление плана.");
            d=d.Normalize();if(flip)d=d.Negate();
            var t=Transform.Identity;
            t.BasisX=d;t.BasisY=XYZ.BasisZ;t.BasisZ=d.CrossProduct(XYZ.BasisZ);
            var inv=t.Inverse;
            var envelope=new SectionEnvelope();
            var result=new SelectionSection{MarginMm=marginMm};
            foreach(var id in ids)
            {
                var e=doc.GetElement(id);
                if(!Supported(e)){result.Skipped++;continue;}
                var b=e.get_BoundingBox(null);
                if(b==null){result.Skipped++;continue;}
                var points=Corners(b).Select(p=>inv.OfPoint(p)).ToList();
                if(points.Any(p=>!Finite(p.X)||!Finite(p.Y)||!Finite(p.Z))){result.Skipped++;continue;}
                foreach(var p in points)envelope.Add(p.X,p.Y,p.Z);
                result.Included++;
            }
            if(!envelope.Expand(U.Mm(marginMm),U.Mm(100)))throw new InvalidOperationException("Не найдены пригодные габариты инженерных элементов.");
            if(Math.Max(envelope.X1-envelope.X0,Math.Max(envelope.Y1-envelope.Y0,envelope.Z1-envelope.Z0))>U.Mm(100000))
                throw new InvalidOperationException("Габарит узла превышает 100 м. Уточните выбор.");
            double cx=(envelope.X0+envelope.X1)/2,cy=(envelope.Y0+envelope.Y1)/2;
            // CreateSection uses BasisZ as view direction, local min Z as near plane.
            t.Origin=t.OfPoint(new XYZ(cx,cy,envelope.Z0));
            result.Box=new BoundingBoxXYZ{Transform=t,
                Min=new XYZ(envelope.X0-cx,envelope.Y0-cy,0),
                Max=new XYZ(envelope.X1-cx,envelope.Y1-cy,envelope.Z1-envelope.Z0)};
            FindSimilar(doc,result);
            return result;
        }

        static bool Finite(double d)=>!double.IsNaN(d)&&!double.IsInfinity(d);

        static void FindSimilar(Document doc,SelectionSection result)
        {
            var target=result.Box;
            var inv=target.Transform.Inverse;
            var wanted=new SectionEnvelope();
            wanted.Add(target.Min.X,target.Min.Y,target.Min.Z);wanted.Add(target.Max.X,target.Max.Y,target.Max.Z);
            int examined=0;
            foreach(var v in new FilteredElementCollector(doc).OfClass(typeof(ViewSection)).Cast<ViewSection>())
            {
                if(++examined>2000){result.SimilarCheckLimited=true;break;}
                try
                {
                    if(v.IsTemplate||v.ViewType!=ViewType.Section||!v.CropBoxActive)continue;
                    if(v.ViewDirection.DotProduct(target.Transform.BasisZ)<0.9998)continue;
                    var box=v.CropBox;if(box==null)continue;
                    var actual=new SectionEnvelope();
                    foreach(var p in Corners(box).Select(x=>inv.OfPoint(x)))actual.Add(p.X,p.Y,p.Z);
                    if(wanted.Near(actual,U.Mm(50)))result.Similar.Add(v.Name);
                    if(result.Similar.Count>=10){result.SimilarCheckLimited=true;break;}
                }
                catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
                catch{result.SimilarCheckLimited=true;}
            }
        }
    }
}
