using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace VKiPT.Utilities
{
    internal static class TaskDateGroups
    {
        internal static List<IGrouping<DateTime?,T>> Group<T>(IEnumerable<T> items,Func<T,DateTime?> due)
            =>items.GroupBy(item=>due(item)?.Date).OrderBy(g=>!g.Key.HasValue).ThenBy(g=>g.Key).ToList();

        internal static string Caption(DateTime? date,DateTime today)
        {
            if(!date.HasValue)return "Без срока";
            var day=date.Value.Date;
            var culture=CultureInfo.GetCultureInfo("ru-RU");
            string label=day.ToString("dd.MM.yyyy",culture);
            if(day==today.Date)return "Сегодня, "+label;
            if((day-today.Date).Days==1)return "Завтра, "+label;
            return label+" · "+day.ToString("ddd",culture);
        }
    }
}
