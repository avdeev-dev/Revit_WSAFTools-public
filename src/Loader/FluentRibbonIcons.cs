using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VKiPT.Utilities
{
    // Original Fluent-inspired outlines on a 32-unit grid. No external fonts or assets.
    // Render on the calling UI thread, freeze and cache only bounded 16/32 px variants.
    internal static class FluentRibbonIcons
    {
        static readonly Dictionary<string,string[]> Art = new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["about"] = new[] { "M16,3 A13,13 0 1 1 15.99,3 Z M16,14 V23", "M16,8 V10" },
            ["pipegap"] = new[] { "M5,4 V28 M16,4 V28 M27,4 V28", "M6,16 H15 M8,13 L5,16 L8,19 M13,13 L16,16 L13,19" },
            ["gappreview"] = new[] { "M5,4 V24 M27,4 V24 M5,14 H27", "M11,10 L7,14 L11,18 M21,10 L25,14 L21,18 M12,28 H20" },
            ["gappreview_on"] = new[] { "M5,4 V24 M27,4 V24 M5,14 H27", "M11,10 L7,14 L11,18 M21,10 L25,14 L21,18 M12,26 L16,29 L21,24" },
            ["align"] = new[] { "M5,5 V27 M10,9 H27 M10,23 H27", "M24,13 L20,16 L24,19 M20,16 H10" },
            ["align3d"] = new[] { "M16,3 L27,9 V23 L16,29 L5,23 V9 Z M5,9 L16,15 L27,9 M16,15 V29", "M16,3 V8" },
            ["alignplan"] = new[] { "M4,5 H26 V27 H4 Z M10,5 V27 M4,12 H26", "M17,19 H28 M24,15 L28,19 L24,23" },
            ["alignrot"] = new[] { "M6,22 L22,6 M5,9 V22 H18", "M12,5 A13,13 0 0 1 27,20 M22,16 L27,20 L29,14" },
            ["alignrow"] = new[] { "M4,9 H12 V19 H4 Z M20,9 H28 V19 H20 Z", "M4,24 H28 M4,22 V26 M28,22 V26" },
            ["alignstack"] = new[] { "M8,3 H25 V11 H8 Z M8,21 H25 V29 H8 Z", "M4,3 V29" },
            ["aligntogether"] = new[] { "M4,6 H15 V14 H4 Z M17,19 H28 V27 H17 Z", "M16,3 V29 M11,18 L16,14 L21,18" },
            ["alignupdate"] = new[] { "M4,5 H16 L22,11 L16,17 H4 Z", "M24,15 A7,7 0 1 1 17,25 M24,15 V21 H29" },
            ["autodim"] = new[] { "M6,5 V27 M26,5 V27 M6,16 H26", "M3,19 L9,13 M23,19 L29,13 M11,9 H21" },
            ["autoins_off"] = new[] { "M6,10 H25 A4,6 0 0 1 25,22 H6 M6,10 A4,6 0 1 0 6,22 A4,6 0 1 0 6,10 M12,8 V24 M19,8 V24", "M23,27 H29" },
            ["autoins_on"] = new[] { "M6,10 H25 A4,6 0 0 1 25,22 H6 M6,10 A4,6 0 1 0 6,22 A4,6 0 1 0 6,10 M12,8 V24 M19,8 V24", "M22,26 L25,29 L30,23" },
            ["autotag"] = new[] { "M4,5 H17 L28,16 L17,27 L4,14 Z M9,9 H10", "M11,16 H18 M11,20 H15" },
            ["boxfix"] = new[] { "M5,5 H25 V25 H5 Z M11,11 H19 V19 H11 Z", "M21,27 L25,23 L29,27 M25,23 V30" },
            ["check"] = new[] { "M5,4 H14 V28 H5 M5,9 H10 M5,15 H10 M5,21 H10 M21,5 V18 M18,8 L21,5 L24,8 M18,15 L21,18 L24,15", "M18,25 L22,29 L29,22" },
            ["clear"] = new[] { "M5,20 L17,6 L27,16 L15,28 H11 Z M10,15 L20,25", "M19,28 H29" },
            ["copyinsert"] = new[] { "M3,16 H12 M20,16 H29 M12,11 V21 H20 V11 Z M16,11 V4", "M9,5 H4 V11 M23,5 H28 V11" },
            ["exportdwg"] = new[] { "M6,3 H18 L25,10 V28 H6 Z M18,3 V10 H25 M9,16 H20 V23 H9 Z", "M14,16 V23 M9,19 H20" },
            ["exportfolder"] = new[] { "M3,8 H13 L17,12 H29 V27 H3 Z", "M15,17 H25 M21,13 L25,17 L21,21" },
            ["exportpdf"] = new[] { "M6,3 H18 L25,10 V28 H6 Z M18,3 V10 H25", "M10,23 V15 H14 C19,15 19,20 14,20 H10 M21,20 H29 M25,16 L29,20 L25,24" },
            ["findsel"] = new[] { "M14,4 A10,10 0 1 1 13.99,4 Z M21,21 L29,29", "M14,9 V19 M9,14 H19" },
            ["fish"] = new[] { "M4,16 C11,5 20,5 26,16 C20,27 11,27 4,16 Z M26,16 L30,10 V22 Z", "M9,15 H11" },
            ["inherit_off"] = new[] { "M3,8 H21 M3,24 H21 M9,4 L13,8 L9,12 M9,20 L13,24 L9,28", "M25,12 V20" },
            ["inherit_on"] = new[] { "M3,8 H21 M3,24 H21 M9,4 L13,8 L9,12 M9,20 L13,24 L9,28", "M23,12 V20 L20,17 M23,20 L26,17 M25,27 L28,30 L30,26" },
            ["insulation"] = new[] { "M6,10 H25 A4,6 0 0 1 25,22 H6 M6,10 A4,6 0 1 0 6,22 A4,6 0 1 0 6,10", "M12,7 V25 M19,7 V25 M12,7 H19 M12,25 H19" },
            ["legend"] = new[] { "M4,5 H28 V27 H4 Z M13,5 V27 M4,12 H28 M4,20 H28", "M7,9 H10 M7,16 H10 M7,24 H10" },
            ["links"] = new[] { "M13,11 L17,7 A6,6 0 0 1 25,15 L20,20 M19,21 L15,25 A6,6 0 0 1 7,17 L12,12", "M11,21 L21,11" },
            ["lowheight"] = new[] { "M4,6 H28 V11 H4 Z M4,25 H28 M16,12 L23,23 H9 Z", "M16,16 V19 M16,21 V22" },
            ["modelangles"] = new[] { "M5,26 H27 M5,26 L22,6 M15,26 A10,10 0 0 0 11,18", "M20,9 L27,6" },
            ["multi_off"] = new[] { "M4,8 L16,3 L28,8 L16,13 Z M4,15 L16,20 L28,15 M4,22 L16,27 L28,22", "M23,28 H29" },
            ["multi_on"] = new[] { "M4,8 L16,3 L28,8 L16,13 Z M4,15 L16,20 L28,15 M4,22 L16,27 L28,22", "M22,25 L25,28 L30,22" },
            ["offsetcopy"] = new[] { "M4,4 H17 V17 H4 Z M15,15 H28 V28 H15 Z", "M20,4 H28 V12 M23,9 L28,4" },
            ["openingcheck"] = new[] { "M4,5 H28 V27 H4 Z M10,11 H22 V21 H10 Z", "M18,25 L22,29 L29,22" },
            ["openings"] = new[] { "M4,5 H28 V27 H4 Z M10,11 H22 V21 H10 Z", "M16,13 V19 M13,16 H19" },
            ["params"] = new[] { "M4,8 H28 M4,16 H28 M4,24 H28 M11,5 V11 M21,13 V19 M14,21 V27", "" },
            ["qat"] = new[] { "M4,5 H28 V13 H4 Z M4,18 H28 V27 H4 Z M9,9 H11 M15,9 H17 M21,9 H23", "M11,22 H21" },
            ["rename"] = new[] { "M5,7 H23 V25 H5 Z M9,12 H16 M9,17 H14", "M16,22 L26,12 L29,15 L19,25 L15,26 Z" },
            ["repeat"] = new[] { "M5,13 A11,11 0 0 1 25,8 L28,11 M28,4 V11 H21 M27,19 A11,11 0 0 1 7,24 L4,21 M4,28 V21 H11", "" },
            ["risers"] = new[] { "M6,4 V28 M13,4 V28 M4,10 H15 M4,22 H15", "M21,5 H27 M24,5 V11 M21,14 H27 L21,20 H27 M21,23 H27 V28 H21" },
            ["rotaxis"] = new[] { "M16,3 V29 M7,8 L4,16 L7,24 M25,8 L28,16 L25,24", "M5,16 A11,6 0 1 0 27,16 M23,13 L27,16 L23,19" },
            ["secback"] = new[] { "M13,5 H27 V27 H13 M18,5 V27 M13,12 L18,7 M18,22 L26,14", "M13,16 H3 M8,11 L3,16 L8,21" },
            ["section"] = new[] { "M10,4 H22 V28 H10 Z M10,11 L17,4 M10,19 L22,7 M10,27 L22,15 M16,28 L22,22", "M3,16 H8 M24,16 H29" },
            ["settings"] = new[] { "M16,3 L19,3 L20,7 L24,9 L28,8 L30,12 L27,15 V18 L30,21 L28,25 L24,24 L20,26 L19,30 H13 L12,26 L8,24 L4,25 L2,21 L5,18 V15 L2,12 L4,8 L8,9 L12,7 L13,3 Z M16,11 A5,5 0 1 1 15.99,11 Z", "" },
            ["tasks"] = new[] { "M8,6 H24 V29 H4 V6 H8 M8,4 H20 V9 H8 Z M14,15 H21 M14,23 H21", "M7,14 L9,16 L12,12 M7,22 L9,24 L12,20" },
            ["tosheet"] = new[] { "M4,4 H28 V28 H4 Z M8,8 H24 V19 H8 Z M16,23 H24 M16,26 H24", "M8,23 H12" },
            ["vfpreset"] = new[] { "M4,5 H28 V27 H4 Z M8,11 H24 M8,17 H24 M8,23 H24", "M12,9 V13 M20,15 V19" },
            ["viewfilters"] = new[] { "M4,5 H28 L19,16 V26 L13,29 V16 Z", "M9,9 H23" },
            ["vispane"] = new[] { "M3,13 Q16,1 29,13 Q16,25 3,13 Z M16,9 A4,4 0 1 1 15.99,9 Z", "M7,25 H25 M12,22 V28" },
            ["ceiling"] = new[] { "M4,8 L16,3 L28,8 L16,13 Z M4,8 V13 L16,19 L28,13 V8 M4,21 L16,27 L28,21", "M16,19 V27" },
            ["measure3d"] = new[] { "M4,24 L24,4 L29,9 L9,29 Z M8,20 L12,24 M13,15 L17,19 M18,10 L22,14 M23,5 L27,9", "M3,7 V15 M3,7 H11 M25,24 V29 H30" },
            ["network"] = new[] { "M6,16 H15 L25,6 M15,16 L25,26 M6,13 A3,3 0 1 1 5.99,13 Z M25,3 A3,3 0 1 1 24.99,3 Z M25,23 A3,3 0 1 1 24.99,23 Z", "M15,13 A3,3 0 1 1 14.99,13 Z" },
            ["docaudit"] = new[] { "M4,3 H22 V28 H4 Z M8,8 H18 M8,13 H18 M8,18 H13", "M22,18 A5,5 0 1 1 21.99,18 Z M25,27 L29,30" },
            ["alignlink"] = new[] { "M4,5 V27 M28,5 V27 M9,10 H23 M9,22 H23", "M12,13 L9,16 L12,19 M20,13 L23,16 L20,19 M9,16 H23" },
            ["rollback"] = new[] { "M7,10 H18 A10,10 0 0 1 18,28 H10 M7,10 L14,3 M7,10 L14,17", "" },
            ["update"] = new[] { "M5,14 A11,11 0 0 1 25,8 L28,11 M28,4 V11 H21 M27,19 A11,11 0 0 1 7,24 L4,21 M4,28 V21 H11", "M16,10 V21 M12,17 L16,21 L20,17" },
            ["access"] = new[] { "M16,3 L27,7 V15 Q27,24 16,29 Q5,24 5,15 V7 Z", "M10,16 L14,20 L22,11" },
            ["logs"] = new[] { "M5,3 H19 L26,10 V28 H5 Z M19,3 V10 H26 M9,12 H16 M9,17 H16", "M16,23 H29 M25,19 L29,23 L25,27" },
            ["ribbon"] = new[] { "M3,4 H29 V28 H3 Z M3,11 H29 M8,7 H12 M17,7 H23 M8,16 H13 V23 H8 Z M18,16 H24", "M18,20 H24" },
            ["settingslink"] = new[] { "M4,6 H28 M4,16 H28 M4,26 H28", "M10,3 V9 M22,13 V19 M14,23 V29" },
        };
        static readonly Dictionary<string,string> Legacy = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ceiling"] = "lowheight",
            ["network"] = "risers",
            ["measure3d"] = "autodim",
            ["docaudit"] = "autotag",
            ["alignlink"] = "align",
            ["rollback"] = "repeat",
            ["update"] = "repeat",
            ["pipegap"] = "autodim",
            ["gappreview"] = "autodim",
            ["gappreview_on"] = "autodim",
            ["access"] = "settings",
            ["logs"] = "about",
            ["ribbon"] = "settings",
            ["settingslink"] = "settings",
        };
        static readonly Dictionary<string,BitmapSource> Cache = new Dictionary<string,BitmapSource>(StringComparer.OrdinalIgnoreCase);
        static readonly object Gate = new object();
        internal static IEnumerable<string> Keys => Art.Keys.OrderBy(k=>k,StringComparer.Ordinal);

        internal static string LegacyFile(string file)
        {
            if(!TryName(file,out var key,out var size)||!Legacy.TryGetValue(key,out var old))return file;
            return old+size+".png";
        }

        static bool TryName(string file,out string key,out int size)
        {
            key=null;size=0;
            if(string.IsNullOrEmpty(file)||!file.EndsWith(".png",StringComparison.OrdinalIgnoreCase)||file.Length<=6)return false;
            int n=file.Length-6;
            if(!int.TryParse(file.Substring(n,2),out size)||(size!=16&&size!=32))return false;
            key=file.Substring(0,n);
            return true;
        }

        internal static BitmapSource Get(string file,bool dark,string group=null,bool active=false)
        {
            if(!TryName(file,out var key,out var size)||!Art.TryGetValue(key,out var paths))return null;
            string palette=Palette(group);
            bool highContrast=SystemParameters.HighContrast;
            string id=key+size+(dark?"d":"l")+"|"+palette+"|"+active+"|"+highContrast;
            lock(Gate)
            {
                if(Cache.TryGetValue(id,out var cached))return cached;
                var normal=dark?Color.FromRgb(214,223,231):Color.FromRgb(65,78,90);
                var accent=dark?Color.FromRgb(151,186,207):Color.FromRgb(51,104,134);
                if(!highContrast&&!string.IsNullOrEmpty(palette))
                {
                    normal=Tint(palette,dark);
                    accent=normal;
                }
                if(highContrast){normal=SystemColors.ControlTextColor;accent=normal;}
                Color tile=highContrast?SystemColors.HighlightColor:(dark?Color.FromRgb(51,103,145):Color.FromRgb(30,93,145));
                if(active)normal=accent=highContrast?SystemColors.HighlightTextColor:Colors.White;
                // State distinction relies on a filled tile and a label, not colour alone.
                var visual=new DrawingVisual();
                using(var dc=visual.RenderOpen())
                {
                    dc.PushTransform(new ScaleTransform(size/32.0,size/32.0));
                    dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,32,32));
                    if(active){
                        dc.DrawRoundedRectangle(new SolidColorBrush(tile),null,new Rect(0,0,32,32),5,5);
                        dc.PushTransform(new ScaleTransform(.83,.83,16,16));
                    }
                    Draw(dc,paths[0],normal,size==16?2.5:2.0);
                    if(!string.IsNullOrEmpty(paths[1]))Draw(dc,paths[1],accent,size==16?2.5:2.0);
                    if(active)dc.Pop();
                    dc.Pop();
                }
                var bmp=new RenderTargetBitmap(size,size,96,96,PixelFormats.Pbgra32);
                bmp.Render(visual);bmp.Freeze();
                Cache[id]=bmp;
                return bmp;
            }
        }

        static string Palette(string group)
        {
            switch(group)
            {
                case "Сети": case "Сети — тест": return "green";
                case "Экспорт вида": return "blue";
                case "Выравнивание": return "red";
                case "Зазоры": return "purple";
                case "Вид": case "Фильтры видов": case "Измерения — тест": return "teal";
                case "Условные обозначения": case "Оформление": case "Листы и виды": return "gold";
                case "Расстановка отверстий": return "orange";
                case "Инструменты": case "Связанные файлы": return "indigo";
                default: return "";
            }
        }
        static Color Tint(string p,bool dark)
        {
            switch(p)
            {
                case "green":return dark?Color.FromRgb(158,206,171):Color.FromRgb(49,109,66);
                case "blue":return dark?Color.FromRgb(151,203,239):Color.FromRgb(36,101,151);
                case "red":return dark?Color.FromRgb(235,168,166):Color.FromRgb(157,65,66);
                case "purple":return dark?Color.FromRgb(207,183,240):Color.FromRgb(109,70,153);
                case "teal":return dark?Color.FromRgb(154,214,209):Color.FromRgb(34,116,112);
                case "gold":return dark?Color.FromRgb(235,207,146):Color.FromRgb(130,94,23);
                case "orange":return dark?Color.FromRgb(240,190,144):Color.FromRgb(156,85,29);
                default:return dark?Color.FromRgb(174,194,238):Color.FromRgb(67,89,151);
            }
        }

        static void Draw(DrawingContext dc,string path,Color color,double thickness)
        {
            var geometry=Geometry.Parse(path);
            var brush=new SolidColorBrush(color);brush.Freeze();
            var pen=new Pen(brush,thickness){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
            pen.Freeze();
            dc.DrawGeometry(null,pen,geometry);
        }
    }
}
