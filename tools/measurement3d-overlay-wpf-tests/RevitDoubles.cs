// Only the API shape is stubbed. The tested OverlayWindow, WPF drawing,
// actual HWND flags and hit-test hook are the production implementations.
using System;
using System.Collections.Generic;
namespace Autodesk.Revit.DB
{
    internal sealed class XYZ {internal double X{get;set;} internal double Y{get;set;} internal double Z{get;set;}}
    internal sealed class ElementId {internal long Value{get;set;}}
    internal sealed class Document {}
    internal class View3D
    {
        internal Document Document{get;set;}
        internal ElementId Id{get;set;}
        internal bool IsValidObject{get;set;} internal bool IsTemplate{get;set;} internal bool IsPerspective{get;set;}
        internal XYZ RightDirection{get;set;} internal XYZ UpDirection{get;set;}
    }
    internal sealed class Rectangle : IDisposable
    {
        internal int Left{get;set;} internal int Top{get;set;} internal int Right{get;set;} internal int Bottom{get;set;}
        public void Dispose(){}
    }
}
namespace Autodesk.Revit.UI
{
    using Autodesk.Revit.DB;
    internal sealed class UIApplication {internal IntPtr MainWindowHandle{get;set;} internal UIDocument ActiveUIDocument{get;set;}}
    internal sealed class UIDocument
    {
        internal Document Document{get;set;}
        internal View3D ActiveView{get;set;}
        internal IList<UIView> GetOpenUIViews()=>Array.Empty<UIView>();
    }
    internal sealed class UIView : IDisposable
    {
        internal ElementId ViewId{get;set;}
        internal Rectangle GetWindowRectangle()=>null;
        internal IList<XYZ> GetZoomCorners()=>Array.Empty<XYZ>();
        public void Dispose(){}
    }
}
namespace VKiPT.Utilities
{
    using Autodesk.Revit.DB;
    internal sealed class MeasurementGraphicLine {internal XYZ A{get;set;} internal XYZ B{get;set;} internal int Color{get;set;} internal string Label{get;set;}}
    internal static class CrashLog {internal static void Write(Exception ex,string context)=>Console.WriteLine(context+": "+ex.Message);}
}
