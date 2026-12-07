using System;
using System.Collections.Generic;
using System.Linq;

namespace VKiPT.Utilities
{
    // Shared with the standalone smoke test. Preserve the legacy list ordering.
    internal static class TaskListQuery
    {
        internal static bool Mine(TaskItem t,bool shared,string user)=>
            !shared||string.Equals(t.Assignee,user,StringComparison.OrdinalIgnoreCase)||
            (string.IsNullOrEmpty(t.Assignee)&&string.Equals(t.Author,user,StringComparison.OrdinalIgnoreCase));
        internal static IEnumerable<TaskItem> Filter(IEnumerable<TaskItem> tasks,bool shared,string user,int index,string search,DateTime today)
        {
            IEnumerable<TaskItem> q=tasks;
            switch(index)
            {
                case 0:q=q.Where(t=>!t.Done&&Mine(t,shared,user));break;
                case 1:q=q.Where(t=>!t.Done&&Mine(t,shared,user)&&t.DueDate.HasValue&&t.DueDate.Value.Date<=today);break;
                case 2:q=q.Where(t=>!t.Done&&Mine(t,shared,user)&&t.DueDate.HasValue&&t.DueDate.Value.Date<=today.AddDays(7));break;
                case 3:q=q.Where(t=>t.Overdue&&Mine(t,shared,user));break;
                case 4:q=q.Where(t=>!t.Done);break;
                case 5:q=q.Where(t=>t.Done);break;
            }
            string s=(search??"").Trim();
            if(s.Length>0)q=q.Where(t=>(t.Title+" "+t.Notes+" "+t.Tags+" "+t.Link?.ViewName+" "+t.Assignee).IndexOf(s,StringComparison.CurrentCultureIgnoreCase)>=0);
            return q.OrderBy(t=>t.Done).ThenBy(t=>t.DueAt??DateTime.MaxValue).ThenByDescending(t=>t.Priority).ThenBy(t=>t.Title,StringComparer.CurrentCultureIgnoreCase);
        }
    }
}
