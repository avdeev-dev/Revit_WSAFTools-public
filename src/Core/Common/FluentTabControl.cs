using System.Drawing;
using System.Windows.Forms;

namespace VKiPT.Utilities
{
    // Native selection and keyboard handling, custom painting of the full tab surface.
    internal sealed class FluentTabControl : TabControl
    {
        internal FluentTabControl()
        {
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(FluentTheme.For(FindForm()).Bg);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var p=FluentTheme.For(FindForm());
            e.Graphics.Clear(p.Bg);
            var page=DisplayRectangle;
            if(page.Width>0&&page.Height>0)
            {
                using(var brush=new SolidBrush(p.Card))e.Graphics.FillRectangle(brush,page);
            }
            for(int i=0;i<TabCount;i++)
            {
                Rectangle r=GetTabRect(i);if(r.Width<4||r.Height<4)continue;
                bool selected=i==SelectedIndex;
                using(var brush=new SolidBrush(selected?p.Card:p.Bg))e.Graphics.FillRectangle(brush,r);
                TextRenderer.DrawText(e.Graphics,TabPages[i].Text,Font,r,selected?p.Text:p.Text2,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
                if(selected){using(var brush=new SolidBrush(p.Accent))e.Graphics.FillRectangle(brush,r.X+2,r.Bottom-3,r.Width-4,2);}
                if(selected&&Focused)ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(r,-3,-4),p.Text,p.Card);
            }
        }
        protected override void OnSelectedIndexChanged(System.EventArgs e){base.OnSelectedIndexChanged(e);Invalidate();}
    }
}
