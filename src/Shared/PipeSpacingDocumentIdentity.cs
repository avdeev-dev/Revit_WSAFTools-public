namespace VKiPT.Utilities.Shared
{
    /// <summary>
    /// Compares Revit document identities obtained from Document.GetHashCode().
    /// Autodesk guarantees the same hash for Document instances representing the same
    /// document currently open in the Revit session.
    /// </summary>
    internal static class PipeSpacingDocumentIdentity
    {
        internal static bool SameDocument(int firstIdentity, int secondIdentity)
        {
            return firstIdentity == secondIdentity;
        }
    }
}
