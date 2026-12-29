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
        internal static void PublishFlat(string stage,string destination)=>PublishFlat(stage,destination,File.Move);

        // The move is injectable only for deterministic tests of interrupted publication.
        internal static void PublishFlat(string stage,string destination,Action<string,string> move)
        {
            stage=Path.GetFullPath(stage);destination=Path.GetFullPath(destination);
            if(string.Equals(stage,destination,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Промежуточная папка совпадает с папкой назначения.");
            if(Directory.EnumerateDirectories(stage).Any())
                throw new InvalidOperationException("Revit создал вложенные зависимости; перенос без проверки ссылок невозможен.");
            var files=Directory.GetFiles(stage).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ToList();
            if(files.Count==0||!files.Any(f=>string.Equals(Path.GetExtension(f),".dwg",StringComparison.OrdinalIgnoreCase))||
                files.Any(f=>string.Equals(Path.GetExtension(f),".dwg",StringComparison.OrdinalIgnoreCase)&&new FileInfo(f).Length==0))
                throw new InvalidOperationException("Не подтверждён непустой комплект DWG и его внешних ссылок.");
            var existing=new HashSet<string>(Directory.EnumerateFileSystemEntries(destination).Select(Path.GetFileName),StringComparer.OrdinalIgnoreCase);
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var metadata=new Dictionary<string,(long length,DateTime modified)>(StringComparer.Ordinal);
            foreach(string file in files)
            {
                string name=Path.GetFileName(file);
                if(!names.Add(name)||existing.Contains(name))
                    throw new IOException("Файл с таким именем уже существует: "+name+". Существующий файл не изменён");
                var info=new FileInfo(file);metadata[file]=(info.Length,info.LastWriteTimeUtc);
            }
            var moved=new List<string>();
            try
            {
                foreach(string file in files)
                {
                    string target=Path.Combine(destination,Path.GetFileName(file));
                    // A case-insensitive collision that appears after preflight is
                    // still an error, even on a case-sensitive server/share.
                    if(Directory.EnumerateFileSystemEntries(destination).Any(p=>string.Equals(Path.GetFileName(p),Path.GetFileName(target),StringComparison.OrdinalIgnoreCase)))
                        throw new IOException("Во время переноса имя занято: "+Path.GetFileName(target));
                    move(file,target);
                    moved.Add(file);
                }
            }
            catch(Exception ex)
            {
                // Recover files moved by this invocation; never overwrite. If a
                // competing process changed a destination, leave it and report
                // the exact location rather than claiming the bundle was restored.
                var failed=new List<string>();
                // A failed network move can have uncertain completion; inspect
                // both paths and recover only when the staged member is missing.
                foreach(var file in files.Where(f=>!File.Exists(f)&&!moved.Contains(f)))
                {
                    string target=Path.Combine(destination,Path.GetFileName(file));
                    if(File.Exists(target))moved.Add(file);else failed.Add(file+" (местоположение не подтверждено)");
                }
                foreach(string file in moved.AsEnumerable().Reverse())
                {
                    string target=Path.Combine(destination,Path.GetFileName(file));
                    try
                    {
                        var info=new FileInfo(target);var stamp=metadata[file];
                        if(!info.Exists||info.Length!=stamp.length||info.LastWriteTimeUtc!=stamp.modified||File.Exists(file))
                        {failed.Add(target);continue;}
                        move(target,file);
                    }
                    catch{failed.Add(target);}
                }
                string state=failed.Count==0?"Перенесённые файлы возвращены в промежуточную папку.":
                    "Не удалось подтвердить возврат следующих файлов; не удаляйте их без проверки: "+string.Join("; ",failed);
                throw new IOException("Комплект DWG не опубликован. "+state+" Промежуточная папка: "+stage+". "+ex.Message,ex);
            }
        }
    }
}
