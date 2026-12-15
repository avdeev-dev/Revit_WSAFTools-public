using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VKiPT.Utilities
{
    // Preserve the whole DWG/xref bundle and exact filenames. Never overwrite
    // any pre-existing file, even if a competing process creates it after preflight.
    internal static class DwgOutputFiles
    {
        internal static void PublishFlat(string stage,string destination)
        {
            stage=Path.GetFullPath(stage);destination=Path.GetFullPath(destination);
            if(string.Equals(stage,destination,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Промежуточная папка совпадает с папкой назначения.");
            if(Directory.EnumerateDirectories(stage).Any())
                throw new InvalidOperationException("Revit создал вложенные зависимости; перенос без проверки ссылок невозможен.");
            var files=Directory.GetFiles(stage).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ToList();
            var existing=new HashSet<string>(Directory.EnumerateFileSystemEntries(destination).Select(Path.GetFileName),StringComparer.OrdinalIgnoreCase);
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(string file in files)
            {
                string name=Path.GetFileName(file);
                if(!names.Add(name)||existing.Contains(name))
                    throw new IOException("Файл с таким именем уже существует: "+name+". Существующий файл не изменён");
            }
            var moved=new List<string>();
            try
            {
                foreach(string file in files)
                {
                    File.Move(file,Path.Combine(destination,Path.GetFileName(file)));
                    moved.Add(file);
                }
            }
            catch
            {
                // Recover files moved by this invocation; never overwrite.
                foreach(string file in moved.AsEnumerable().Reverse())
                    try{File.Move(Path.Combine(destination,Path.GetFileName(file)),file);}catch{}
                throw;
            }
        }
    }
}
