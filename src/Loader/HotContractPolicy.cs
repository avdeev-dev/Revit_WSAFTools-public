using System;

namespace WFAS.HotUpdate
{
    // A versioned compatibility declaration, not publisher trust or execution permission.
    public static class HotContractPolicy
    {
        public static bool Matches(string expectedProduct, string schema, string product, string revision)
        {
            string supportedRevision;
            switch (expectedProduct)
            {
                case "WFAS_Tools": supportedRevision = "1"; break;
                case "PBCord": supportedRevision = "2"; break;
                default: return false;
            }
            return string.Equals(schema, "1", StringComparison.Ordinal) &&
                string.Equals(product, expectedProduct, StringComparison.Ordinal) &&
                string.Equals(revision, supportedRevision, StringComparison.Ordinal);
        }
    }
}
