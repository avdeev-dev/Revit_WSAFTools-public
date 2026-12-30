// Deliberately small test doubles; actual Revit API type/member compatibility
// is independently checked by the full Core build using Revit 2024 references.
// This harness tests the wrapper's guards and exact dispatch, not Revit behavior.
namespace Autodesk.Revit.DB
{
    public sealed record ElementId(int Value);
    public sealed class Document
    {
        public bool IsReadOnly, IsFamilyDocument, IsModifiable;
    }
    public sealed class View3D
    {
        public Document Document;
        public ElementId Id;
        public bool IsValidObject = true, IsTemplate, IsPerspective;
    }
}
namespace Autodesk.Revit.UI
{
    using Autodesk.Revit.DB;
    public sealed class UIDocument
    {
        public Document Document;
        public View3D ActiveView;
    }
    public enum PostableCommand { AlignedDimension, LinearDimension }
    public sealed class RevitCommandId
    {
        public static bool Missing;
        public static PostableCommand LastLookup;
        public static RevitCommandId LookupPostableCommandId(PostableCommand command)
        {
            LastLookup = command;
            return Missing ? null : new RevitCommandId();
        }
    }
    public sealed class UIApplication
    {
        public UIDocument ActiveUIDocument;
        public bool CanPost = true;
        public int CanPostCalls, PostCalls;
        public Exception PostError;
        public RevitCommandId Checked, Posted;
        public bool CanPostCommand(RevitCommandId id) { CanPostCalls++; Checked = id; return CanPost; }
        public void PostCommand(RevitCommandId id) { PostCalls++; Posted = id; if (PostError != null) throw PostError; }
    }
}
namespace Autodesk.Revit.Exceptions
{
    public sealed class ArgumentException : System.Exception { }
    public sealed class InvalidOperationException : System.Exception { }
}
