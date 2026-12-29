using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace VKiPT.Utilities
{
    // Detached file-only helper. Preserve the Loader's existing filenames and
    // formats, use same-directory atomic replacement and reject stale dialogs.
    internal sealed class SettingsSnapshot
    {
        internal readonly string Path;
        internal readonly string LegacyPath;
        internal readonly byte[] Original, Legacy;
        internal SettingsSnapshot(string path, string legacyPath = null)
        {
            Path = System.IO.Path.GetFullPath(path);
            LegacyPath = legacyPath == null ? null : System.IO.Path.GetFullPath(legacyPath);
            Original = ReadOptional(Path);
            Legacy = Original == null && LegacyPath != null ? ReadOptional(LegacyPath) : null;
        }
        internal string[] Lines()
        {
            var bytes = Original ?? Legacy;
            if (bytes == null) return Array.Empty<string>();
            using(var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, true))
            {
                var lines = new List<string>();
                string line;
                while((line = reader.ReadLine()) != null) lines.Add(line);
                return lines.ToArray();
            }
        }
        internal bool IsCurrent() => Same(Original, ReadOptional(Path)) &&
            (Original != null || LegacyPath == null || Same(Legacy, ReadOptional(LegacyPath)));
        internal static byte[] ReadOptional(string path)
        {
            try { return File.ReadAllBytes(path); }
            catch(FileNotFoundException) { return null; }
            catch(DirectoryNotFoundException) { return null; }
        }
        internal static bool Same(byte[] a, byte[] b) =>
            a == null ? b == null : b != null && a.SequenceEqual(b);
    }

    internal sealed class SettingsWrite
    {
        internal readonly SettingsSnapshot Snapshot;
        internal readonly byte[] Bytes;
        internal SettingsWrite(SettingsSnapshot snapshot, IEnumerable<string> lines)
        {
            Snapshot = snapshot;
            var text = string.Join("\r\n", lines);
            if(text.Length != 0) text += "\r\n";
            Bytes = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(text)).ToArray();
        }
    }

    internal static class LocalSettingsFiles
    {
        private sealed class Stage
        {
            internal SettingsWrite Write;
            internal string Temp, Backup;
            internal bool Committed, PreserveBackup;
        }

        // All WFAS settings windows using this helper serialize their writes.
        // Old Loader reads individual files, not a transactional manifest; a
        // process termination between replacements is not globally atomic.
        internal static void Save(IEnumerable<SettingsWrite> writes, Action<int> beforeCommit = null, IEnumerable<SettingsSnapshot> readChecks = null)
        {
            var list = writes.ToList();
            var guards=(readChecks??Enumerable.Empty<SettingsSnapshot>()).ToList();
            if(list.Select(w=>w.Snapshot.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=list.Count)
                throw new InvalidOperationException("Повторяющийся файл настроек.");
            if(guards.Any(g=>list.Any(w=>string.Equals(g.Path,w.Snapshot.Path,StringComparison.OrdinalIgnoreCase))))
                throw new InvalidOperationException("Файл одновременно указан для записи и контрольного чтения.");
            if(list.Count==0)return;
            // Ribbon settings use the canonical directory, QAT its independent
            // legacy directory. Hold a same-directory lock for this batch.
            var folder=System.IO.Path.GetDirectoryName(list[0].Snapshot.Path);
            if(list.Select(w=>w.Snapshot).Concat(guards).Any(w=>!string.Equals(System.IO.Path.GetDirectoryName(w.Path),folder,StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Файлы одного набора должны находиться в одном каталоге.");
            Directory.CreateDirectory(folder);
            var lockPath=System.IO.Path.Combine(folder,".wfas-settings-write.lock");
            FileStream gate=null;
            for(int attempt=0;attempt<25;attempt++)
            {
                try {gate=new FileStream(lockPath,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);break;}
                catch(IOException) when(attempt<24){Thread.Sleep(40);}
            }
            if(gate==null)throw new IOException("Настройки сохраняются в другом окне. Повторите попытку.");
            using(gate)SaveLocked(list,beforeCommit,guards);
        }

        private static void SaveLocked(List<SettingsWrite> writes, Action<int> beforeCommit,List<SettingsSnapshot> guards)
        {
            var stages = new List<Stage>();
            void VerifyGuards()
            {
                if(guards.Any(g=>!g.IsCurrent()))throw new IOException("Связанные настройки изменились после открытия окна. Откройте настройки заново.");
            }
            try
            {
                VerifyGuards();
                foreach(var w in writes)
                {
                    if(!w.Snapshot.IsCurrent())throw new IOException("Настройки изменились после открытия окна. Откройте настройки заново.");
                    if(SettingsSnapshot.Same(w.Snapshot.Original,w.Bytes))continue;
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(w.Snapshot.Path));
                    var s = new Stage{Write=w, Temp=w.Snapshot.Path+"."+Guid.NewGuid().ToString("N")+".tmp",
                        Backup=w.Snapshot.Path+"."+Guid.NewGuid().ToString("N")+".rollback"};
                    stages.Add(s);
                    using(var stream=new FileStream(s.Temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    {stream.Write(w.Bytes,0,w.Bytes.Length);stream.Flush(true);}
                }
                VerifyGuards();
                foreach(var w in writes)if(!w.Snapshot.IsCurrent())throw new IOException("Настройки изменились после открытия окна.");
                for(int i=0;i<stages.Count;i++)
                {
                    var s=stages[i];var w=s.Write;
                    beforeCommit?.Invoke(i);
                    VerifyGuards();
                    if(!w.Snapshot.IsCurrent())throw new IOException("Настройки были изменены другой программой.");
                    if(w.Snapshot.Original!=null)File.Replace(s.Temp,w.Snapshot.Path,s.Backup);
                    else File.Move(s.Temp,w.Snapshot.Path);
                    s.Committed=true;
                    if(w.Snapshot.Original!=null&&!SettingsSnapshot.Same(w.Snapshot.Original,SettingsSnapshot.ReadOptional(s.Backup)))
                        throw new IOException("Во время записи обнаружено изменение настроек другой программой.");
                    if(!SettingsSnapshot.Same(w.Bytes,SettingsSnapshot.ReadOptional(w.Snapshot.Path)))
                        throw new IOException("Не удалось подтвердить сохранение "+System.IO.Path.GetFileName(w.Snapshot.Path)+".");
                }
                VerifyGuards();
            }
            catch(Exception original)
            {
                var uncertain = new List<string>();
                foreach(var s in stages.AsEnumerable().Reverse())
                {
                    var w=s.Write;
                    try
                    {
                        // Do not overwrite another writer's changes during recovery.
                        if(!s.Committed)
                        {
                            if(!w.Snapshot.IsCurrent()) { s.PreserveBackup=true; if(File.Exists(s.Backup))uncertain.Add(s.Backup); }
                            continue;
                        }
                        if(!SettingsSnapshot.Same(w.Bytes,SettingsSnapshot.ReadOptional(w.Snapshot.Path)))
                            throw new IOException("Текущая версия отличается.");
                        if(w.Snapshot.Original==null)File.Delete(w.Snapshot.Path);
                        else
                        {
                            // If an older process raced the final check, preserve the
                            // actual overwritten bytes, not the stale dialog snapshot.
                            var overwritten=SettingsSnapshot.ReadOptional(s.Backup);
                            if(overwritten==null)throw new IOException("Не подтверждена резервная копия.");
                            // Keep the original backup until the restoration has
                            // been read back. If another write races recovery, the
                            // user still has the exact bytes that were replaced.
                            using(var restore=new FileStream(s.Temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                            {restore.Write(overwritten,0,overwritten.Length);restore.Flush(true);}
                            File.Replace(s.Temp,w.Snapshot.Path,null);
                            if(!SettingsSnapshot.Same(overwritten,SettingsSnapshot.ReadOptional(w.Snapshot.Path)))
                                throw new IOException("Откат не подтверждён.");
                        }
                        if(w.Snapshot.Original==null&&SettingsSnapshot.ReadOptional(w.Snapshot.Path)!=null)
                            throw new IOException("Откат не подтверждён.");
                    }
                    catch
                    {
                        s.PreserveBackup=true;
                        uncertain.Add(File.Exists(s.Backup)?s.Backup:w.Snapshot.Path);
                    }
                }
                if(uncertain.Count>0)throw new IOException("Сохранение прервано; откат не подтверждён для: "+string.Join("; ",uncertain),original);
                throw;
            }
            finally
            {
                foreach(var s in stages)
                {
                    TryRemove(s.Temp);
                    if(!s.PreserveBackup)TryRemove(s.Backup);
                }
            }
        }
        private static void TryRemove(string path)
        {try { if(File.Exists(path))File.Delete(path); } catch { }}
    }
}
