using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VKiPT.Utilities;

static class Program
{
    [STAThread]
    static void Main()
    {
        var keys=FluentRibbonIcons.Keys.ToList();
        var original=Directory.GetFiles("src/Loader/Icons","*32.png").Select(f=>Path.GetFileName(f).Replace("32.png","")).ToArray();
        foreach(var k in original)
            if(!keys.Contains(k))throw new Exception("Missing original icon: "+k);
        foreach(bool dark in new[]{false,true})
        foreach(int size in new[]{16,32})
        {
            var hashes=new HashSet<string>();
            foreach(var key in keys)
            {
                var image=FluentRibbonIcons.Get(key+size+".png",dark);
                if(image==null||!image.IsFrozen||image.PixelWidth!=size||image.PixelHeight!=size)throw new Exception("Bad image: "+key);
                var bytes=new byte[size*size*4];image.CopyPixels(bytes,size*4,0);
                int painted=0;
                for(int i=3;i<bytes.Length;i+=4)if(bytes[i]>16)painted++;
                if(painted<size||painted>size*size*0.85)throw new Exception("Blank or dense: "+key);
                if(!hashes.Add(Convert.ToHexString(SHA256.HashData(bytes))))throw new Exception("Duplicate icon: "+key);
                if(!ReferenceEquals(image,FluentRibbonIcons.Get(key+size+".png",dark)))throw new Exception("Cache: "+key);
            }
            Console.WriteLine("PASS: "+keys.Count+" unique icons, "+size+" px, dark="+dark);
        }
        if(FluentRibbonIcons.Get("unknown32.png",false)!=null||FluentRibbonIcons.Get("check24.png",false)!=null)throw new Exception("Fallback");
        if(FluentRibbonIcons.LegacyFile("network32.png")!="risers32.png")throw new Exception("Legacy mapping");
        Directory.CreateDirectory("icon-preview");
        foreach(bool dark in new[]{false,true})Atlas(keys,dark);
        Console.WriteLine("PASS: coverage, cache, fallback and preview");
    }

    static void Atlas(List<string> keys,bool dark)
    {
        const int cols=8,w=120,h=84;
        int rows=(keys.Count+cols-1)/cols;
        var bg=new SolidColorBrush(dark?Color.FromRgb(55,64,78):Color.FromRgb(247,248,250));
        var fg=new SolidColorBrush(dark?Color.FromRgb(214,223,231):Color.FromRgb(65,78,90));
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen())
        {
            dc.DrawRectangle(bg,null,new Rect(0,0,cols*w,rows*h));
            for(int i=0;i<keys.Count;i++)
            {
                double x=i%cols*w,y=i/cols*h;
                dc.DrawImage(FluentRibbonIcons.Get(keys[i]+"32.png",dark),new Rect(x+30,y+10,32,32));
                dc.DrawImage(FluentRibbonIcons.Get(keys[i]+"16.png",dark),new Rect(x+76,y+18,16,16));
                var label=new FormattedText(keys[i],CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),11,fg,1);
                dc.DrawText(label,new Point(x+(w-label.Width)/2,y+50));
            }
        }
        var bmp=new RenderTargetBitmap(cols*w,rows*h,96,96,PixelFormats.Pbgra32);bmp.Render(visual);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
        using(var file=File.Create("icon-preview/"+(dark?"dark":"light")+".png"))png.Save(file);
    }
}
