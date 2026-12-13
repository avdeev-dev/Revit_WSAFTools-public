using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace VKiPT.Utilities
{
    // Local, project-scoped presets. No ElementId persistence or model writes.
    internal sealed class LinkVisibilityPreset
    {
        internal string Scope, Name;
        internal bool Profile;
        internal Dictionary<string,bool> States = new Dictionary<string,bool>(StringComparer.Ordinal);
    }
    internal static class LinkVisibilityPresets
    {
        const int Limit=128, MaxMembers=2048;
        static bool TextOk(string s,int limit)=>!string.IsNullOrWhiteSpace(s)&&s.Length<=limit&&!s.Any(char.IsControl);
        static bool Valid(LinkVisibilityPreset p)=>p!=null&&TextOk(p.Scope,256)&&TextOk(p.Name,80)&&
            p.States!=null&&p.States.Count>0&&p.States.Count<=MaxMembers&&p.States.Keys.All(x=>TextOk(x,128));
        static string Enc(string s)=>Convert.ToBase64String(Encoding.UTF8.GetBytes(s));
        static string Dec(string s)=>Encoding.UTF8.GetString(Convert.FromBase64String(s));
        internal static List<LinkVisibilityPreset> Parse(string text)
        {
            var result=new List<LinkVisibilityPreset>();
            if(string.IsNullOrEmpty(text)||text.Length>4000000)return result;
            var lines=text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
            if(lines.Length==0||lines[0]!="v1")return result;
            foreach(var line in lines.Skip(1).Take(Limit))
            {
                try
                {
                    var parts=line.Split('|');
                    if(parts.Length!=4||(parts[0]!="G"&&parts[0]!="P"))continue;
                    var p=new LinkVisibilityPreset{Profile=parts[0]=="P",Scope=Dec(parts[1]),Name=Dec(parts[2])};
                    foreach(var item in parts[3].Split(','))
                    {
                        var member=item.Split(':');
                        if(member.Length!=2||(member[1]!="0"&&member[1]!="1"))throw new FormatException();
                        p.States.Add(Dec(member[0]),member[1]=="1");
                        if(p.States.Count>MaxMembers)throw new FormatException();
                    }
                    if(Valid(p)&&!result.Any(x=>Same(x,p)))result.Add(p);
                }
                catch(FormatException){}
                catch(ArgumentException){}
            }
            return result;
        }
        static bool Same(LinkVisibilityPreset a,LinkVisibilityPreset b)=>a.Profile==b.Profile&&
            string.Equals(a.Scope,b.Scope,StringComparison.Ordinal)&&string.Equals(a.Name,b.Name,StringComparison.OrdinalIgnoreCase);
        internal static bool TrySave(List<LinkVisibilityPreset> all,LinkVisibilityPreset p)
        {
            if(!Valid(p))return false;
            int index=all.FindIndex(x=>Same(x,p));
            if(index>=0)all[index]=p;
            else if(all.Count<Limit)all.Add(p);
            else return false;
            return true;
        }
        internal static string Store(IEnumerable<LinkVisibilityPreset> all)=>
            "v1\n"+string.Join("\n",all.Where(Valid).Take(Limit).Select(p=>
                (p.Profile?"P":"G")+"|"+Enc(p.Scope)+"|"+Enc(p.Name)+"|"+
                string.Join(",",p.States.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>Enc(x.Key)+":"+(x.Value?"1":"0")))));
        internal static bool ExactMembers(LinkVisibilityPreset p,IEnumerable<string> current)=>
            p!=null&&p.States.Keys.All(new HashSet<string>(current,StringComparer.Ordinal).Contains);
    }
}
