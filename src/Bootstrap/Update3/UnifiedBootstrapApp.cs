using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Autodesk.Revit.UI;
using WFAS.Update3;
using WFAS.Update3.Wpf;
#if !REVIT2024
using System.Runtime.Loader;
#endif

namespace VKiPT.Utilities.Bootstrap.Update3
{
    // Revit adapter for the channel-free Core Update 3 contract.
    public sealed class UnifiedBootstrapApp : IExternalApplication
    {
        const string Product = "WFAS_Tools";
        const string CheckKey = "VKiPT.Update2.Check";
        const string ModeKey = "VKiPT.Update2.Versioned";
        const string ExpectedCoreKey = "VKiPT.Update2.ExpectedCoreHash";
        const string IdleKey = "VKiPT.Update2.Idle";
        const string RollbackKey = "VKiPT.Update2.Rollback";
        const string CanHotKey = "VKiPT.Update2.CanHot";
        const string ActivateKey = "VKiPT.Update2.Activate";

        static readonly PackageLayout Layout = new PackageLayout(
            "bootstrap/VKiPT.Utilities.Bootstrap.Update3.dll",
            "version/VKiPT.Utilities.dll",
            "version/VKiPT.Utilities.Core.dll",
            "VKiPT_Utilities.addin");
        static readonly List<IDisposable> hotPins = new List<IDisposable>();
        const long StorageSoftLimitBytes = 50L * 1024 * 1024;

        readonly CancellationTokenSource stop = new CancellationTokenSource();
        readonly object gate = new object();
        UnifiedVersionStore store;
        UnifiedLoaderHost host;
        IExternalApplication loader;
        bool loaderStarted, busy, canRollback;
        string localRoot, installRoot, seedDescriptor, seedArchive, manifest, activeLoaderPath;
        string sourcePath, themePath, loaderVersion = "—", updateStatus = "Проверка обновлений ещё не выполнялась.";
        string storageStatus = "Хранилище: измерение ещё не выполнено.";
        string lastChecked = "Последняя попытка: —";
        string idleNotice = "", previousVersion = "—";
        int year, rollbackRequested;
        System.Threading.Timer releaseTimer;
        Update3Window window;
        UnifiedUpdateSource source = new UnifiedUpdateSource("GitHub");
        UnifiedReleaseDescriptor offered;
        volatile UnifiedReleaseDescriptor runtimeIdentity;
        Func<byte[], string, string, bool, bool> canHot;
        Func<byte[], string, string, bool, Action, bool> activate;

        static byte[] Read(string path, int max)
        {
            for (string p = Path.GetFullPath(path); !string.IsNullOrEmpty(p); p = Path.GetDirectoryName(p))
            {
                if (!File.Exists(p) && !Directory.Exists(p)) throw new FileNotFoundException("Missing path", p);
                if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Reparse point is not allowed");
            }
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (f.Length <= 0 || f.Length > max) throw new InvalidDataException("File size");
                var b = new byte[(int)f.Length]; int pos = 0;
                while (pos < b.Length) { int n = f.Read(b, pos, b.Length - pos); if (n == 0) throw new EndOfStreamException(); pos += n; }
                if (f.ReadByte() != -1) throw new InvalidDataException("File changed while reading");
                return b;
            }
        }

        static string Hash(byte[] bytes) => PackageVerifier.Sha256(bytes);
        static Version ProductAssemblyVersion(Version v) => new Version(v.Major, v.Minor, v.Build, 0);

        static void Ordinary(string path)
        {
            for (string p = Path.GetFullPath(path); !string.IsNullOrEmpty(p); p = Path.GetDirectoryName(p))
                if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Reparse point is not allowed");
        }

        static void AtomicWrite(string path, byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0 || bytes.Length > 4096) throw new InvalidDataException("Settings size");
            string directory = Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            Ordinary(directory);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                { f.Write(bytes, 0, bytes.Length); f.Flush(true); }
                if (File.Exists(path)) { Ordinary(path); File.Replace(temp, path, null); }
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        void RequireManifest(byte[] bytes)
        {
            if (!Read(manifest, 65536).SequenceEqual(bytes))
                throw new InvalidDataException("Installed Revit manifest changed; full installation is required.");
        }

        bool Approve(UnifiedReleaseDescriptor id, string loaderPath)
        {
            if (id == null || id.Product != Product || id.RevitYear != year) return false;
            if (Hash(Read(Assembly.GetExecutingAssembly().Location, PackageVerifier.MaxEntryBytes)) != id.BootstrapHash) return false;
            string versionRoot = Path.GetDirectoryName(Path.GetDirectoryName(loaderPath));
            string corePath = Path.Combine(versionRoot, Layout.CorePath.Replace('/', Path.DirectorySeparatorChar));
            string storedManifest = Path.Combine(versionRoot, Layout.AddinPath.Replace('/', Path.DirectorySeparatorChar));
            if (!Read(storedManifest, 65536).SequenceEqual(Read(manifest, 65536)))
                throw new InvalidDataException("Installed manifest differs from the package.");
            var loaderName = AssemblyName.GetAssemblyName(loaderPath);
            var coreName = AssemblyName.GetAssemblyName(corePath);
            if (!UnifiedAssemblyIdentity.Matches(id, loaderName.Name, loaderName.Version, coreName.Name, coreName.Version))
                throw new InvalidDataException("Loader/Core assembly identity mismatch.");
            return true;
        }

        void InitializeSeed(string bootstrapHash)
        {
            string statePath = Path.Combine(localRoot, "Update3", Product, year.ToString(CultureInfo.InvariantCulture), "state.txt");
            if (File.Exists(statePath)) return;
            if (!File.Exists(seedDescriptor) || !File.Exists(seedArchive))
                throw new FileNotFoundException("Update 3 initial seed is missing");
            var descriptor = UnifiedReleaseDescriptor.Decode(Read(seedDescriptor, 4096));
            if (descriptor.Product != Product || descriptor.RevitYear != year || descriptor.BootstrapHash != bootstrapHash)
                throw new InvalidDataException("Initial seed does not match installed Bootstrap");
            var package = descriptor.Verify(Read(seedArchive, PackageVerifier.MaxArchiveBytes), Layout);
            RequireManifest(package.CopyFile(Layout.AddinPath));
            using (var tx = store.Open()) tx.Initialize(package, true);
        }

        void CleanupSeed(UnifiedReleaseDescriptor active)
        {
            if (!File.Exists(seedDescriptor) && !File.Exists(seedArchive)) return;
            if (!File.Exists(seedDescriptor) || !File.Exists(seedArchive)) return;
            try
            {
                var seed = UnifiedReleaseDescriptor.Decode(Read(seedDescriptor, 4096));
                if (!seed.Equals(active)) return;
                File.Delete(seedArchive);
                File.Delete(seedDescriptor);
            }
            catch (Exception ex) { Trace.WriteLine("WFAS Update3 seed cleanup deferred: " + ex.Message); }
        }

        void LoadSourceSettings()
        {
            if (!File.Exists(sourcePath)) return;
            try { source = UnifiedUpdateSource.Decode(Read(sourcePath, 4096)); }
            catch (Exception ex)
            {
                source = null;
                updateStatus = "Настройки источника повреждены. Выберите GitHub или папку заново.";
                Trace.WriteLine("WFAS Update3 source settings: " + ex);
            }
        }

        bool ReadDarkTheme()
        {
            if (!File.Exists(themePath)) return false;
            try
            {
                string value = Encoding.ASCII.GetString(Read(themePath, 64));
                if (value == "Dark\n") return true;
                if (value == "Light\n") return false;
                throw new InvalidDataException("Theme setting format");
            }
            catch (Exception ex) { Trace.WriteLine("WFAS Update3 theme setting: " + ex.Message); return false; }
        }

        void SaveDarkTheme(bool dark)
            => AtomicWrite(themePath, Encoding.ASCII.GetBytes(dark ? "Dark\n" : "Light\n"));

        static Assembly LoadExact(string path)
        {
            if (AppDomain.CurrentDomain.GetAssemblies().Any(x => !x.IsDynamic && x.GetName().Name == "VKiPT.Utilities"))
                throw new InvalidOperationException("Another WFAS_Tools Loader is already loaded in this Revit process");
#if REVIT2024
            var loaded = Assembly.LoadFrom(path);
#else
            var context = AssemblyLoadContext.GetLoadContext(typeof(UnifiedBootstrapApp).Assembly);
            if (context == null) throw new InvalidOperationException("No assembly load context");
            var loaded = context.LoadFromAssemblyPath(Path.GetFullPath(path));
#endif
            if (loaded.GetName().Name != "VKiPT.Utilities" ||
                !string.Equals(Path.GetFullPath(loaded.Location), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Loaded Loader is not the selected exact file");
            return loaded;
        }

        Update3ViewState Snapshot()
        {
            lock (gate)
            {
                return new Update3ViewState(Product, runtimeIdentity?.Version.ToString(3) ?? "—",
                    offered?.Version.ToString(3) ?? "—",
                    string.IsNullOrEmpty(idleNotice) ? updateStatus : idleNotice,
                    storageStatus, lastChecked, previousVersion, busy,
                    !busy && offered != null && Volatile.Read(ref rollbackRequested) == 0,
                    !busy && canRollback && Volatile.Read(ref rollbackRequested) == 0,
                    source?.Mode ?? "GitHub", source?.Folder ?? "",
                    "Bootstrap 3.0.0 · Loader " + loaderVersion +
                    " · Core " + (runtimeIdentity?.Version.ToString(3) ?? "—"));
            }
        }

        void ShowUpdateWindow()
        {
            if (stop.IsCancellationRequested) return;
            if (window != null) { window.Activate(); return; }
            IntPtr owner;
            using (var process = Process.GetCurrentProcess()) owner = process.MainWindowHandle;
            window = new Update3Window(owner, Snapshot, () => StartCheck(false), () => StartCheck(true),
                () =>
                {
                    string message = RequestRollback();
                    lock (gate) { offered = null; idleNotice = ""; updateStatus = message; canRollback = false; }
                },
                ChooseSource, ReadDarkTheme, SaveDarkTheme);
            window.Closed += (s, e) => window = null;
            window.Show();
        }

        void StartCheck(bool install)
        {
            UnifiedReleaseDescriptor selected;
            UnifiedUpdateSource selectedSource;
            lock (gate)
            {
                if (stop.IsCancellationRequested || busy || Volatile.Read(ref rollbackRequested) != 0) return;
                if (source == null) { updateStatus = "Источник обновлений не настроен."; return; }
                selectedSource = source;
                selected = install ? offered : null;
                if (install && selected == null) return;
                busy = true; offered = null; idleNotice = "";
                updateStatus = install ? "Проверка релиза и загрузка выбранной версии..." :
                    (selectedSource.Mode == "Folder" ? "Проверка сетевой папки..." : "Проверка последнего релиза GitHub...");
            }
            _ = Task.Run(async () =>
            {
                string message;
                try { message = await CheckAndStage(selected, selectedSource, stop.Token).ConfigureAwait(false); }
                catch (Exception ex) { Trace.WriteLine("WFAS Update3 check: " + ex); message = "Проверка не завершена: " + ex.Message; }
                lock (gate)
                {
                    updateStatus = message; busy = false;
                    lastChecked = "Последняя попытка: " + DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
                }
            });
        }

        async Task<string> CheckAndStage(UnifiedReleaseDescriptor selected, UnifiedUpdateSource selectedSource, CancellationToken token)
        {
            try
            {
                UnifiedReleaseDescriptor baseline;
                using (var tx = store.Open())
                {
                    var state = tx.ReadState();
                    lock (gate)
                    {
                        canRollback = state.Previous != null && state.Pending == null && state.Trial == null &&
                            state.Active.Equals(runtimeIdentity);
                        previousVersion = state.Previous?.Version.ToString(3) ?? "—";
                    }
                    if (state.Trial != null || !state.Active.Equals(runtimeIdentity))
                        return "Дождитесь следующего запуска Revit.";
                    if (state.Pending != null)
                        return "Версия " + state.Pending.Version + (state.PendingKind == UpdateKind.Hot ?
                            " ожидает безопасной активации. Закройте окно обновлений." : " подготовлена к следующему запуску Revit.");
                    baseline = state.Active;
                }
                using (var client = selectedSource.Open(Product, year))
                {
                    var offer = await client.CheckAsync(baseline, token).ConfigureAwait(false);
                    if (offer == null)
                    {
                        using (var tx = store.Open()) return "Новых опубликованных версий нет. " + CleanupAndStatus(tx);
                    }
                    var id = offer.Descriptor;
                    if (id.BootstrapHash != baseline.BootstrapHash)
                        return "Опубликованная версия требует обновления Bootstrap. Нужен отдельный полный установочный пакет.";
                    if (selected == null)
                    {
                        lock (gate) offered = id;
                        return "Доступна версия " + id.Version + ". Нажмите «Установить обновление» для загрузки.";
                    }
                    if (!selected.Equals(id))
                    {
                        lock (gate) offered = id;
                        return "Последний релиз изменился. Повторите проверку и подтвердите новую версию.";
                    }
                    var package = await client.DownloadAsync(offer, Layout, token).ConfigureAwait(false);
                    RequireManifest(package.CopyFile(Layout.AddinPath));
                    token.ThrowIfCancellationRequested();
                    using (var tx = store.Open())
                    {
                        var state = tx.ReadState();
                        if (!state.Active.Equals(baseline) || state.Pending != null || state.Trial != null)
                            return "Состояние установки изменилось. Повторите проверку.";
                        bool hot = CanHot(baseline, id, package.CopyFile(Layout.CorePath), false);
                        token.ThrowIfCancellationRequested();
                        var staged = tx.Stage(package, true, hot);
                        string storage = CleanupAndStatus(tx);
                        return "Версия " + id.Version + " подготовлена. " +
                            (staged.PendingKind == UpdateKind.Hot ? "Ожидает безопасного момента; закройте окно обновлений для активации." :
                                "Будет применена при следующем запуске Revit.") + " " + storage;
                    }
                }
            }
            catch (OperationCanceledException) { return "Проверка отменена."; }
            catch (Exception ex) { Trace.WriteLine("WFAS Update3 stage: " + ex); return "Обновление не подготовлено: " + ex.Message; }
        }

        string CleanupAndStatus(UnifiedVersionStore.Transaction tx)
        {
            try { tx.Cleanup(); }
            catch (Exception ex) { Trace.WriteLine("WFAS Update3 cleanup: " + ex.Message); }
            var usage = tx.MeasureStorage();
            string measured = (usage.MeasuredBytes / 1048576.0).ToString("F2", CultureInfo.InvariantCulture);
            string result = !usage.Complete
                ? "Хранилище: измерено не менее " + measured + " / 50 МиБ; размер полностью не подтверждён."
                : "Хранилище: " + measured + " / 50 МиБ" +
                    (usage.MeasuredBytes > StorageSoftLimitBytes ? "; мягкий лимит превышен, защищённые версии сохранены." : ".");
            var state = tx.ReadState();
            lock (gate)
            {
                storageStatus = result;
                canRollback = state.Previous != null && state.Pending == null && state.Trial == null &&
                    state.Active.Equals(runtimeIdentity);
                previousVersion = state.Previous?.Version.ToString(3) ?? "—";
            }
            return result;
        }

        bool CanHot(UnifiedReleaseDescriptor baseline, UnifiedReleaseDescriptor target, byte[] bytes, bool rollback)
        {
            if (canHot == null || activate == null || activeLoaderPath == null ||
                !baseline.Equals(runtimeIdentity) || baseline.LoaderHash != target.LoaderHash ||
                baseline.DependencyHash != target.DependencyHash || baseline.BootstrapHash != target.BootstrapHash ||
                baseline.Contract != target.Contract || baseline.CoreHash == target.CoreHash ||
                Hash(bytes) != target.CoreHash ||
                Hash(Read(activeLoaderPath, PackageVerifier.MaxEntryBytes)) != baseline.LoaderHash)
                return false;
            return canHot(bytes, baseline.CoreHash, target.Version.ToString(3), rollback);
        }

        void ChooseSource(string mode, string folder)
        {
            lock (gate)
            {
                if (stop.IsCancellationRequested || busy || Volatile.Read(ref rollbackRequested) != 0) return;
                busy = true;
            }
            try
            {
                var candidate = new UnifiedUpdateSource(mode, folder);
                using (var tx = store.Open())
                {
                    var state = tx.ReadState();
                    if (state.Pending != null || state.Trial != null || !state.Active.Equals(runtimeIdentity))
                        throw new InvalidOperationException("Источник нельзя менять во время подготовки или активации версии.");
                    AtomicWrite(sourcePath, candidate.Encode());
                }
                lock (gate) { source = candidate; offered = null; idleNotice = ""; updateStatus = "Источник сохранён."; busy = false; }
                StartCheck(false);
            }
            catch (Exception ex)
            {
                lock (gate) { busy = false; offered = null; updateStatus = "Источник не сохранён: " + ex.Message; }
                Trace.WriteLine(ex);
            }
        }

        string RequestRollback()
        {
            if (stop.IsCancellationRequested) return "Revit завершает работу.";
            lock (gate)
            {
                if (!canRollback || busy || Volatile.Read(ref rollbackRequested) != 0)
                    return "Откат сейчас недоступен.";
            }
            Interlocked.Exchange(ref rollbackRequested, 1);
            return "Откат запрошен. Закройте окно обновлений; операция выполнится в безопасный момент.";
        }

        void OnSafeIdle()
        {
            if (stop.IsCancellationRequested || (window != null && window.IsVisible)) return;
            try
            {
                using (var tx = store.Open())
                {
                    var state = tx.ReadState();
                    if (state.Trial != null || !state.Active.Equals(runtimeIdentity)) return;
                    bool rollback = Interlocked.Exchange(ref rollbackRequested, 0) != 0;
                    if (rollback)
                    {
                        if (state.Pending != null || state.Previous == null)
                        {
                            lock (gate) idleNotice = "Откат недоступен: есть ожидающее обновление или нет предыдущей версии.";
                            return;
                        }
                    }
                    else if (state.Pending == null || state.PendingKind != UpdateKind.Hot) return;

                    var target = rollback ? state.Previous : state.Pending;
                    byte[] bytes;
                    try
                    {
                        if (!Approve(target, tx.VerifiedLoader(target)))
                            throw new InvalidDataException("Целевая версия не подтверждена.");
                        bytes = Read(tx.VerifiedFile(target, Layout.CorePath), PackageVerifier.MaxEntryBytes);
                    }
                    catch (InvalidDataException)
                    {
                        if (!rollback) tx.RejectPending(target);
                        string storage = CleanupAndStatus(tx);
                        lock (gate) idleNotice = "Проверка пакета не пройдена. Текущая версия сохранена. " + storage;
                        return;
                    }
                    catch (BadImageFormatException)
                    {
                        if (!rollback) tx.RejectPending(target);
                        string storage = CleanupAndStatus(tx);
                        lock (gate) idleNotice = "Повреждена сборка обновления. Текущая версия сохранена. " + storage;
                        return;
                    }
                    catch (FileNotFoundException)
                    {
                        if (!rollback) tx.RejectPending(target);
                        string storage = CleanupAndStatus(tx);
                        lock (gate) idleNotice = "Файл обновления отсутствует. Текущая версия сохранена. " + storage;
                        return;
                    }
                    catch (DirectoryNotFoundException)
                    {
                        if (!rollback) tx.RejectPending(target);
                        string storage = CleanupAndStatus(tx);
                        lock (gate) idleNotice = "Каталог обновления отсутствует. Текущая версия сохранена. " + storage;
                        return;
                    }
                    if (!CanHot(state.Active, target, bytes, rollback))
                    {
                        if (rollback)
                        {
                            tx.Rollback(target, true, true, false);
                            string storage = CleanupAndStatus(tx);
                            lock (gate) idleNotice = "Откат подготовлен и будет применён при следующем запуске Revit. " + storage;
                        }
                        else
                        {
                            tx.DeferHot(target);
                            string storage = CleanupAndStatus(tx);
                            lock (gate) idleNotice = "Горячая проверка не пройдена. Версия подготовлена к следующему запуску. " + storage;
                        }
                        return;
                    }
                    if (!rollback) tx.BeginTrial(target, true, true, false, true);
                    hotPins.Add(tx.Pin(target));
                    bool ok = activate(bytes, state.Active.CoreHash, target.Version.ToString(3), rollback, () =>
                    {
                        if (rollback) tx.Rollback(target, true, false, true);
                        else tx.Confirm(target);
                    });
                    if (!ok)
                    {
                        string storage = CleanupAndStatus(tx);
                        lock (gate) idleNotice = "Горячая активация не завершена. Текущая сборка сохранена; требуется перезапуск Revit. " + storage;
                        return;
                    }
                    runtimeIdentity = target;
                    string storageAfterActivation = CleanupAndStatus(tx);
                    lock (gate)
                        idleNotice = (rollback ? "Выполнен горячий откат: " : "Горячее обновление: ") +
                            target.Version + ". Инженерные команды обновлены; фоновые службы сохранены. " + storageAfterActivation;
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine("WFAS Update3 safe idle: " + ex);
                lock (gate) idleNotice = "Update 3.0: " + ex.Message;
            }
        }

        public Result OnStartup(UIControlledApplication app)
        {
            try
            {
                if (host != null) throw new InvalidOperationException("Update 3 Bootstrap already started");
                if (!int.TryParse(app.ControlledApplication.VersionNumber, NumberStyles.None, CultureInfo.InvariantCulture, out year) ||
                    year < 2024 || year > 2027)
                    throw new InvalidDataException("Unsupported Revit year");
                var own = Assembly.GetExecutingAssembly();
                var yearMetadata = own.GetCustomAttributes<AssemblyMetadataAttribute>().Single(x => x.Key == "RevitVersion").Value;
                if (yearMetadata != year.ToString(CultureInfo.InvariantCulture))
                    throw new InvalidDataException("Bootstrap built for a different Revit year");
                installRoot = Path.GetDirectoryName(own.Location);
                manifest = Path.Combine(Path.GetDirectoryName(installRoot), Layout.AddinPath.Replace('/', Path.DirectorySeparatorChar));
                seedDescriptor = Path.Combine(installRoot, "seed-release.txt");
                seedArchive = Path.Combine(installRoot, "seed.zip");
                localRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WFAS");
                store = new UnifiedVersionStore(localRoot, Product, year, Layout);
                string settingsRoot = Path.Combine(localRoot, "Update3", Product, year.ToString(CultureInfo.InvariantCulture));
                sourcePath = Path.Combine(settingsRoot, "source.txt");
                themePath = Path.Combine(settingsRoot, "theme.txt");
                LoadSourceSettings();

                string bootstrapHash = Hash(Read(own.Location, PackageVerifier.MaxEntryBytes));
                InitializeSeed(bootstrapHash);
                host = new UnifiedLoaderHost(new UnifiedBootstrapCoordinator(store, bootstrapHash, Approve));
                AppDomain.CurrentDomain.SetData(ModeKey, true);
                AppDomain.CurrentDomain.SetData(CheckKey, (Action)ShowUpdateWindow);
                AppDomain.CurrentDomain.SetData(IdleKey, (Action)(() => { }));
                AppDomain.CurrentDomain.SetData(RollbackKey, (Func<string>)RequestRollback);

                host.Start((loaderPath, descriptor) =>
                {
                    activeLoaderPath = loaderPath;
                    loaderVersion = AssemblyName.GetAssemblyName(loaderPath).Version.ToString(3);
                    AppDomain.CurrentDomain.SetData(ExpectedCoreKey, descriptor.CoreHash);
                    if (Hash(Read(loaderPath, PackageVerifier.MaxEntryBytes)) != descriptor.LoaderHash)
                        throw new InvalidDataException("Selected Loader changed after package verification");
                    var assembly = LoadExact(loaderPath);
                    var type = assembly.GetType("VKiPT.Utilities.Loader.App", true);
                    if (!typeof(IExternalApplication).IsAssignableFrom(type))
                        throw new InvalidDataException("Selected Loader is not a Revit IExternalApplication");
                    loader = (IExternalApplication)Activator.CreateInstance(type);
                    var get = assembly.GetType("VKiPT.Utilities.Loader.CoreLoader", true)
                        .GetMethod("Get", BindingFlags.Public | BindingFlags.Static);
                    var active = get?.Invoke(null, null) as Assembly;
                    if (active == null || active.GetName().Name != "VKiPT.Utilities.Core" ||
                        active.GetName().Version != ProductAssemblyVersion(descriptor.Version))
                        throw new InvalidDataException("Selected Core identity was not confirmed");
                    if (loader.OnStartup(app) != Result.Succeeded)
                        throw new InvalidOperationException("Product Loader startup failed");
                    loaderStarted = true;
                    runtimeIdentity = descriptor;
                    canHot = AppDomain.CurrentDomain.GetData(CanHotKey) as Func<byte[], string, string, bool, bool>;
                    activate = AppDomain.CurrentDomain.GetData(ActivateKey) as Func<byte[], string, string, bool, Action, bool>;
                    if (canHot == null || activate == null)
                        throw new InvalidOperationException("Loader did not register the Update 3 hot-update contract");
                    AppDomain.CurrentDomain.SetData(IdleKey, (Action)OnSafeIdle);
                });
                CleanupSeed(host.Selected);
                using (var tx = store.Open()) CleanupAndStatus(tx);
                releaseTimer = new System.Threading.Timer(_ => StartCheck(false), null,
                    TimeSpan.FromSeconds(30), TimeSpan.FromHours(6));
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                Trace.WriteLine("WFAS Update3 Bootstrap startup failed: " + ex);
                stop.Cancel();
                releaseTimer?.Dispose();
                if (loaderStarted && loader != null)
                {
                    try
                    {
                        if (loader.OnShutdown(app) == Result.Succeeded)
                        {
                            loaderStarted = false;
                            host?.OnShutdown();
                            host = null;
                        }
                    }
                    catch (Exception shutdown) { Trace.WriteLine("WFAS Update3 partial shutdown: " + shutdown); }
                }
                try { TaskDialog.Show("WFAS Tools — Update 3", ex.Message); } catch { }
                // A failed/partial activation keeps its pin until this Revit process exits.
                return Result.Failed;
            }
        }

        public Result OnShutdown(UIControlledApplication app)
        {
            stop.Cancel();
            releaseTimer?.Dispose();
            try { if (window != null) window.Close(); }
            catch (Exception ex) { Trace.WriteLine(ex); }
            if (loaderStarted && loader != null)
            {
                var result = loader.OnShutdown(app);
                if (result != Result.Succeeded) return result;
                loaderStarted = false;
                host?.OnShutdown();
                host = null;
            }
            AppDomain.CurrentDomain.SetData(CheckKey, null);
            AppDomain.CurrentDomain.SetData(IdleKey, null);
            AppDomain.CurrentDomain.SetData(RollbackKey, null);
            AppDomain.CurrentDomain.SetData(CanHotKey, null);
            AppDomain.CurrentDomain.SetData(ActivateKey, null);
            AppDomain.CurrentDomain.SetData(ExpectedCoreKey, null);
            AppDomain.CurrentDomain.SetData(ModeKey, null);
            return Result.Succeeded;
        }
    }
}