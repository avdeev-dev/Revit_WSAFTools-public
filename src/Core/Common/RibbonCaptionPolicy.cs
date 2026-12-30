using System;
using System.Collections.Generic;
using System.Linq;

namespace VKiPT.Utilities
{
    // The full canonical name remains the Revit registration/API key. This
    // is an opt-in presentation glyph only, not a second ribbon tab.
    internal static class RibbonCaptionPolicy
    {
        internal const string FullName="ВКиПТ Утилиты";
        internal const string Drop="\U0001F4A7";
        internal const string ApplySlot="VKiPT.Ribbon.CaptionApply";
        internal static bool KnownTitle(string title)=>title==FullName||title==Drop;
        internal static bool SamePanelSignature(IEnumerable<string> first,IEnumerable<string> second)
        {
            var a=first?.OrderBy(x=>x,StringComparer.Ordinal).ToArray();var b=second?.OrderBy(x=>x,StringComparer.Ordinal).ToArray();
            return a!=null&&b!=null&&a.Length>0&&a.Length==a.Distinct(StringComparer.Ordinal).Count()&&
                b.Length==b.Distinct(StringComparer.Ordinal).Count()&&a.SequenceEqual(b,StringComparer.Ordinal);
        }
        // Transaction-like caption switch: prove the canonical lookup both
        // before and after; on any failure restore precisely the prior title.
        internal static string Apply(bool compact,Func<string> read,Action<string> write,Func<bool> identityAndLookup)
        {
            string previous=null;bool changed=false;
            try
            {
                previous=read();
                if(!KnownTitle(previous)||!identityAndLookup())return "Исходная вкладка или её команды не подтверждены. Заголовок не изменён.";
                string target=compact?Drop:FullName;
                if(previous==target)return "";
                // A setter may throw after changing the value.
                changed=true;write(target);
                if(read()!=target||!identityAndLookup())throw new InvalidOperationException("Revit не сохранил доступ к вкладке по исходному имени.");
                return "";
            }
            catch(Exception ex)
            {
                if(changed&&KnownTitle(previous))
                {
                    try{write(previous);if(read()!=previous||!identityAndLookup())return "Не удалось подтвердить восстановление заголовка. Перезапустите Revit. "+ex.Message;}
                    catch(Exception recovery){return "Не удалось восстановить заголовок. Перезапустите Revit. "+recovery.Message;}
                }
                return "Компактный заголовок не применён; прежний заголовок сохранён. "+ex.Message;
            }
        }
    }
}
