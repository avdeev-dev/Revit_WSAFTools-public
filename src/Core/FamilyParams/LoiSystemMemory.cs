using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace VKiPT.Utilities
{
    internal sealed class LoiSystemChoice
    {
        public long Id{get;set;}
        public string Family{get;set;}
        public string Type{get;set;}
        public string Source{get;set;}
        public string[] Options{get;set;}
        public string Selected{get;set;}
        internal string Key;
    }
    internal sealed class LoiChoiceStore
    {
        private static string PathName=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"VKiPT_Utilities","loi-system-choices.tsv");
        private readonly Dictionary<string,(string source,string value)> values=new Dictionary<string,(string,string)>(StringComparer.Ordinal);
        internal LoiChoiceStore()
        {
            try
            {
                if(!File.Exists(PathName))return;
                foreach(var line in File.ReadLines(PathName))
                {
                    if(values.Count>=100000)break;
                    var p=line.Split('\t');
                    if(p.Length!=3)continue;
                    try{values[Decode(p[0])]=(Decode(p[1]),Decode(p[2]));}catch(FormatException){}
                }
            }
            catch(Exception ex){CrashLog.Write(ex,"LOI: чтение выбора системы");}
        }
        private static string Encode(string s)=>Convert.ToBase64String(Encoding.UTF8.GetBytes(s??""));
        private static string Decode(string s)=>Encoding.UTF8.GetString(Convert.FromBase64String(s));
        internal string Find(LoiSystemChoice row)
        {
            if(values.TryGetValue(row.Key,out var old)&&LoiRules.Remembered(row.Source,old.source,old.value,row.Options))return old.value;
            return null;
        }
        internal void SaveChoices(IEnumerable<LoiSystemChoice> rows,bool remember)
        {
            foreach(var row in rows)
            {
                values.Remove(row.Key);
                if(remember&&!string.IsNullOrEmpty(row.Selected))values[row.Key]=(row.Source,row.Selected);
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PathName));
                string temp=PathName+"."+Guid.NewGuid().ToString("N")+".tmp";
                try
                {
                    File.WriteAllLines(temp,values.Take(100000).Select(x=>Encode(x.Key)+"\t"+Encode(x.Value.source)+"\t"+Encode(x.Value.value)),new UTF8Encoding(false));
                    if(File.Exists(PathName))File.Replace(temp,PathName,null);else File.Move(temp,PathName);
                }
                finally{if(File.Exists(temp))File.Delete(temp);}
            }
            catch(Exception ex){CrashLog.Write(ex,"LOI: сохранение выбора системы");}
        }
    }
}
