namespace VKiPT.Utilities
{
    internal static class StripGeometryGuard
    {
        internal static bool IsSeparated(double left,double top,double right,double bottom,
            double tabsBottom,double documentTop,double hostTop,
            int nativeLeft,int nativeTop,int nativeRight,int nativeBottom)
        {
            return right>left&&bottom>top&&nativeRight>nativeLeft&&nativeBottom>nativeTop
                && top>=tabsBottom-2&&bottom<=documentTop+2&&bottom<=hostTop+2
                && bottom<=nativeTop+2&&right>nativeLeft&&left<nativeRight;
        }
        internal static bool IsSeparatedBottom(double left,double top,double right,double bottom,
            double tabsBottom,double documentBottom,double hostBottom,
            int nativeLeft,int nativeTop,int nativeRight,int nativeBottom)
        {
            return right>left&&bottom>top&&nativeRight>nativeLeft&&nativeBottom>nativeTop
                && top>=tabsBottom-2&&top>=documentBottom-2&&top>=hostBottom-2
                && top>=nativeBottom-2&&right>nativeLeft&&left<nativeRight;
        }
    }
}
