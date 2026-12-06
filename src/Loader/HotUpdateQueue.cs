using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using Autodesk.Revit.DB;
using Autodesk.Revit.Attributes;
using WF=System.Windows.Forms;

namespace VKiPT.Utilities.Loader
{
    // No network access, no model changes, no installer execution in Idling.
    internal static class HotUpdateQueue
    {
        static int _commands;
        static bool _polling;
        static DateTime _next=DateTime.MinValue;
        static string _completedKey,_completedText,_lastError,_shownStatusKey;
        internal static string Notice{get;private set;}="";
        internal static IDisposable EnterCommand(){Interlocked.Increment(ref _commands);return new Lease();}
        sealed class Lease:IDisposable
        {
            int _disposed;
            public void Dispose(){if(Interlocked.Exchange(ref _disposed,1)==0)Interlocked.Decrement(ref _commands);}
        }
        internal static string Root(string year)
        {
            if(!HotUpdateRequest.IsYear(year))throw new ArgumentException("Неподдерживаемая версия Revit.");
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VKiPT_Utilities","HotUpdate",year);
        }
        static void Ordinary(string path)
        {
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("Недопустимая ссылка в очереди обновлений.");
        }
        static bool OwnUi(Type type)
        {
            string name=type.Assembly.GetName().Name;
            return name=="VKiPT.Utilities"||name=="VKiPT.Utilities.Core"||name=="VKiPT.Utilities.Bootstrap";
        }
        internal static bool SafeVersionedIdle(UIApplication ui)
        {
            if(CommandStripGate.Busy||Volatile.Read(ref _commands)!=0||!SingleRevit()||ui.Application.Documents.Cast<Document>().Any(d=>d.IsModifiable))return false;
            foreach(WF.Form f in WF.Application.OpenForms)
                if(f.Visible&&OwnUi(f.GetType()))return false;
            var wpf=System.Windows.Application.Current;
            if(wpf!=null){
                if(!wpf.Dispatcher.CheckAccess())return false;
                foreach(System.Windows.Window w in wpf.Windows)
                    if(w.IsVisible&&OwnUi(w.GetType()))return false;
            }
            return true;
        }
        static bool SingleRevit()
        {
            var processes=Process.GetProcessesByName("Revit");
            try{return processes.Length==1;}
            finally{foreach(var p in processes)p.Dispose();}
        }
        static void Log(string year,string text)
        {
            try{VersionSnapshots.Log(year,"Очередь обновлений: "+text);}catch{}
        }
        internal static void OnIdle(object sender,IdlingEventArgs e)
        {
            if(Update2Boundary.Active)return;
            if(!(sender is UIApplication ui)||_polling||Volatile.Read(ref _commands)!=0||DateTime.UtcNow<_next)return;
            _next=DateTime.UtcNow.AddSeconds(3);
            _polling=true;
            string year="";
            try
            {
                year=ui.Application.VersionNumber;
                string root=Root(year),pending=Path.Combine(root,"pending.txt");
                if(!File.Exists(pending))return;
                Ordinary(Path.GetDirectoryName(root));Ordinary(root);Ordinary(pending);
                if(!HotUpdateRequest.TryParse(HotUpdateRequest.ReadSmall(pending),out var request))
                    throw new InvalidDataException("Неверный формат pending.txt.");
                string status=request.Status(root);
                if(File.Exists(status))
                {
                    if(_shownStatusKey!=request.Key)
                    {
                        Ordinary(status);
                        var rows=HotUpdateRequest.ReadSmall(status).Replace("\r\n","\n").TrimEnd('\n').Split('\n');
                        if(rows.Length!=4||rows[1]!=request.Version.ToString(3)||!string.Equals(rows[2],request.Hash,StringComparison.OrdinalIgnoreCase)||
                           (rows[0]!="activated"&&rows[0]!="restart_required"&&rows[0]!="failed"))
                            throw new InvalidDataException("Статус очереди не соответствует запросу.");
                        Notice="Последний запрос "+rows[1]+" ("+rows[0]+"): "+rows[3];
                        _shownStatusKey=request.Key;
                    }
                    return;
                }
                // Retry writing a lost acknowledgement without activating a second time.
                if(_completedKey==request.Key&&_completedText!=null)
                {HotUpdateRequest.AtomicWrite(status,_completedText,false);return;}
                if(!SingleRevit()||ui.Application.Documents.Cast<Document>().Any(d=>d.IsModifiable))
                {Notice="Обновление ожидает: оставьте один процесс Revit и завершите текущую команду/транзакцию.";return;}
                string result,detail;
                try
                {
                    string package=request.Package(root);
                    Ordinary(Path.GetDirectoryName(package));Ordinary(package);
                    var type=CoreLoader.Get().GetType("VKiPT.Utilities.PackageSafety",true);
                    var parameterTypes=request.Channel==null
                        ?new[]{typeof(string),typeof(string),typeof(string)}
                        :new[]{typeof(string),typeof(string),typeof(string),typeof(string),typeof(string)};
                    var method=type.GetMethod("ProcessQueuedPackage",BindingFlags.Public|BindingFlags.Static,null,parameterTypes,null);
                    if(method==null)throw new InvalidOperationException("Сеансовое ядро не поддерживает очередь обновлений.");
                    object[] args=request.Channel==null?new object[]{package,request.Hash,request.Version.ToString(3)}:
                        new object[]{package,request.Hash,request.Version.ToString(3),request.Id,request.Channel};
                    var response=method.Invoke(null,args) as string[];
                    if(response==null||response.Length!=2||(response[0]!="activated"&&response[0]!="restart_required"))
                        throw new InvalidDataException("Неизвестный ответ ядра.");
                    result=response[0];detail=response[1];
                }
                catch(Exception ex)
                {
                    if(ex is TargetInvocationException tie&&tie.InnerException!=null)ex=tie.InnerException;
                    #if REVIT2024
                    if(ex is WFAS.HotUpdate.MetadataWorkerPendingException){Notice=ex.Message;return;}
#endif
                    result="failed";detail=ex.Message;
                    Log(year,ex.ToString());
                }
                detail=(detail??"").Replace('\r',' ').Replace('\n',' ');
                if(detail.Length>1500)detail=detail.Substring(0,1500);
                Notice="Запрос "+request.Version.ToString(3)+": "+detail;
                _completedKey=request.Key;
                _completedText=result+"\n"+request.Version.ToString(3)+"\n"+request.Hash+"\n"+detail+"\n";
                Log(year,result+" "+request.Version.ToString(3)+" "+request.Hash);
                HotUpdateRequest.AtomicWrite(status,_completedText,false);
                _shownStatusKey=request.Key;
                _lastError=null;
            }
            catch(Exception ex)
            {
                Notice="Очередь обновлений: "+ex.Message;
                if(_lastError!=ex.Message){_lastError=ex.Message;Log(year,ex.ToString());}
            }
            finally{_polling=false;}
        }

        internal static string QueueLocal(string file,string year)
        {
            if(Update2Boundary.Active)throw new InvalidOperationException("Legacy queue disabled in Update 2.0.");
            string root=Root(year);
            var match=Regex.Match(Path.GetFileName(file),@"\AVKiPT_Utilities_v(\d{1,6}\.\d{1,6}\.\d{1,6})_Revit(2024|2025|2026|2027)\.zip\z",RegexOptions.IgnoreCase);
            if(!match.Success||match.Groups[2].Value!=year)throw new InvalidDataException("Выберите ZIP-пакет WFAS_Tools для текущей версии Revit.");
            Directory.CreateDirectory(root);
            Ordinary(Path.GetDirectoryName(root));Ordinary(root);
            string lockFile=Path.Combine(root,"publish.lock");
            if(File.Exists(lockFile))Ordinary(lockFile);
            using(var lease=new FileStream(lockFile,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None))
            {
                string pending=Path.Combine(root,"pending.txt");
                if(File.Exists(pending))
                {
                    Ordinary(pending);
                    if(!HotUpdateRequest.TryParse(HotUpdateRequest.ReadSmall(pending),out var old)||!File.Exists(old.Status(root)))
                        throw new InvalidOperationException("В очереди уже есть необработанный запрос. Проверьте состояние в «О версии».");
                }
                string id=Guid.NewGuid().ToString("N");
                string folder=Path.Combine(root,id);
                Directory.CreateDirectory(folder);
                bool published=false;
                try
                {
                    string package=Path.Combine(folder,"package.zip");
                    using(var from=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read))
                    using(var to=new FileStream(package,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    {
                        if(from.Length<=0||from.Length>HotUpdateRequest.MaxArchive)throw new InvalidDataException("Недопустимый размер пакета.");
                        from.CopyTo(to);to.Flush(true);
                    }
                    string hash=VersionSnapshots.Hash(package);
                    if(!HotUpdateRequest.TryParse(id+"\n"+hash+"\n"+match.Groups[1].Value,out var request))
                        throw new InvalidDataException("Неверная версия пакета.");
                    HotUpdateRequest.AtomicWrite(pending,request.Text,true);
                    published=true;
                    Notice="Пакет "+request.Version.ToString(3)+" поставлен в очередь.";
                    return Notice+"\nРезультат — в «О версии».\nЕсли необходимо, закройте другие процессы Revit.";
                }
                finally{if(!published)try{Directory.Delete(folder,true);}catch{}}
            }
        }

        sealed class Owner:WF.IWin32Window
        {
            public IntPtr Handle{get;}
            internal Owner(IntPtr h){Handle=h;}
        }
        internal static Result Choose(UIApplication ui)
        {
            if(Update2Boundary.Active)return Result.Cancelled;
            using(EnterCommand())
            {
                try
                {
                    using(var dlg=new WF.OpenFileDialog{Title="Горячее обновление — доверенный пакет WFAS_Tools",Filter="Пакеты WFAS_Tools (*.zip)|*.zip",CheckFileExists=true,Multiselect=false})
                    {
                        if(dlg.ShowDialog(new Owner(ui.MainWindowHandle))!=WF.DialogResult.OK)return Result.Cancelled;
                        if(TaskDialog.Show(App.TabName,"Поставить выбранный пакет в очередь? Используйте только доверенную сборку своего канала (Alpha или Stable). SHA-256 проверяет целостность, а не происхождение.",TaskDialogCommonButtons.Yes|TaskDialogCommonButtons.No)!=TaskDialogResult.Yes)return Result.Cancelled;
                        TaskDialog.Show(App.TabName,QueueLocal(dlg.FileName,ui.Application.VersionNumber));
                        return Result.Succeeded;
                    }
                }
                catch(Exception ex){Log(ui.Application.VersionNumber,ex.ToString());TaskDialog.Show(App.TabName,ex.Message);return Result.Cancelled;}
            }
        }
    }

    [Transaction(TransactionMode.ReadOnly)]
    public sealed class QueueHotUpdateCommand:IExternalCommand
    {
        public Result Execute(ExternalCommandData d,ref string message,ElementSet elements)=>HotUpdateQueue.Choose(d.Application);
    }
}
