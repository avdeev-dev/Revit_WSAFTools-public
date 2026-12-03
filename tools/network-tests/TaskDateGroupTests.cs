using System;
using System.Linq;
using VKiPT.Utilities;
internal static class TaskDateGroupTests
{
    internal static void Run(Action<bool,string> check)
    {
        var day=new DateTime(2026,12,1);
        var tasks=new[]{(id:1,due:(DateTime?)day.AddHours(8)),(id:2,due:(DateTime?)day.AddDays(-1)),
            (id:3,due:(DateTime?)null),(id:4,due:(DateTime?)day.AddHours(16)),(id:5,due:(DateTime?)day.AddDays(1))};
        var groups=TaskDateGroups.Group(tasks,x=>x.due);
        check(groups.Count==4&&groups[0].Key==day.AddDays(-1)&&groups[1].Key==day&&groups[2].Key==day.AddDays(1)&&groups[3].Key==null,"task calendar grouping order");
        check(groups[1].Select(x=>x.id).SequenceEqual(new[]{1,4}),"task stable within day");
        check(TaskDateGroups.Caption(day,day).StartsWith("Сегодня")&&TaskDateGroups.Caption(day.AddDays(1),day).StartsWith("Завтра"),"task date labels");
        check(TaskDateGroups.Caption(null,day)=="Без срока","task no deadline label");
        check(TaskDateGroups.Group(tasks.Where(x=>false),x=>x.due).Count==0,"task empty filter");
    }
}
