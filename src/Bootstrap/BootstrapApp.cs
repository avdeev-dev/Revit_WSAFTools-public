using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Autodesk.Revit.UI;
using WFAS.Update;
using WFAS.Update.Wpf;
#if !REVIT2024
using System.Runtime.Loader;
#endif
namespace VKiPT.Utilities.Bootstrap
{
    // Stable-first distribution; explicit channel changes are restart-only.
    public sealed class BootstrapApp:IExternalApplication
    {
        const string Product="WFAS_Tools",ModeKey="VKiPT.Update2.Versioned",CheckKey="VKiPT.Update2.Check";
        Channel selectedChannel=Channel.Stable;
        UpdateSource source=new UpdateSource("GitHub");
        string sourcePath,loaderVersion="—",previousVersion="—";
        static readonly PackageLayout Layout=new PackageLayout("bootstrap/VKiPT.Utilities.Bootstrap.dll",
            "version/VKiPT.Utilities.dll","version/VKiPT.Utilities.Core.dll","VKiPT_Utilities.addin");
        static BootstrapSession session; // keep pin through process exit, even after failure
        static readonly List<IDisposable> hotPins=new List<IDisposable>();
        volatile ReleaseIdentity runtimeIdentity;
        Func<byte[],string,string,bool,bool> canHot;
        Func<byte[],string,string,bool,Action,bool> activate;
        int rollbackRequested;
        volatile string idleNotice="";
        IExternalApplication loader;
        bool started;
        int year;
        string installed,manifest,bootstrapHash,approvals,statePath,channelPath;
        VersionStore store;
        readonly CancellationTokenSource stop=new CancellationTokenSource();
        readonly object gate=new object();
        Timer releaseTimer;
        UpdateWindow window;
        bool busy,canRollback,canChangeChannel;
        ReleaseIdentity offered;
        string updateStatus="Проверка релизов выполняется автоматически.",storageStatus="Хранилище: измерение ещё не выполнено.",lastChecked="Последняя попытка: —";
        static void Ordinary(string path)
        {
            for(string p=Path.GetFullPath(path);!string.IsNullOrEmpty(p);p=Path.GetDirectoryName(p))
                if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Недопустимая ссылка.");
        }
        static byte[] Read(string path,int limit)
        {
            Ordinary(path);
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                if(f.Length<=0||f.Length>limit)throw new InvalidDataException("Размер файла.");
                byte[] data=new byte[(int)f.Length];int p=0;
                while(p<data.Length){int n=f.Read(data,p,data.Length-p);if(n==0)throw new EndOfStreamException();p+=n;}
                if(f.ReadByte()!=-1)throw new InvalidDataException("Файл изменился.");
                return data;
            }
        }
        void RequireTarget(ReleaseIdentity id)
        {
            if(id.Product!=Product||id.RevitYear!=year||id.BootstrapHash!=bootstrapHash)
                throw new InvalidDataException("Требуется другая версия Bootstrap, продукта, канала или Revit.");
        }
        string ApprovalPath(ReleaseIdentity id)=>Path.Combine(approvals,id.Key+".txt");
        // Trusted local migration or verified fixed-repository download only.
        // The local record is not an independent signature.
        void Record(ReleaseDescriptor d)
        {
            RequireTarget(d.Identity);Ordinary(Path.GetDirectoryName(approvals));
            Directory.CreateDirectory(approvals);Ordinary(approvals);
            string path=ApprovalPath(d.Identity);var bytes=d.Encode();
            if(File.Exists(path)){
                if(!Read(path,4096).SequenceEqual(bytes))throw new InvalidDataException("Конфликт подтверждения.");
                return;
            }
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(bytes,0,bytes.Length);f.Flush(true);}
                File.Move(temp,path);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        void RequireManifest(byte[] bytes)
        {
            if(!Read(manifest,65536).SequenceEqual(bytes))throw new InvalidDataException("Манифест изменён: требуется миграция.");
        }
        bool Approved(ReleaseIdentity id,string path)
        {
            RequireTarget(id);
            ReleaseDescriptor approval;
            try{approval=ReleaseDescriptor.Decode(Read(ApprovalPath(id),4096));}
            catch(ArgumentException ex){throw new InvalidDataException("Повреждена запись подтверждения.",ex);}
            if(!approval.Identity.Equals(id))return false;
            string root=Path.GetDirectoryName(Path.GetDirectoryName(path));
            RequireManifest(Read(Path.Combine(root,Layout.AddinPath),65536));
            try{
                var l=AssemblyName.GetAssemblyName(path);
                var c=AssemblyName.GetAssemblyName(Path.Combine(root,Layout.CorePath.Replace('/',Path.DirectorySeparatorChar)));
                return l.Name=="VKiPT.Utilities"&&c.Name=="VKiPT.Utilities.Core"&&c.Version==new Version(id.Version.Major,id.Version.Minor,id.Version.Build,0);
            }catch(BadImageFormatException){return false;}
        }
        void Initialize()
        {
            using(var tx=store.Open()){
                if(File.Exists(statePath))return;
                string zip=Path.Combine(installed,"seed.zip"),descriptor=Path.Combine(installed,"seed-release.txt");
                var d=ReleaseDescriptor.Decode(Read(descriptor,4096));RequireTarget(d.Identity);
                if(d.Identity.Channel==Channel.Alpha&&(!File.Exists(Path.Combine(installed,"seed-alpha.opt-in"))||
                    System.Text.Encoding.ASCII.GetString(Read(Path.Combine(installed,"seed-alpha.opt-in"),64)).Trim()!="Alpha"))
                    throw new InvalidDataException("Alpha требует явного выбора установочного комплекта.");
                var package=PackageVerifier.Verify(Read(zip,PackageVerifier.MaxArchiveBytes),d.Identity,Layout);
                RequireManifest(package.CopyFile(Layout.AddinPath));Record(d);tx.Initialize(package,true);
                try{File.Delete(zip);}catch(IOException){}catch(UnauthorizedAccessException){}
                try{File.Delete(descriptor);}catch(IOException){}catch(UnauthorizedAccessException){}
                try{File.Delete(Path.Combine(installed,"seed-alpha.opt-in"));}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
        static Assembly LoadExact(string path)
        {
            if(AppDomain.CurrentDomain.GetAssemblies().Any(x=>!x.IsDynamic&&x.GetName().Name=="VKiPT.Utilities"))
                throw new InvalidOperationException("Другой загрузчик WFAS_Tools уже находится в процессе.");
#if REVIT2024
            var loaded=Assembly.LoadFrom(path);
#else
            var context=AssemblyLoadContext.GetLoadContext(typeof(BootstrapApp).Assembly);
            if(context==null)throw new InvalidOperationException("Нет контекста загрузки.");
            var loaded=context.LoadFromAssemblyPath(Path.GetFullPath(path));
#endif
            if(loaded.GetName().Name!="VKiPT.Utilities"||!string.Equals(Path.GetFullPath(loaded.Location),Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Загружена не выбранная DLL.");
            return loaded;
        }
        public Result OnStartup(UIControlledApplication app)
        {
            try{
                if(session!=null)throw new InvalidOperationException("Bootstrap уже запускался.");
                if(!int.TryParse(app.ControlledApplication.VersionNumber,NumberStyles.None,CultureInfo.InvariantCulture,out year)||year<2024||year>2027)
                    throw new InvalidDataException("Год Revit.");
                var own=typeof(BootstrapApp).Assembly;
                if(own.GetCustomAttributes<AssemblyMetadataAttribute>().Single(x=>x.Key=="RevitVersion").Value!=year.ToString(CultureInfo.InvariantCulture))
                    throw new InvalidDataException("Bootstrap другого года.");
                installed=Path.GetDirectoryName(own.Location);
                manifest=Path.Combine(Path.GetDirectoryName(installed),Layout.AddinPath);
                bootstrapHash=PackageVerifier.Sha256(Read(own.Location,PackageVerifier.MaxEntryBytes));
                string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WFAS","Update21");
                store=new VersionStore(root,Product,year,Layout);
                string productRoot=Path.Combine(root,Product,year.ToString(CultureInfo.InvariantCulture));
                approvals=Path.Combine(productRoot,"Approved");statePath=Path.Combine(productRoot,"state.txt");channelPath=Path.Combine(productRoot,"channel.txt");sourcePath=Path.Combine(productRoot,"source.txt");
                Initialize();
                Channel acceptedChannel;
                using(var tx=store.Open()){
                    acceptedChannel=tx.ReadState().Active.Channel;
                    selectedChannel=ReadChannel(acceptedChannel);
                    try{if(File.Exists(sourcePath))source=UpdateSource.Decode(Read(sourcePath,4096));}catch(Exception ex){source=null;updateStatus="Настройки источника повреждены. Выберите источник заново.";Trace.WriteLine(ex);}
                }
                session=new BootstrapCoordinator(store,acceptedChannel,bootstrapHash,Approved,true).Prepare();
                AppDomain.CurrentDomain.SetData("VKiPT.Update2.ExpectedCoreHash",session.Selected.CoreHash);
                AppDomain.CurrentDomain.SetData(ModeKey,true);
                if(PackageVerifier.Sha256(Read(session.LoaderPath,PackageVerifier.MaxEntryBytes))!=session.Selected.LoaderHash)
                    throw new InvalidDataException("Загрузчик изменился после проверки пакета.");
                var assembly=LoadExact(session.LoaderPath);
                loaderVersion=assembly.GetName().Version.ToString(3);
                var type=assembly.GetType("VKiPT.Utilities.Loader.App",true);
                if(!typeof(IExternalApplication).IsAssignableFrom(type))throw new InvalidDataException("Контекст Revit API.");
                loader=(IExternalApplication)Activator.CreateInstance(type);
                var get=assembly.GetType("VKiPT.Utilities.Loader.CoreLoader",true).GetMethod("Get",BindingFlags.Public|BindingFlags.Static);
                var active=get?.Invoke(null,null) as Assembly;
                var v=session.Selected.Version;
                if(active==null||active.GetName().Name!="VKiPT.Utilities.Core"||active.GetName().Version!=new Version(v.Major,v.Minor,v.Build,0))
                    throw new InvalidDataException("Не подтверждено выбранное ядро.");
                if(loader.OnStartup(app)!=Result.Succeeded)throw new InvalidOperationException("Ошибка инициализации загрузчика.");
                started=true;
                runtimeIdentity=session.Selected;
                canHot=AppDomain.CurrentDomain.GetData("VKiPT.Update2.CanHot") as Func<byte[],string,string,bool,bool>;
                activate=AppDomain.CurrentDomain.GetData("VKiPT.Update2.Activate") as Func<byte[],string,string,bool,Action,bool>;
                AppDomain.CurrentDomain.SetData("VKiPT.Update2.Idle",(Action)OnSafeIdle);
                AppDomain.CurrentDomain.SetData("VKiPT.Update2.Rollback",(Func<string>)RequestRollback);
                AppDomain.CurrentDomain.SetData(CheckKey,(Action)ShowUpdateWindow);
                if(canHot==null||activate==null)throw new InvalidOperationException("Не зарегистрирован контракт обновления загрузчика.");
                session.ConfirmInitialized(session.Selected);
                try{using(var tx=store.Open())Trace.WriteLine(CleanupAndStatus(tx));}catch(Exception ex){Trace.WriteLine("WFAS cleanup: "+ex.Message);}
                releaseTimer=new Timer(_=>StartCheck(false),null,TimeSpan.FromSeconds(30),TimeSpan.FromHours(6));
                return Result.Succeeded;
            }catch(Exception ex){
                try{if(session!=null&&!session.Confirmed&&!session.Failed)session.ReportFailure();}catch{}
                releaseTimer?.Dispose();stop.Cancel();
                AppDomain.CurrentDomain.SetData(CheckKey,null);
                AppDomain.CurrentDomain.SetData("VKiPT.Update2.Idle",null);
                AppDomain.CurrentDomain.SetData("VKiPT.Update2.Rollback",null);
                if(started&&loader!=null){try{loader.OnShutdown(app);}catch(Exception shutdown){Trace.WriteLine(shutdown);}started=false;}
                Trace.WriteLine("WFAS startup failed: "+ex);
                return Result.Failed;
            }
        }
        string CleanupAndStatus(VersionStore.Transaction tx)
        {
            try{tx.Cleanup();}catch(Exception ex){Trace.WriteLine("WFAS cleanup: "+ex.Message);}
            var usage=tx.MeasureStorage();
            string measured=(usage.MeasuredBytes/1048576.0).ToString("F2",CultureInfo.InvariantCulture)+" / 50 МиБ";
            string result=!usage.Complete?"Хранилище: измерено не менее "+measured+"; размер полностью не подтверждён.":
                "Хранилище: "+measured+(usage.OverSoftLimit?"; лимит превышен, защищённые файлы сохранены.":".");
            lock(gate){storageStatus=result;var state=tx.ReadState();canChangeChannel=state.Pending==null&&state.Trial==null&&state.Active.Equals(runtimeIdentity);
                canRollback=state.Previous!=null&&canChangeChannel;previousVersion=state.Previous?.Version.ToString(3)??"—";}
            return result;
        }
        UpdateViewState Snapshot()
        {
            lock(gate){
                return new UpdateViewState(Product,runtimeIdentity?.Version.ToString(3)??"—",selectedChannel.ToString(),
                    offered?.Version.ToString(3)??"—",string.IsNullOrEmpty(idleNotice)?updateStatus:idleNotice,
                    storageStatus,lastChecked,busy,!busy&&offered!=null&&Volatile.Read(ref rollbackRequested)==0,!busy&&canRollback&&Volatile.Read(ref rollbackRequested)==0,runtimeIdentity?.Channel.ToString(),canChangeChannel&&Volatile.Read(ref rollbackRequested)==0,source?.Mode??"GitHub",source?.Folder??"","Bootstrap "+typeof(BootstrapApp).Assembly.GetName().Version.ToString(3)+" · Loader "+loaderVersion+" · Core "+(runtimeIdentity?.Version.ToString(3)??"—"),previousVersion);
            }
        }
        void ShowUpdateWindow()
        {
            if(stop.IsCancellationRequested)return;
            if(window!=null){window.Activate();return;}
            window=new UpdateWindow(Process.GetCurrentProcess().MainWindowHandle,Snapshot,()=>StartCheck(false),()=>StartCheck(true),()=>{
                lock(gate){if(!canRollback||busy||Volatile.Read(ref rollbackRequested)!=0)return;canRollback=false;offered=null;idleNotice="";updateStatus=RequestRollback();}
            },ChooseChannel,ChooseSource);
            window.Closed+=(s,e)=>window=null;
            window.Show();
        }
        Channel ReadChannel(Channel accepted)
        {
            if(!File.Exists(channelPath))return accepted; // explicit Alpha seed or existing accepted install
            try{
                string text=System.Text.Encoding.ASCII.GetString(Read(channelPath,64));
                if(text=="Stable\n")return Channel.Stable;
                if(text=="Alpha\n")return Channel.Alpha;
            }catch(Exception ex){Trace.WriteLine(ex);}
            return Channel.Stable;
        }
        void ChooseChannel(string value)
        {
            Channel channel;
            if(value=="Stable")channel=Channel.Stable;else if(value=="Alpha")channel=Channel.Alpha;else return;
            lock(gate){
                if(busy||!canChangeChannel||selectedChannel==channel||Volatile.Read(ref rollbackRequested)!=0)return;
                busy=true;
            }
            try{
                using(var tx=store.Open()){
                    var state=tx.ReadState();
                    if(state.Pending!=null||state.Trial!=null||!state.Active.Equals(runtimeIdentity))throw new InvalidOperationException("Смена канала пока недоступна.");
                    string temp=channelPath+"."+Guid.NewGuid().ToString("N")+".tmp";
                    try{
                        Ordinary(Path.GetDirectoryName(channelPath));
                        using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                            byte[] bytes=System.Text.Encoding.ASCII.GetBytes(channel+"\n");f.Write(bytes,0,bytes.Length);f.Flush(true);
                        }
                        if(File.Exists(channelPath)){Ordinary(channelPath);File.Replace(temp,channelPath,null);}else File.Move(temp,channelPath);
                    }finally{if(File.Exists(temp))File.Delete(temp);}
                }
                lock(gate){selectedChannel=channel;offered=null;idleNotice="";updateStatus="Выбран канал "+channel+".";busy=false;}
                StartCheck(false);
            }catch(Exception ex){lock(gate){busy=false;updateStatus="Не удалось сохранить канал.";}Trace.WriteLine(ex);}
        }
        void ChooseSource(string mode,string folder)
        {
            lock(gate){if(busy||!canChangeChannel||Volatile.Read(ref rollbackRequested)!=0)return;busy=true;}
            try{
                var candidate=new UpdateSource(mode,folder);
                using(var tx=store.Open()){
                    var state=tx.ReadState();
                    if(state.Pending!=null||state.Trial!=null||!state.Active.Equals(runtimeIdentity))throw new InvalidOperationException("Смена источника пока недоступна.");
                    string temp=sourcePath+"."+Guid.NewGuid().ToString("N")+".tmp";
                    try{
                        Ordinary(Path.GetDirectoryName(sourcePath));
                        using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){var bytes=candidate.Encode();f.Write(bytes,0,bytes.Length);f.Flush(true);}
                        if(File.Exists(sourcePath)){Ordinary(sourcePath);File.Replace(temp,sourcePath,null);}else File.Move(temp,sourcePath);
                    }finally{if(File.Exists(temp))File.Delete(temp);}
                }
                lock(gate){source=candidate;offered=null;idleNotice="";updateStatus="Источник сохранён.";busy=false;}
                StartCheck(false);
            }catch(Exception ex){lock(gate){busy=false;offered=null;idleNotice="";updateStatus="Источник не сохранён: "+ex.Message;}Trace.WriteLine(ex);}
        }
        void StartCheck(bool install)
        {
            ReleaseIdentity selected;Channel channel;UpdateSource selectedSource;
            lock(gate){
                if(stop.IsCancellationRequested||busy||Volatile.Read(ref rollbackRequested)!=0)return;
                if(source==null)return;selectedSource=source;
                selected=install?offered:null;if(install&&selected==null)return;channel=selectedChannel;
                busy=true;offered=null;idleNotice="";
                updateStatus=install?"Проверка и загрузка выбранной версии...":(selectedSource.Mode=="Folder"?"Проверка папки обновлений...":"Проверка каталога GitHub...");
            }
            _=Task.Run(async ()=>{
                string message;
                try{message=await CheckAndStage(selected,channel,selectedSource,stop.Token).ConfigureAwait(false);}
                catch(Exception ex){Trace.WriteLine(ex);message="Проверка не завершена.";}
                lock(gate){updateStatus=message;busy=false;lastChecked="Последняя попытка: "+DateTime.Now.ToString("dd.MM.yyyy HH:mm",CultureInfo.InvariantCulture);}
            });
        }
        async Task<string> CheckAndStage(ReleaseIdentity selected,Channel channel,UpdateSource selectedSource,CancellationToken token)
        {
            try{
                ReleaseIdentity baseline;
                using(var tx=store.Open()){
                    var s=tx.ReadState();
                    lock(gate){canChangeChannel=s.Pending==null&&s.Trial==null&&s.Active.Equals(runtimeIdentity);canRollback=s.Previous!=null&&canChangeChannel;}
                    if(s.Trial!=null||!s.Active.Equals(runtimeIdentity))return "Дождитесь следующего запуска Revit.";
                    if(s.Pending!=null)return "Версия "+s.Pending.Version+(s.PendingKind==UpdateKind.Hot?" ожидает безопасной активации.":" подготовлена к следующему запуску.");
                    baseline=s.Active;
                }
                bool switching=baseline.Channel!=channel;
                using(var client=selectedSource.Open(Product,year,channel)){
                    var offer=await (switching?client.CheckChannelSwitchAsync(baseline,token):client.CheckAsync(baseline,token)).ConfigureAwait(false);
                    if(offer==null){using(var tx=store.Open())return "Подходящих релизов "+channel+" нет. "+CleanupAndStatus(tx);}
                    var id=offer.Descriptor.Identity;RequireTarget(id);
                    using(var tx=store.Open()){
                        var s=tx.ReadState();
                        if(!s.Active.Equals(baseline)||s.Pending!=null||s.Trial!=null)return "Состояние изменилось. Повторите проверку.";
                        if(!switching&&s.Previous!=null&&s.Previous.Channel==id.Channel&&s.Previous.Version==id.Version)return "Эта версия уже была установлена и сохранена для ручного возврата. Автоматически повторно не устанавливается.";
                        if(s.BlockedKeys.Contains(id.Key,StringComparer.Ordinal))return "Эта сборка ранее отклонена. Ожидается исправленная версия.";
                    }
                    if(selected==null){lock(gate)offered=id;return "Доступна версия "+id.Version+". Для загрузки нажмите «Установить».";}
                    if(!id.Equals(selected)){lock(gate)offered=id;return "Доступный релиз изменился. Проверьте версию и подтвердите загрузку снова.";}
                    var package=await client.DownloadAsync(offer,Layout,token).ConfigureAwait(false);
                    RequireManifest(package.CopyFile(Layout.AddinPath));token.ThrowIfCancellationRequested();
                    UpdateKind stagedKind; string storageNotice;
                    using(var tx=store.Open()){
                        var s=tx.ReadState();
                        if(!s.Active.Equals(baseline)||s.Pending!=null||s.Trial!=null)return "Состояние изменилось. Повторите проверку.";
                        bool hot=CanHot(baseline,id,package.CopyFile(Layout.CorePath),false);
                        token.ThrowIfCancellationRequested();
                        Record(offer.Descriptor);stagedKind=(switching?tx.StageChannelSwitch(package,true,true):tx.Stage(package,channel,true,hot)).PendingKind;
                        storageNotice=CleanupAndStatus(tx);
                    }
                    return "Версия "+id.Version+" подготовлена. "+(stagedKind==UpdateKind.Hot?"Ожидает безопасного момента.":"Будет применена при следующем запуске Revit.")+" "+storageNotice;
                }
            }catch(OperationCanceledException){return "Проверка отменена.";}
            catch(Exception ex){Trace.WriteLine("WFAS Update2: "+ex);return "Обновление не подготовлено: "+ex.Message;}
        }
        bool CanHot(ReleaseIdentity baseline,ReleaseIdentity target,byte[] bytes,bool rollback)
        {
            if(canHot==null||activate==null||!baseline.Equals(runtimeIdentity)||
                baseline.LoaderHash!=target.LoaderHash||baseline.DependencyHash!=target.DependencyHash||
                baseline.BootstrapHash!=target.BootstrapHash||baseline.Contract!=target.Contract||
                baseline.Channel!=target.Channel||baseline.CoreHash==target.CoreHash||
                PackageVerifier.Sha256(bytes)!=target.CoreHash)return false;
            if(PackageVerifier.Sha256(Read(session.LoaderPath,PackageVerifier.MaxEntryBytes))!=baseline.LoaderHash)return false;
            return canHot(bytes,baseline.CoreHash,target.Version.ToString(3),rollback);
        }
        string RequestRollback()
        {
            if(stop.IsCancellationRequested)return "Revit завершает работу.";
            Interlocked.Exchange(ref rollbackRequested,1);
            return "Откат запрошен. Будет обработан в безопасный момент; состояние доступно через «Обновить».";
        }
        void OnSafeIdle()
        {
            if(stop.IsCancellationRequested||(window!=null&&window.IsVisible))return;
            try{
                using(var tx=store.Open()){
                    var s=tx.ReadState();
                    if(s.Trial!=null||!s.Active.Equals(runtimeIdentity))return;
                    bool rollback=Volatile.Read(ref rollbackRequested)!=0;
                    if(rollback){
                        Interlocked.Exchange(ref rollbackRequested,0);
                        if(s.Pending!=null||s.Previous==null){idleNotice="Откат недоступен: есть ожидающее обновление или нет резервной версии.";return;}
                    }else if(s.Pending==null||s.PendingKind!=UpdateKind.Hot)return;
                    var target=rollback?s.Previous:s.Pending;
                    byte[] bytes;
                    try{
                        if(!Approved(target,tx.VerifiedLoader(target)))throw new InvalidDataException("Версия не подтверждена.");
                        bytes=Read(tx.VerifiedFile(target,Layout.CorePath),PackageVerifier.MaxEntryBytes);
                    }catch(InvalidDataException){
                        if(!rollback)tx.RejectPending(target);
                        idleNotice="Проверка пакета не пройдена. Текущая версия сохранена.";return;
                    }
                    if(!CanHot(s.Active,target,bytes,rollback)){
                        if(rollback){
                            // Select an already accepted previous version for the
                            // next startup. Existing process stays on its pin.
                            tx.Rollback(target,true,true,false);
                            idleNotice="Откат подготовлен. Будет применён при следующем запуске Revit.";
                        }else{
                            tx.DeferHot(target);
                            idleNotice="Горячая проверка не пройдена. Версия ожидает следующего запуска.";
                        }
                        return;
                    }
                    if(!rollback)tx.BeginTrial(target,target.Channel,true,true,false,true);
                    // Never drop a pin after loading an assembly, even if
                    // activation fails or an older accepted version rotates out.
                    hotPins.Add(tx.Pin(target));
                    bool ok=activate(bytes,s.Active.CoreHash,target.Version.ToString(3),rollback,()=>{
                        if(rollback)tx.Rollback(target,true,false,true);
                        else tx.Confirm(target);
                    });
                    if(!ok){
                        idleNotice="Горячая активация не завершена. Текущая сборка сохранена; требуется перезапуск.";
                        return;
                    }
                    runtimeIdentity=target;
                    idleNotice=(rollback?"Выполнен горячий откат: ":"Горячее обновление: ")+target.Version+". Инженерные команды обновлены; фоновые службы сохранены.";
                    idleNotice+=" "+CleanupAndStatus(tx);
                }
            }catch(IOException ex){idleNotice="Update 2.0: "+ex.Message;Trace.WriteLine(ex);}
            catch(Exception ex){idleNotice="Update 2.0: "+ex.Message;Trace.WriteLine(ex);}
        }
        public Result OnShutdown(UIControlledApplication app)
        {
            stop.Cancel();releaseTimer?.Dispose();
            try{if(window!=null)window.Close();}catch(Exception ex){Trace.WriteLine(ex);}
            AppDomain.CurrentDomain.SetData(CheckKey,null);
            AppDomain.CurrentDomain.SetData("VKiPT.Update2.Idle",null);
            AppDomain.CurrentDomain.SetData("VKiPT.Update2.Rollback",null);
            return started&&loader!=null?loader.OnShutdown(app):Result.Succeeded;
        }
    }
}
