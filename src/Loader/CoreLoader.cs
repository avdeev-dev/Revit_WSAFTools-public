using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using Autodesk.Revit.UI;
using WFAS.HotUpdate;

namespace VKiPT.Utilities.Loader
{
    /// <summary>Stable session services plus a separately loaded, compatible command assembly.</summary>
    internal static class CoreLoader
    {
        public const string CoreFileName = "VKiPT.Utilities.Core.dll";
        const string Resource = "VKiPT.HotContract";
        const string VersionKey = "VKiPT.ActiveCoreVersion";
        static readonly object Gate = new object();
        static Assembly _session, _latest;
        static byte[] _sessionBytes;
        static bool _initialLoadFailed;
#if REVIT2024
        static readonly MetadataWorkerLoaderGate WorkerGate = new MetadataWorkerLoaderGate();
        static byte[] _workerBaseline;
#else
        static HotContractPeGate.Evidence _sessionPe;
#endif
        // Assembly.Load(byte[]) cannot be unloaded independently on every supported runtime.
        // Reuse exact bytes on rollback, and cap new load attempts (including incompatible candidates).
        const int MaxCandidateLoads = 8;
        static int _candidateAttempts;
        static readonly Dictionary<string, Assembly> CompatibleByHash = new Dictionary<string, Assembly>(StringComparer.Ordinal);
        static readonly HashSet<string> RejectedHashes = new HashSet<string>(StringComparer.Ordinal);
        static string _hash, _seenHash;
        static DateTime _stamp;
        static long _size;
        static string _notice = "";
        static readonly HashSet<string> HotCommands = new HashSet<string>(StringComparer.Ordinal)
        {
            "VKiPT.Utilities.AbCeilingCommand",
            "VKiPT.Utilities.Align3DCommand",
            "VKiPT.Utilities.AlignPlanCommand",
            "VKiPT.Utilities.AlignRotationCommand",
            "VKiPT.Utilities.AutoDimCommand",
            "VKiPT.Utilities.AutoTagCommand",
            "VKiPT.Utilities.DocumentationAuditCommand",
            "VKiPT.Utilities.BoxCorrectCommand",
            "VKiPT.Utilities.BoxCorrectSettingsCommand",
            "VKiPT.Utilities.ClearHeightCommand",
            "VKiPT.Utilities.ClearMarksCommand",
            "VKiPT.Utilities.CopyInsertCommand",
            "VKiPT.Utilities.FamilyParamCommand",
            "VKiPT.Utilities.FindSelectedCommand",
            "VKiPT.Utilities.FishCommand",
            "VKiPT.Utilities.LowHeightCommand",
            "VKiPT.Utilities.ModelAnglesCommand",
            "VKiPT.Utilities.OffsetCopyCommand",
            "VKiPT.Utilities.OpeningCheckCommand",
            "VKiPT.Utilities.OpeningCommand",
            "VKiPT.Utilities.PipeSpacingCommand",
            "VKiPT.Utilities.GwsLength.GwsLengthCommand",
            "VKiPT.Utilities.PlanRegionTestCommand",
            "VKiPT.Utilities.RenameViewsCommand",
            "VKiPT.Utilities.RiserNumberingCommand",
            "VKiPT.Utilities.RotateAxisCommand",
            "VKiPT.Utilities.SectionCommand",
            "VKiPT.Utilities.SystemLegendCommand",
            "VKiPT.Utilities.TagAlignRowCommand",
            "VKiPT.Utilities.TagAlignSettingsCommand",
            "VKiPT.Utilities.TagAlignStackCommand",
            "VKiPT.Utilities.TagAlignTogetherCommand",
            "VKiPT.Utilities.TagAlignUpdateCommand",
            "VKiPT.Utilities.VfCommand",
            "VKiPT.Utilities.VfPreset10Command",
            "VKiPT.Utilities.VfPreset1Command",
            "VKiPT.Utilities.VfPreset2Command",
            "VKiPT.Utilities.VfPreset3Command",
            "VKiPT.Utilities.VfPreset4Command",
            "VKiPT.Utilities.VfPreset5Command",
            "VKiPT.Utilities.VfPreset6Command",
            "VKiPT.Utilities.VfPreset7Command",
            "VKiPT.Utilities.VfPreset8Command",
            "VKiPT.Utilities.VfPreset9Command",
            "VKiPT.Utilities.ViewsToSheetCommand",
        };

        public static int LoadCount { get; private set; }
        public static bool ReloadedLastTime { get; private set; }
        public static string Notice => _notice;
        public static string SessionVersion { get { lock(Gate) { Get(); return VersionOf(_session); } } }
        public static string CorePath => Path.Combine(Path.GetDirectoryName(typeof(CoreLoader).Assembly.Location) ?? "", CoreFileName);

        // All application-level event handlers and long-lived panels stay on this assembly.
        public static Assembly Get()
        {
            lock (Gate)
            {
                if (_session != null) return _session;
                bool versioned = Update2Boundary.Active;
                if (_initialLoadFailed || (!versioned && !MatchesUnified(typeof(CoreLoader).Assembly)))
                    throw new InvalidOperationException("Несовместимый контракт загрузчика. Требуется полная установка.");
                var bytes = ReadWithRetry(CorePath);
                if (versioned)
                {
                    var expected = AppDomain.CurrentDomain.GetData("VKiPT.Update2.ExpectedCoreHash") as string;
                    if (string.IsNullOrEmpty(expected) || !string.Equals(Hash(bytes), expected, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Update 3.0: ядро изменилось после проверки пакета.");
                }
                Assembly initial;
                try
                {
                    initial = Assembly.Load(bytes);
                    if (initial.GetName().Name != "VKiPT.Utilities.Core")
                        throw new InvalidDataException("Неверная идентичность сборки ядра.");
                    if (versioned)
                    {
                        if (!VersionedCompatible(initial))
                            throw new InvalidDataException("Набор команд ядра несовместим с загрузчиком.");
                    }
                    else
                    {
                        string contract = Contract(typeof(CoreLoader).Assembly);
                        if (!MatchesUnified(initial) || string.IsNullOrEmpty(contract) || Contract(initial) != contract)
                            throw new InvalidDataException("Несовместимый контракт установленного ядра.");
#if !REVIT2024
                        _sessionPe = HotContractPeGate.InspectCore(bytes, "WFAS_Tools", LoaderYear, contract, null, null);
#endif
                    }
                }
                catch { _initialLoadFailed = true; throw; }
                _session = _latest = initial;
                _sessionBytes = bytes;
#if REVIT2024
                _workerBaseline = bytes;
#endif
                _hash = _seenHash = Hash(bytes);
                CompatibleByHash[_hash] = _session;
                RememberFile();
                LoadCount = 1;
                SetActiveVersion();
                return _session;
            }
        }

        public static Assembly ForCommand(string target)
        {
            lock (Gate)
            {
                Get();
                Refresh();
                return HotCommands.Contains(target) ? _latest : _session;
            }
        }

        static void RememberFile()
        {
            var f = new FileInfo(CorePath);
            _stamp = f.LastWriteTimeUtc;
            _size = f.Length;
        }

        static string Contract(Assembly a)
        {
            using (var stream = a.GetManifestResourceStream(Resource))
            {
                if (stream == null) return null;
                using (var reader = new StreamReader(stream))
                {
                    var rows = reader.ReadToEnd().Split(new[] {'\r', '\n'}, StringSplitOptions.RemoveEmptyEntries)
                        .Select(x => x.Trim().Replace('\\', '/')).Where(x => x.Length > 0).OrderBy(x => x, StringComparer.Ordinal).ToArray();
                    if (rows.Length < 10 || rows.Distinct(StringComparer.Ordinal).Count() != rows.Length) return null;
                    return string.Join("\n", rows);
                }
            }
        }

        static string VersionOf(Assembly a) => a.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? a.GetName().Version.ToString();
        static void SetActiveVersion() => AppDomain.CurrentDomain.SetData(VersionKey, VersionOf(_latest));
        static string Hash(byte[] bytes)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
        }
        static string LoaderYear => typeof(CoreLoader).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a=>a.Key=="RevitVersion")?.Value;
        static bool MatchesUnified(Assembly assembly) =>
            HotContractRuntimeGate.MatchesAssembly(assembly,"WFAS_Tools",LoaderYear);
        static bool SessionCompatible() =>
            Update2Boundary.Active
                ? _session != null && _latest != null && _sessionBytes != null
                : MatchesUnified(typeof(CoreLoader).Assembly) && MatchesUnified(_session) && MatchesUnified(_latest);

        static bool VersionedCompatible(Assembly candidate)
        {
            if (candidate == null || candidate.GetName().Name != "VKiPT.Utilities.Core") return false;
            foreach (string name in HotCommands)
            {
                var t = candidate.GetType(name, false);
                if (t == null || t.IsAbstract || !typeof(IExternalCommand).IsAssignableFrom(t) || t.GetConstructor(Type.EmptyTypes) == null)
                    return false;
            }
            return true;
        }

        static bool Compatible(Assembly candidate)
        {
            if (Update2Boundary.Active) return VersionedCompatible(candidate);
            if (!SessionCompatible() || !MatchesUnified(candidate) ||
                !HotContractRuntimeGate.SameDirectReferences(_session, candidate)) return false;
            string contract = Contract(typeof(CoreLoader).Assembly);
            if (string.IsNullOrEmpty(contract) || Contract(_session) != contract || Contract(candidate) != contract) return false;
            if (candidate.GetName().Name != "VKiPT.Utilities.Core") return false;
            string year = typeof(CoreLoader).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "RevitVersion")?.Value;
            if (string.IsNullOrEmpty(year) || candidate.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "RevitVersion")?.Value != year) return false;
            foreach (string name in HotCommands)
            {
                var t = candidate.GetType(name, false);
                if (t == null || t.IsAbstract || !typeof(IExternalCommand).IsAssignableFrom(t) || t.GetConstructor(Type.EmptyTypes) == null) return false;
            }
            return true;
        }

        // Signed public candidate only. Caller must use the accepted idle/single
        // writer boundary and retain proof through installation/rollback.
        // No legacy queue publication and no Assembly.Load in this method.
        internal static byte[] PreparePublicHot(string zip,string tag,string commit,ReleaseChannel installedChannel)
        {
            lock(Gate)
            {
                if(_latest==null||!SessionCompatible())throw new InvalidDataException("No compatible active session.");
                string year=LoaderYear;
                var current=_latest.GetName().Version;
                var package=PublicSignedReceiver.Receive(zip,PublicProduct.Tools,year,installedChannel,tag,commit,current);
                var bytes=PublicHotPackageEvidence.Prepare(package,PublicProduct.Tools,year,installedChannel,typeof(CoreLoader).Assembly.Location);
#if REVIT2024
                if(_workerBaseline==null)throw new InvalidDataException("Missing active baseline.");
                var evidence=WorkerGate.Require("WFAS_Tools",typeof(CoreLoader).Assembly.Location,_workerBaseline,bytes,1);
#else
                if(_sessionPe==null)throw new InvalidDataException("Missing active baseline.");
                var evidence=HotContractPeGate.InspectCore(bytes,"WFAS_Tools",year,Contract(typeof(CoreLoader).Assembly),_sessionPe,current);
#endif
                if(evidence.Version!=new Version(package.Version.ToString(3)+".0")||evidence.Version<=current)
                    throw new InvalidDataException("Signed release/core version mismatch.");
                return bytes;
            }
        }

        static Assembly Candidate(byte[] bytes, string hash, Version minimumExclusive = null, bool simpleApproved = false)
        {
            if (!SessionCompatible())
            {
                _notice = "Несовместимый контракт текущего сеанса. Требуется полная установка.";
                return null;
            }
            if (CompatibleByHash.TryGetValue(hash, out var known))
            {
                // Even the initial session assembly must satisfy the same contract on rollback.
                if (Compatible(known) && (minimumExclusive == null || known.GetName().Version > minimumExclusive)) return known;
                _notice = "Несовместимая сборка. Требуется полная установка и перезапуск Revit.";
                return null;
            }
            if(!simpleApproved)
            {
#if REVIT2024
            try
            {
                if (_workerBaseline == null) throw new InvalidDataException("Нет исходных байтов ядра.");
                var evidence = WorkerGate.Require("WFAS_Tools",typeof(CoreLoader).Assembly.Location,_workerBaseline,bytes,(byte)(minimumExclusive==null?2:1));
                if (minimumExclusive!=null && evidence.Version<=minimumExclusive) throw new InvalidDataException("Версия не новее активной.");
            }
            catch (MetadataWorkerPendingException) { throw; }
            catch (Exception) { _notice="MetadataWorker: предварительная проверка не пройдена. Требуется полная установка."; return null; }
#else
            try
            {
                if (_sessionPe == null) throw new InvalidDataException("Нет метаданных исходного ядра.");
                HotContractPeGate.InspectCore(bytes,"WFAS_Tools",LoaderYear,Contract(typeof(CoreLoader).Assembly),_sessionPe,minimumExclusive);
            }
            catch (Exception)
            {
                _notice = "Предварительная проверка метаданных ядра не пройдена. Требуется полная установка.";
                return null;
            }
#endif
            }
            if (RejectedHashes.Contains(hash))
            {
                _notice = "Несовместимая или ранее отклонённая сборка. Требуется перезапуск Revit.";
                return null;
            }
            if (_candidateAttempts >= MaxCandidateLoads)
            {
                _notice = "Достигнут лимит новых загрузок ядра за сеанс. Закройте Revit для полной установки.";
                return null;
            }
            _candidateAttempts++;
            try
            {
                var candidate = Assembly.Load(bytes);
                LoadCount++;
                if (Compatible(candidate)) { CompatibleByHash[hash] = candidate; return candidate; }
                RejectedHashes.Add(hash);
                _notice = "Несовместимая сборка. Требуется полная установка и перезапуск Revit.";
                return null;
            }
            catch
            {
                RejectedHashes.Add(hash);
                throw;
            }
        }

        // Versioned route never replaces the session's core file. Metadata
        // inspection is safe off the Revit thread; actual activation is idle-only.
        // Update3 Bootstrap verifies package hashes, product/year and assembly identity.
        // This gate deliberately avoids PE metadata readers and external worker processes.
        internal static bool VersionedCanHot(byte[] bytes, string activeHash, string targetVersion, bool rollback)
        {
            lock (Gate)
            {
                if (!Update2Boundary.Active || _latest == null || _sessionBytes == null ||
                    !string.Equals(_hash, activeHash, StringComparison.OrdinalIgnoreCase))
                    return false;
                try
                {
                    if (bytes == null || bytes.Length <= 0 || bytes.Length > 64 * 1024 * 1024) return false;
                    string hash = Hash(bytes);
                    if (hash == _hash || RejectedHashes.Contains(hash) ||
                        (!CompatibleByHash.ContainsKey(hash) && _candidateAttempts >= MaxCandidateLoads))
                        return false;
                    var version = Version.Parse(targetVersion + ".0");
                    var current = _latest.GetName().Version;
                    if (rollback ? version >= current : version <= current) return false;
                    return true;
                }
                catch (Exception ex)
                {
                    _notice = "Update 3.0: " + ex.Message;
                    return false;
                }
            }
        }

        // Persist acceptance before publishing the prepared command assembly.
        // If candidate construction or persistence fails, _latest is unchanged.
        // The caller keeps its version pin even when construction fails.
        internal static bool VersionedActivate(byte[] bytes,string activeHash,string targetVersion,bool rollback,Action persist)
        {
            lock(Gate){
                if(persist==null||!VersionedCanHot(bytes,activeHash,targetVersion,rollback))return false;
                string hash=Hash(bytes);
                var candidate=Candidate(bytes,hash,rollback?null:_latest.GetName().Version,true);
                if(candidate==null||candidate.GetName().Version!=Version.Parse(targetVersion+".0")||!Compatible(candidate))return false;
                string version=VersionOf(candidate);
                persist();
                _latest=candidate;_sessionBytes=bytes;_hash=_seenHash=hash;
#if REVIT2024
                _workerBaseline=bytes;
#endif
                ReloadedLastTime=true;
                _notice="Update 2.0: инженерные команды используют "+version+"; сеансовые службы не перезапущены.";
                try{AppDomain.CurrentDomain.SetData(VersionKey,version);}catch(Exception ex){System.Diagnostics.Trace.WriteLine(ex);}
                return true;
            }
        }

        static void Activate(Assembly candidate, string hash, byte[] bytes)
        {
            if (!Compatible(candidate)) throw new InvalidOperationException("Несовместимый контракт активации.");
            _latest = candidate;
#if REVIT2024
            _workerBaseline = bytes;
#endif
            _sessionBytes = bytes;
            _hash = _seenHash = hash;
            ReloadedLastTime = true;
            _notice = "Совместимое обновление: инженерные команды используют новую сборку; фоновые службы не перезапускались.";
            SetActiveVersion();
        }

        // Another Revit instance may have installed a compatible update. Refresh only on a new file.
        static void Refresh()
        {
            ReloadedLastTime = false;
            if(Update2Boundary.Active)return;
            try
            {
                var f = new FileInfo(CorePath);
                if (!f.Exists || (f.LastWriteTimeUtc == _stamp && f.Length == _size)) return;
                byte[] bytes = ReadWithRetry(CorePath);
                // Remember the observed state, not a later file state that may have changed during the read.
                _stamp = f.LastWriteTimeUtc; _size = f.Length;
                string hash = Hash(bytes);
                if (hash == _hash) { _seenHash = hash; return; }
                if (hash == _seenHash) return;
                _seenHash = hash;
                var candidate = Candidate(bytes, hash);
                if (candidate == null) return;
                Activate(candidate, hash, bytes);
            }
            #if REVIT2024
            catch (MetadataWorkerPendingException ex) { _seenHash=_hash; _stamp=DateTime.MinValue; _notice=ex.Message; }
#endif
            catch (Exception ex) { _notice = "Не удалось подхватить ядро: " + ex.Message; }
        }

        // Invoked by the verified-package updater through reflection. Null means full install is needed.
        // No loader, manifest or configuration files are overwritten in the hot path.
        public static string InstallCompatible(string staged, string expectedHash, string year)
            => Install(staged,expectedHash,year,false);

        public static string InstallQueuedCompatible(string staged,string expectedHash,string year)
            => Install(staged,expectedHash,year,true);

        public static string InstallQueuedSimpleCompatible(string staged,string expectedHash,string year,
            string requestId,string channel,string packageHash,string versionText)
            => Install(staged,expectedHash,year,true,requestId,channel,packageHash,versionText);

        static string Install(string staged,string expectedHash,string year,bool queued,
            string requestId=null,string channel=null,string packageHash=null,string versionText=null)
        {
            lock (Gate)
            {
                if(Update2Boundary.Active)return null;
                Get(); Refresh();
                string loaderYear = typeof(CoreLoader).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                    .FirstOrDefault(a => a.Key == "RevitVersion")?.Value;
                if (year != loaderYear) return null;
                string src = Path.Combine(staged, "WFAS_Tools");
                string pd = Path.GetDirectoryName(CorePath);
                string addin = Path.Combine(Path.GetDirectoryName(pd), "WFAS_Tools.addin");
                // Legacy configs are no longer read or distributed. Never modify them here.
                // Contract equality below still rejects incompatible loader/core changes.
                if (!SameFile(Path.Combine(staged, "WFAS_Tools.addin"), addin) ||
                    !SameFile(Path.Combine(src, "VKiPT.Utilities.dll"), typeof(CoreLoader).Assembly.Location)) return null;
                byte[] bytes = ReadWithRetry(Path.Combine(src, CoreFileName));
                string hash = Hash(bytes);
                if (!string.Equals(hash, expectedHash, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Контрольная сумма ядра изменилась.");
                bool simpleApproved=false;
                if(queued&&!string.IsNullOrEmpty(requestId))
                {
                    Version requested;
                    if(string.IsNullOrEmpty(channel)||string.IsNullOrEmpty(packageHash)||string.IsNullOrEmpty(versionText)||
                        !Version.TryParse(versionText+".0",out requested)||requested.ToString(3)!=versionText||_sessionBytes==null)
                        throw new InvalidDataException("Simple request context is incomplete.");
                    string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WFAS_Tools","HotUpdate",year);
                    var approval=SimpleApprovalStore.Read(root,requestId);
                    byte[] loaderBytes=ReadWithRetry(typeof(CoreLoader).Assembly.Location);
                    approval.Require("WFAS_Tools",year,channel,requestId,packageHash,"upgrade",
                        _latest.GetName().Version,requested,loaderBytes,_sessionBytes,bytes);
                    simpleApproved=true;
                }
                else
                {
                    try { MetadataWorkerPackage.RequireSameWorker(staged,Path.GetDirectoryName(pd),"WFAS_Tools",year); }
                    catch (InvalidDataException) { return null; }
                }
                if (hash == _hash) return "Эта сборка ядра уже активна; перезапуск не требуется.";
                var candidate = Candidate(bytes, hash, queued ? _latest.GetName().Version : null, simpleApproved);
                if (candidate == null) return null;
                if(queued&&!HotUpdateRequest.Newer(candidate.GetName().Version,_latest.GetName().Version))
                    throw new InvalidDataException("Версия ядра не новее активной.");
                return SwitchCore(candidate, bytes, hash, year, false);
            }
        }

        public static string RollbackCompatible(string snapshot, string year)
        {
            lock (Gate)
            {
                if(Update2Boundary.Active)return null;
                Get(); Refresh();
                string loaderYear = typeof(CoreLoader).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                    .FirstOrDefault(a => a.Key == "RevitVersion")?.Value;
                if (year != loaderYear) return null;
                using (VersionSnapshots.Lock(year))
                {
                    var manifest = VersionSnapshots.Verify(snapshot, year);
                    string dest = VersionSnapshots.Dest(year);
                    if (!string.Equals(Path.GetFullPath(Path.Combine(dest, VersionSnapshots.Core)), Path.GetFullPath(CorePath), StringComparison.OrdinalIgnoreCase)) return null;
                    foreach (string n in VersionSnapshots.Targets.Where(n => n != VersionSnapshots.Core && !n.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)))
                    {
                        string p = Path.Combine(dest, n);
                        if (manifest[n] == "ABSENT" ? File.Exists(p) : !SameFile(p, Path.Combine(snapshot,n))) return null;
                    }
                    byte[] bytes = ReadWithRetry(Path.Combine(snapshot,VersionSnapshots.Core));
                    string hash = Hash(bytes);
                    if (hash != manifest[VersionSnapshots.Core]) throw new IOException("Контрольная сумма ядра изменилась.");
                    if (hash == _hash) return "Эта сборка уже активна.";
                    // Snapshot is locally created and fully hash-verified above; it must not require MetadataWorker on Revit 2024.
                    var candidate = Candidate(bytes, hash, null, true);
                    if (candidate == null) return null;
                    return SwitchCore(candidate, bytes, hash, year, true);
                }
            }
        }

        static string SwitchCore(Assembly candidate, byte[] bytes, string hash, string year, bool rollback)
        {
            // Rollback holds the lock from verification through replacement.
            using (rollback ? null : VersionSnapshots.Lock(year))
            {
                if (!string.Equals(Path.GetFullPath(Path.Combine(VersionSnapshots.Dest(year), VersionSnapshots.Core)), Path.GetFullPath(CorePath), StringComparison.OrdinalIgnoreCase)) throw new IOException("Нестандартная папка установки; требуется полная установка.");
                if (Hash(ReadWithRetry(CorePath)) != _hash) throw new IOException("Ядро изменилось другим процессом.");
                string snap = VersionSnapshots.Create(year);
                if (snap == null) throw new IOException("Не удалось создать резервную копию.");
                string temp = CorePath + ".new." + Guid.NewGuid().ToString("N");
                try
                {
                    WriteNew(temp, bytes);
                    Replace(temp, CorePath);
                    try { Activate(candidate, hash, bytes); }
                    catch
                    {
                        try { WriteNew(temp, ReadWithRetry(Path.Combine(snap,VersionSnapshots.Core))); Replace(temp,CorePath); Refresh(); }
                        catch(Exception ex) { throw new IOException("Не удалось вернуть ядро. Закройте Revit. Копия: " + snap,ex); }
                        throw;
                    }
                    try { RememberFile(); } catch { }
                }
                finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
                VersionSnapshots.Log(year, (rollback ? "Горячий откат " : "Горячее обновление ") + VersionOf(candidate) + " | " + snap);
                VersionSnapshots.Prune(year, snap);
                return "Активна версия " + VersionOf(candidate) + ". Перезапуск Revit не требуется для совместимых команд.\nРезервная копия: " + snap;
            }
        }

        static bool SameFile(string a, string b) => File.Exists(a) && File.Exists(b) && Hash(ReadWithRetry(a)) == Hash(ReadWithRetry(b));
        static void CopyTree(string from, string to)
        {
            if ((File.GetAttributes(from) & FileAttributes.ReparsePoint) != 0) throw new IOException("Недопустимая ссылка в установленной папке.");
            Directory.CreateDirectory(to);
            foreach (string f in Directory.GetFiles(from))
            {
                if ((File.GetAttributes(f) & FileAttributes.ReparsePoint) != 0) throw new IOException("Недопустимая ссылка в установленной папке.");
                File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
            }
            foreach (string d in Directory.GetDirectories(from)) CopyTree(d, Path.Combine(to, Path.GetFileName(d)));
        }
        static void WriteNew(string file, byte[] bytes)
        {
            using (var s = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { s.Write(bytes, 0, bytes.Length); s.Flush(true); }
        }
        static void Replace(string source, string target)
        {
            for (int i = 0; ; i++)
            {
                try { File.Replace(source, target, null); return; }
                catch (IOException) when (i < 5) { Thread.Sleep(100); }
            }
        }
        static byte[] ReadWithRetry(string path)
        {
            for (int i = 0; ; i++)
            {
                try
                {
                    using (var input = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
                    {
                        if (input.Length<=0 || input.Length>64L*1024*1024) throw new InvalidDataException("Недопустимый размер файла ядра или загрузчика.");
                        var bytes=new byte[(int)input.Length]; int offset=0;
                        while(offset<bytes.Length){int n=input.Read(bytes,offset,bytes.Length-offset);if(n==0)throw new EndOfStreamException();offset+=n;}
                        if(input.ReadByte()!=-1)throw new IOException("Файл изменился при чтении.");
                        return bytes;
                    }
                }
                catch (IOException) when (i < 10) { Thread.Sleep(100); }
            }
        }
        public static string CoreVersion()
        {
            lock (Gate)
            {
                try
                {
                    Get(); Refresh();
                    var t = _latest.GetType("VKiPT.Utilities.VersionInfo");
                    return t?.GetProperty("Display")?.GetValue(null) as string ?? VersionOf(_latest);
                }
                catch (Exception ex) { return "ошибка: " + ex.Message; }
            }
        }
    }
}
