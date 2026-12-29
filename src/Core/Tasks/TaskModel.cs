using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;

namespace VKiPT.Utilities
{
    [DataContract]
    public class SubTask
    {
        [DataMember] public string Text = "";
        [DataMember] public bool Done;
    }

    /// <summary>Привязка задачи к виду/листу (и элементам) модели — хранится только в файле задач.</summary>
    [DataContract]
    public class TaskLink
    {
        [DataMember] public string ViewUid = "";
        [DataMember] public string ViewName = "";
        [DataMember] public bool IsSheet;
        [DataMember] public string DocTitle = "";
        [DataMember] public string DocPath = "";
        [DataMember] public List<string> ElementUids = new List<string>();
    }

    [DataContract]
    public class TaskItem
    {
        [DataMember] public string Id = Guid.NewGuid().ToString("N");
        [DataMember] public string Title = "";
        [DataMember] public string Notes = "";
        [DataMember] public string Due = "";          // yyyy-MM-dd; пусто — без срока
        [DataMember] public string DueTime = "";      // HH:mm; пусто — в течение дня
        [DataMember] public List<int> Reminders = new List<int>();   // 0 — утром в день срока (9:00); иначе — минут до срока
        [DataMember] public int Priority;            // 0 нет, 1 низкий, 2 средний, 3 высокий
        [DataMember] public bool Done;
        [DataMember] public string DoneAt = "";
        [DataMember] public string Tags = "";
        [DataMember] public string Assignee = "";
        [DataMember] public string Author = "";
        [DataMember] public string Created = "";
        [DataMember] public string Modified = "";     // ISO, по нему разрешаются одновременные правки
        [DataMember] public bool Deleted;
        [DataMember] public List<SubTask> Subtasks = new List<SubTask>();
        [DataMember] public TaskLink Link;

        public DateTime? DueDate =>
            DateTime.TryParseExact(Due ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : (DateTime?)null;
        public TimeSpan? DueTimeOfDay =>
            TimeSpan.TryParseExact(DueTime ?? "", @"hh\:mm", CultureInfo.InvariantCulture, out var t) ? t : (TimeSpan?)null;
        /// <summary>Момент срока: дата + час; без часа — конец дня.</summary>
        public DateTime? DueAt => DueDate.HasValue ? DueDate.Value.Date + (DueTimeOfDay ?? new TimeSpan(23, 59, 0)) : (DateTime?)null;
        public bool Overdue => !Done && DueAt.HasValue && DueAt.Value < DateTime.Now;

        public string DueText()
        {
            if (!DueDate.HasValue) return "";
            var d = DueDate.Value.Date;
            string day = d == DateTime.Today ? "сегодня" : d == DateTime.Today.AddDays(1) ? "завтра" :
                         d == DateTime.Today.AddDays(-1) ? "вчера" : d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
            return DueTimeOfDay.HasValue ? $"{day} {DueTime}" : day;
        }

        /// <summary>Сериализатор не вызывает конструктор — у задач из старых файлов новые поля пустые (null).</summary>
        [OnDeserialized]
        void FixNulls(StreamingContext ctx)
        {
            Title = Title ?? ""; Notes = Notes ?? ""; Due = Due ?? ""; DueTime = DueTime ?? ""; Tags = Tags ?? "";
            Assignee = Assignee ?? ""; Author = Author ?? ""; Created = Created ?? ""; Modified = Modified ?? ""; DoneAt = DoneAt ?? "";
            Reminders = Reminders ?? new List<int>();
            Subtasks = Subtasks ?? new List<SubTask>();
            if (Link != null && Link.ElementUids == null) Link.ElementUids = new List<string>();
        }

        public TaskItem Clone()
        {
            var c = (TaskItem)MemberwiseClone();
            c.Reminders = Reminders?.ToList() ?? new List<int>();
            c.Subtasks = Subtasks?.Select(x => new SubTask { Text = x.Text, Done = x.Done }).ToList() ?? new List<SubTask>();
            c.Link = Link == null ? null : new TaskLink
            {
                ViewUid = Link.ViewUid, ViewName = Link.ViewName, IsSheet = Link.IsSheet, DocTitle = Link.DocTitle,
                DocPath = Link.DocPath, ElementUids = Link.ElementUids?.ToList() ?? new List<string>()
            };
            return c;
        }

        public static string Now() => DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Файлы задач (JSON): личные — в профиле пользователя, общие — в папке бюро, по файлу на проект.
    /// Модель Revit не используется. Запись — с блокировкой файла и слиянием по задачам:
    /// записывается только изменённая задача, более новая правка (по времени) побеждает.
    /// </summary>
    public static class TaskStore
    {
        public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities");
        public static string PersonalPath => Path.Combine(Dir, "tasks_personal.json");

        public static string SharedPath(string folder, string project)
        {
            string name = project ?? "Проект";
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return Path.Combine(folder, name.Trim() + ".tasks.json");
        }

        static readonly DataContractJsonSerializer Ser = new DataContractJsonSerializer(typeof(List<TaskItem>));

        static List<TaskItem> Read(Stream s)
        {
            if (s.Length == 0) return new List<TaskItem>();
            s.Position = 0;
            try { return (List<TaskItem>)Ser.ReadObject(s) ?? new List<TaskItem>(); }
            catch { return new List<TaskItem>(); }
        }

        public static List<TaskItem> Load(string path)
        {
            try
            {
                if (!File.Exists(path)) return new List<TaskItem>();
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    return Read(fs).Where(t => !t.Deleted).ToList();
            }
            catch { return new List<TaskItem>(); }
        }

        // Quick actions must not recreate removed tasks or overwrite concurrent edits.
        // Acquire the same exclusive file lock as Save; reject malformed storage.
        internal static TaskItem EditExisting(string path,string id,string expectedModified,bool shared,string user,
            bool complete,DateTime today)
        {
            FileStream fs=null;
            for(int attempt=0;;attempt++)
            {
                try{fs=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None);break;}
                catch(FileNotFoundException){throw;}
                catch(DirectoryNotFoundException){throw;}
                catch(IOException) when(attempt<25){Thread.Sleep(120);}
            }
            using(fs)
            {
                var serializer=new DataContractJsonSerializer(typeof(List<TaskItem>));
                using(var original=new MemoryStream())
                {
                    fs.CopyTo(original);original.Position=0;
                    var all=(List<TaskItem>)serializer.ReadObject(original);
                    if(all==null)throw new InvalidDataException("Файл задач недоступен или повреждён.");
                    var task=all.SingleOrDefault(t=>t.Id==id);
                    if(task==null||task.Deleted||task.Done)throw new InvalidOperationException("Задача уже закрыта или удалена.");
                    if(!string.Equals(task.Modified??"",expectedModified??"",StringComparison.Ordinal))
                        throw new InvalidOperationException("Задача была изменена. Повторите действие после обновления списка.");
                    if(shared&&!string.Equals(task.Assignee,user,StringComparison.OrdinalIgnoreCase)&&
                        !(string.IsNullOrEmpty(task.Assignee)&&string.Equals(task.Author,user,StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidOperationException("Задача больше не назначена вам.");
                    if(complete){task.Done=true;task.DoneAt=TaskItem.Now();}
                    else
                    {
                        var date=task.DueDate?.Date??today.Date;
                        task.Due=(date>today.Date?date:today.Date).AddDays(1).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
                    }
                    var nextModified=TaskItem.Now();
                    if(string.CompareOrdinal(nextModified,task.Modified)<=0&&
                        DateTime.TryParseExact(task.Modified,"yyyy-MM-ddTHH:mm:ss.fff",CultureInfo.InvariantCulture,DateTimeStyles.None,out var prior))
                        nextModified=prior.AddMilliseconds(1).ToString("yyyy-MM-ddTHH:mm:ss.fff",CultureInfo.InvariantCulture);
                    task.Modified=nextModified;
                    using(var output=new MemoryStream())
                    {
                        serializer.WriteObject(output,all);
                        output.Position=0;
                        try{fs.Position=0;output.CopyTo(fs);fs.SetLength(fs.Position);fs.Flush();}
                        catch
                        {
                            try{original.Position=0;fs.Position=0;original.CopyTo(fs);fs.SetLength(fs.Position);fs.Flush();}
                            catch{/* Original recovery is best effort; propagate the write failure. */}
                            throw;
                        }
                    }
                    return task;
                }
            }
        }

        /// <summary>Записать изменённые задачи (с блокировкой и слиянием). Возвращает актуальный список.</summary>
        public static List<TaskItem> Save(string path, IEnumerable<TaskItem> changed)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    using (var fs = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                    {
                        var all = Read(fs).ToDictionary(t => t.Id);
                        foreach (var c in changed)
                            if (!all.TryGetValue(c.Id, out var old) || string.CompareOrdinal(c.Modified, old.Modified) >= 0)
                                all[c.Id] = c;
                        // удалённые храним 30 дней (чтобы удаление не «воскресало» у других), потом — чистим
                        string cut = DateTime.Now.AddDays(-30).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                        var list = all.Values.Where(t => !t.Deleted || string.CompareOrdinal(t.Modified, cut) > 0).ToList();
                        fs.SetLength(0);
                        fs.Position = 0;
                        using (var ms = new MemoryStream())
                        {
                            Ser.WriteObject(ms, list);
                            ms.Position = 0;
                            ms.CopyTo(fs);
                        }
                        return list.Where(t => !t.Deleted).ToList();
                    }
                }
                catch (IOException) when (attempt < 25) { Thread.Sleep(120); }   // файл занят другим пользователем
            }
        }
    }

    /// <summary>
    /// Журнал показанных и отложенных напоминаний — у каждого пользователя свой (локальный файл),
    /// чтобы показ напоминания не менял общий файл задач. Ключ включает срок: при переносе срока
    /// напоминания срабатывают заново.
    /// </summary>
    public static class ReminderLog
    {
        static string FilePath => Path.Combine(TaskStore.Dir, "tasks_reminded.txt");
        static readonly object Lock = new object();

        public static string Key(TaskItem t, int code) => $"{t.Id}|{code}|{t.Due}{t.DueTime}";

        static Dictionary<string, DateTime> Read()
        {
            var d = new Dictionary<string, DateTime>();
            try
            {
                if (!File.Exists(FilePath)) return d;
                foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    int i = line.LastIndexOf('\t');
                    if (i <= 0) continue;
                    // значение — «показано» (MinValue) или «отложено до»
                    d[line.Substring(0, i)] = DateTime.TryParse(line.Substring(i + 1), CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? dt : DateTime.MinValue;
                }
            }
            catch { }
            return d;
        }

        static void Write(Dictionary<string, DateTime> d)
        {
            try
            {
                Directory.CreateDirectory(TaskStore.Dir);
                // старше 60 дней — не храним
                string cut = DateTime.Now.AddDays(-60).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                File.WriteAllLines(FilePath, d.Where(kv => string.CompareOrdinal(kv.Key.Split('|').Last(), cut) > 0 || kv.Key.Split('|').Last().Length == 0)
                    .Select(kv => kv.Key + "\t" + (kv.Value == DateTime.MinValue ? "shown" : kv.Value.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture))), Encoding.UTF8);
            }
            catch { }
        }

        /// <summary>Нужно ли показать сейчас: не показано, или срок отложения прошёл.</summary>
        public static bool Due(string key, DateTime now)
        {
            lock (Lock)
            {
                var d = Read();
                if (!d.TryGetValue(key, out var v)) return true;
                return v != DateTime.MinValue && now >= v;
            }
        }

        public static void MarkShown(string key) => MarkShown(new[]{key});
        public static void MarkShown(IEnumerable<string> keys)
        {
            lock (Lock)
            {
                var d=Read();foreach(string key in keys)d[key]=DateTime.MinValue;Write(d);
            }
        }
        public static void Snooze(string key, DateTime until) { lock (Lock) { var d = Read(); d[key] = until; Write(d); } }
    }

    /// <summary>Настройки задач: общая папка, имя проекта для каждой модели, выбранный режим.</summary>
    public class TasksSettings
    {
        public string SharedFolder = "";
        public bool Shared;
        public int Filter, FilterShared;
        public int DockSide;                   // 0 — свободное окно, 1 — прижато к правому краю области видов Revit, 2 — к левому
        public int DockWidth = 400;            // ширина окна, когда оно прижато
        public bool StatusBar = true;          // строка задач под панелью быстрого доступа Revit
        public int StatusX = -1, StatusY = -1; // её положение относительно окна Revit (−1 — по умолчанию)
        public bool Autostart = true;          // программа задач запускается вместе с Revit (напоминания без открытия окна)
        public string User = "";               // имя пользователя Revit — последнее известное (для работы без Revit)
        public string LastProject = "";        // проект активной модели — последний известный
        public Dictionary<string, string> Projects = new Dictionary<string, string>();

        static string FilePath => Path.Combine(TaskStore.Dir, "tasks.ini");

        public static TasksSettings Load()
        {
            var s = new TasksSettings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    var p = line.Split('\t');
                    if (p.Length < 2) continue;
                    switch (p[0])
                    {
                        case "Folder": s.SharedFolder = p[1]; break;
                        case "Shared": s.Shared = p[1] == "1"; break;
                        case "Filter": int.TryParse(p[1], out s.Filter); break;
                        case "FilterShared": int.TryParse(p[1], out s.FilterShared); break;
                        case "Autostart": s.Autostart = p[1] == "1"; break;
                        case "StatusBar": s.StatusBar = p[1] == "1"; break;
                        case "StatusX": int.TryParse(p[1], out s.StatusX); break;
                        case "StatusY": int.TryParse(p[1], out s.StatusY); break;
                        case "DockSide": int.TryParse(p[1], out s.DockSide); break;
                        case "DockWidth": int.TryParse(p[1], out s.DockWidth); break;
                        case "User": s.User = p[1]; break;
                        case "LastProject": s.LastProject = p[1]; break;
                        case "Project": if (p.Length >= 3) s.Projects[p[1]] = p[2]; break;
                    }
                }
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(TaskStore.Dir);
                var sb = new StringBuilder();
                sb.AppendLine("Folder\t" + SharedFolder);
                sb.AppendLine("Shared\t" + (Shared ? 1 : 0));
                sb.AppendLine("Filter\t" + Filter);
                sb.AppendLine("FilterShared\t" + FilterShared);
                sb.AppendLine("Autostart\t" + (Autostart ? 1 : 0));
                sb.AppendLine("StatusBar\t" + (StatusBar ? 1 : 0));
                sb.AppendLine("StatusX\t" + StatusX);
                sb.AppendLine("StatusY\t" + StatusY);
                sb.AppendLine("DockSide\t" + DockSide);
                sb.AppendLine("DockWidth\t" + DockWidth);
                sb.AppendLine("User\t" + (User ?? "").Replace('\t', ' '));
                sb.AppendLine("LastProject\t" + (LastProject ?? "").Replace('\t', ' '));
                foreach (var kv in Projects) sb.AppendLine($"Project\t{kv.Key.Replace('\t', ' ')}\t{kv.Value.Replace('\t', ' ')}");
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }
    }
}
