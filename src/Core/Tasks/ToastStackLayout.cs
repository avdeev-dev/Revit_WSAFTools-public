using System;
using System.Drawing;

namespace VKiPT.Utilities
{
    // Native-pixel rectangles; reservation is conservative and never overlaps.
    // A failed attempt leaves the prior layout unchanged, so the caller may defer it.
    internal sealed class ToastStackLayout
    {
        readonly int left,top,bottom,gap;
        int right,y,columnWidth;
        internal ToastStackLayout(Rectangle work,int margin,int gap)
        {
            margin=Math.Max(0,margin);this.gap=Math.Max(0,gap);
            left=work.Left+margin;top=work.Top+margin;bottom=work.Bottom-margin;
            right=work.Right-margin;y=bottom;
        }
        internal bool TryReserve(int width,int height,out Rectangle slot)
        {
            slot=Rectangle.Empty;
            if(width<=0||height<=0||height>bottom-top)return false;
            int candidateRight=right,candidateY=y,candidateColumn=columnWidth;
            if(candidateColumn>0&&candidateY-height<top)
            {candidateRight-=candidateColumn+gap;candidateY=bottom;candidateColumn=0;}
            if(candidateRight-width<left||candidateY-height<top)return false;
            slot=new Rectangle(candidateRight-width,candidateY-height,width,height);
            right=candidateRight;y=slot.Top-gap;columnWidth=Math.Max(candidateColumn,width);
            return true;
        }
    }
}
