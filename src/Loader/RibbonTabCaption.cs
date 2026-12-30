using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.UI;
using AW=Autodesk.Windows;

namespace VKiPT.Utilities.Loader
{
    // AdWindows exposes RibbonTab.Title, Name, Id and Description in Revit
    // 2024. The tab type has no native Image property. Use a single drop
    // glyph as the display title, never edit tab identity or templates.
    internal static class RibbonTabCaption
    {
        static AW.RibbonTab owned;
        static string nativeId,nativeName,originalDescription;
        static bool descriptionChanged;
        static AW.RibbonTab[] Tabs()=>AW.ComponentManager.Ribbon?.Tabs?.ToArray()??Array.Empty<AW.RibbonTab>();
        static bool OwnIdentity(AW.RibbonTab t)=>t!=null&&string.Equals(t.Id,nativeId,StringComparison.Ordinal)&&string.Equals(t.Name,nativeName,StringComparison.Ordinal);
        internal static AW.RibbonTab Find(string name)
        {
            try
            {
                var tabs=Tabs();
                if(name!=RibbonCaptionPolicy.FullName)
                {
                    var matches=tabs.Where(t=>t.Title==name||t.Id==name||t.Name==name).ToArray();return matches.Length==1?matches[0]:null;
                }
                if(owned!=null)
                {
                    // A recreated tab is accepted only with the same stable
                    // native identity and a known caption, never from glyph alone.
                    if(tabs.Any(t=>ReferenceEquals(t,owned))&&OwnIdentity(owned))return owned;
                    if(!string.IsNullOrEmpty(nativeId)||!string.IsNullOrEmpty(nativeName))
                    {
                        var same=tabs.Where(t=>OwnIdentity(t)&&RibbonCaptionPolicy.KnownTitle(t.Title)).ToArray();
                        if(same.Length==1){owned=same[0];return owned;}
                    }
                    return null;
                }
                var candidates=tabs.Where(t=>t.Title==name||t.Id==name||t.Name==name).ToArray();
                if(candidates.Length!=1||candidates[0].Title!=name)return null;
                var tab=candidates[0];
                if(string.IsNullOrEmpty(tab.Id)&&string.IsNullOrEmpty(tab.Name))return null;
                owned=tab;nativeId=tab.Id;nativeName=tab.Name;originalDescription=tab.Description;return owned;
            }
            catch{return null;}
        }
        // Revit API may return a different set if a native ribbon implementation
        // uses the visible string for lookup. Refuse that case instead of
        // attempting to rewrite IDs or to shim other add-ins' tabs.
        static string[] Signature(IEnumerable<RibbonPanel> panels)
        {
            if(panels==null)return Array.Empty<string>();
            return panels.Select(p=>p.Name+"|"+string.Join(";",p.GetItems().SelectMany(it=>it is PulldownButton menu?new RibbonItem[]{it}.Concat(menu.GetItems()):new[]{it})
                .Select(it=>it.Name).OrderBy(n=>n,StringComparer.Ordinal))).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
        }
        static bool OwnPanelSet(string[] signature)=>signature!=null&&signature.Length>1&&signature.Any(s=>s.StartsWith("Настройки|",StringComparison.Ordinal)&&s.Contains("VKiPT_Management"));
        static bool RestoreFull(AW.RibbonTab tab,UIControlledApplication controlled,UIApplication ui)
        {
            if(tab==null||!OwnIdentity(tab)||!Tabs().Any(t=>ReferenceEquals(t,tab)))return false;
            if(tab.Title==RibbonCaptionPolicy.Drop)tab.Title=RibbonCaptionPolicy.FullName;
            if(descriptionChanged){try{tab.Description=originalDescription;}catch{}descriptionChanged=false;}
            var a=Signature(controlled.GetRibbonPanels(RibbonCaptionPolicy.FullName));
            var b=Signature(ui.GetRibbonPanels(RibbonCaptionPolicy.FullName));
            return OwnIdentity(tab)&&tab.Title==RibbonCaptionPolicy.FullName&&OwnPanelSet(a)&&OwnPanelSet(b)&&RibbonCaptionPolicy.SamePanelSignature(a,b);
        }
        internal static string Apply(UIControlledApplication controlled,UIApplication ui,bool compact)
        {
            AW.RibbonTab tab=null;
            try
            {
                tab=Find(RibbonCaptionPolicy.FullName);
                if(tab==null)return "Не удалось однозначно определить вкладку «ВКиПТ Утилиты». Заголовок не изменён.";
                // Full-title recovery is always allowed for the exact owned tab,
                // even if its compact title no longer resolves in the native API.
                if(!compact&&tab.Title==RibbonCaptionPolicy.Drop)
                    return RestoreFull(tab,controlled,ui)?"":"Не подтверждено восстановление вкладки. Перезапустите Revit.";
                var first=Signature(controlled.GetRibbonPanels(RibbonCaptionPolicy.FullName));
                var second=Signature(ui.GetRibbonPanels(RibbonCaptionPolicy.FullName));
                if(!OwnPanelSet(first)||!OwnPanelSet(second)||!RibbonCaptionPolicy.SamePanelSignature(first,second))
                {
                    if(tab.Title==RibbonCaptionPolicy.Drop)return RestoreFull(tab,controlled,ui)?"Совместимость компактного заголовка не подтверждена; восстановлено полное название.":"Не подтверждено восстановление вкладки. Перезапустите Revit.";
                    return "Не подтверждён состав команд вкладки. Заголовок не изменён.";
                }
                bool Valid()=>OwnIdentity(tab)&&Tabs().Any(t=>ReferenceEquals(t,tab))&&
                    RibbonCaptionPolicy.SamePanelSignature(first,Signature(controlled.GetRibbonPanels(RibbonCaptionPolicy.FullName)))&&
                    RibbonCaptionPolicy.SamePanelSignature(second,Signature(ui.GetRibbonPanels(RibbonCaptionPolicy.FullName)));
                string status=RibbonCaptionPolicy.Apply(compact,()=>tab.Title,value=>tab.Title=value,Valid);
                if(status.Length==0)
                {
                    // Native description remains the searchable full name for
                    // a previously empty tooltip; unchanged in normal mode.
                    try
                    {
                        if(compact&&!descriptionChanged&&string.IsNullOrEmpty(tab.Description))
                        {tab.Description=RibbonCaptionPolicy.FullName;descriptionChanged=true;}
                        else if(!compact&&descriptionChanged){tab.Description=originalDescription;descriptionChanged=false;}
                    }
                    catch{ /* title and exact native API identity remain verified */ }
                }
                return status;
            }
            catch(Exception ex)
            {
                try{if(tab!=null&&tab.Title==RibbonCaptionPolicy.Drop)return RestoreFull(tab,controlled,ui)?"Компактный заголовок недоступен; восстановлено полное название. "+ex.Message:"Не подтверждено восстановление вкладки. Перезапустите Revit.";}
                catch(Exception recovery){return "Не подтверждено восстановление вкладки. Перезапустите Revit. "+recovery.Message;}
                return "Компактный заголовок недоступен: "+ex.Message;
            }
        }
        internal static void RestoreOnShutdown()
        {
            try
            {
                var tab=Find(RibbonCaptionPolicy.FullName);
                if(tab!=null&&OwnIdentity(tab)&&tab.Title==RibbonCaptionPolicy.Drop)tab.Title=RibbonCaptionPolicy.FullName;
                if(tab!=null&&descriptionChanged)tab.Description=originalDescription;
            }
            catch{}
            finally{owned=null;nativeId=nativeName=originalDescription=null;descriptionChanged=false;}
        }
    }
}
