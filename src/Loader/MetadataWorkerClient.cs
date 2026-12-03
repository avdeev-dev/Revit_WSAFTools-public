#if REVIT2024 || WFAS_METADATA_CLIENT_TEST
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WFAS.HotUpdate
{
    // Diagnostic transport only. No queue consumer or Assembly.Load caller.
    // Pins must come from an independently accepted build, not the worker directory.
    internal static class MetadataWorkerClient
    {
        internal const string Executable = "WFAS.MetadataWorker.exe";
        internal const string Folder = "MetadataWorker";
        const int MaxDll = 64 * 1024 * 1024;
        const int MaxFiles = 32;
        const long MaxClosure = 128L * 1024 * 1024;
        const int TimeoutMs = 30000;
        const int MaxResponse = 512;
        static readonly byte[] Magic = Encoding.ASCII.GetBytes("WFASPE1\n");

        internal sealed class Result
        {
            internal readonly string LoaderHash, BaselineHash, CandidateHash;
            internal readonly Version Version;
            internal Result(string loader,string baseline,string candidate,Version version)
            { LoaderHash=loader; BaselineHash=baseline; CandidateHash=candidate; Version=version; }
            // Caller must still check exact private bytes and current active session before loading.
            internal bool MatchesCandidate(byte[] bytes) => CandidateHash == Hash(bytes);
        }

        internal static string Hash(byte[] bytes)
        {
            if(bytes==null || bytes.Length==0 || bytes.Length>MaxDll)throw new InvalidDataException("Invalid input size.");
            using(var sha=SHA256.Create())return Hex(sha.ComputeHash(bytes));
        }
        static string Hex(byte[] value) => BitConverter.ToString(value).Replace("-","");
        static bool Digest(string value) => value!=null && Regex.IsMatch(value,@"\A[0-9A-Fa-f]{64}\z");

        static void ValidateInput(byte product,byte mode,byte[] loader,byte[] baseline,byte[] candidate)
        {
            if((product!=1&&product!=2)||mode>2||loader==null||baseline==null||candidate==null||
                loader.Length==0||loader.Length>MaxDll||candidate.Length==0||candidate.Length>MaxDll||
                baseline.Length>MaxDll||(mode==0)!=(baseline.Length==0))
                throw new InvalidDataException("Invalid worker input.");
        }

        internal static void WriteRequest(Stream output,byte product,byte mode,byte[] loader,byte[] baseline,byte[] candidate)
        {
            ValidateInput(product,mode,loader,baseline,candidate);
            using(var w=new BinaryWriter(output,Encoding.ASCII,true))
            {
                w.Write(Magic);w.Write(product);w.Write(mode);
                foreach(var frame in new[]{loader,baseline,candidate}){w.Write(frame.Length);w.Write(frame);}
                w.Flush();
            }
        }

        internal static Result ParseResponse(byte[] stdout,byte[] stderr,int exitCode,string loader,string baseline,string candidate)
        {
            if(exitCode!=0||stderr==null||stderr.Length!=0||stdout==null||stdout.Length==0||stdout.Length>MaxResponse||
                !Digest(loader)||!Digest(candidate)||(baseline!="-"&&!Digest(baseline))||
                stdout.Any(x=>x>127))throw new InvalidDataException("Worker rejected or returned invalid output.");
            string line=Encoding.ASCII.GetString(stdout);
            if(!Regex.IsMatch(line,@"\AWFASPE1 OK [0-9A-F]{64} (?:-|[0-9A-F]{64}) [0-9A-F]{64} [0-9]+\.[0-9]+\.[0-9]+\.0\r?\n\z"))
                throw new InvalidDataException("Invalid worker response.");
            var fields=line.TrimEnd('\r','\n').Split(' ');
            Version version;
            if(fields[2]!=loader||fields[3]!=baseline||fields[4]!=candidate||
                !Version.TryParse(fields[5],out version)||version.Revision!=0||
                version<=new Version(0,0,0,0)||version.ToString(4)!=fields[5])
                throw new InvalidDataException("Worker evidence mismatch.");
            return new Result(loader,baseline,candidate,version);
        }

        static void Ordinary(string path)
        {
            for(string p=Path.GetFullPath(path);!string.IsNullOrEmpty(p);p=Path.GetDirectoryName(p))
                if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)
                    throw new InvalidDataException("Worker reparse point.");
        }

        static bool AllowedName(string name)
        {
            return name!=null && Regex.IsMatch(name,@"\A[A-Za-z0-9][A-Za-z0-9_.-]{0,100}\z") &&
                !Regex.IsMatch(name,@"\A(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|\z)",RegexOptions.IgnoreCase) &&
                (name==Executable||name==Executable+".config"||name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase));
        }

        // Hold normal Windows file read-sharing locks until process exit.
        // This is not a security boundary against a hostile same-user process or administrator.
        internal sealed class VerifiedClosure : IDisposable
        {
            readonly List<FileStream> held=new List<FileStream>();
            internal void Add(FileStream stream){held.Add(stream);}
            public void Dispose(){foreach(var f in held)f.Dispose();held.Clear();}
        }

        internal static VerifiedClosure OpenClosure(string directory,IDictionary<string,string> approved)
        {
            if(approved==null||approved.Count<2||approved.Count>MaxFiles)
                throw new InvalidDataException("No accepted worker closure.");
            var pins=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var pair in approved)
            {
                if(!AllowedName(pair.Key)||!Digest(pair.Value)||pins.ContainsKey(pair.Key))
                    throw new InvalidDataException("Invalid approved worker file.");
                pins.Add(pair.Key,pair.Value.ToUpperInvariant());
            }
            if(!pins.ContainsKey(Executable)||!pins.ContainsKey(Executable+".config"))
                throw new InvalidDataException("Worker executable or config not approved.");
            Ordinary(directory);
            var held=new VerifiedClosure();
            try
            {
                var entries=Directory.EnumerateFileSystemEntries(directory).Take(MaxFiles+1).ToArray();
                if(entries.Length!=pins.Count)throw new InvalidDataException("Unexpected worker closure.");
                long total=0;
                foreach(string file in entries)
                {
                    string name=Path.GetFileName(file),expected;
                    if(!pins.TryGetValue(name,out expected)||!AllowedName(name)||Directory.Exists(file))
                        throw new InvalidDataException("Unexpected worker file.");
                    Ordinary(file);
                    var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
                    held.Add(stream);
                    if(stream.Length<=0||stream.Length>MaxDll||stream.Length>MaxClosure-total)
                        throw new InvalidDataException("Worker closure size.");
                    total+=stream.Length;
                    using(var sha=SHA256.Create())
                        if(Hex(sha.ComputeHash(stream))!=expected)throw new InvalidDataException("Worker file hash mismatch.");
                    pins.Remove(name);
                }
                if(pins.Count!=0)throw new InvalidDataException("Missing worker file.");
                return held;
            }
            catch{held.Dispose();throw;}
        }

        static byte[] ReadOutput(Stream input)
        {
            using(var output=new MemoryStream())
            {
                var buffer=new byte[128];int n;
                while((n=input.Read(buffer,0,buffer.Length))>0)
                {
                    if(output.Length+n>MaxResponse)throw new InvalidDataException("Worker output limit.");
                    output.Write(buffer,0,n);
                }
                return output.ToArray();
            }
        }

        // No production trust pins provisioned. No caller wired to a live loader.
        // Inputs must be caller-owned private bytes, retained through verification and load.
        // baseline must be actual previously activated bytes, not a reread from disk.
        internal static Task<Result> InspectAsync(string installedLoaderPath,IDictionary<string,string> approvedClosure,
            byte product,byte mode,byte[] loader,byte[] baseline,byte[] candidate,CancellationToken cancel)
        {
            return Task.Run(()=>Inspect(installedLoaderPath,approvedClosure,product,mode,loader,baseline,candidate,cancel),cancel);
        }

        static Result Inspect(string installedLoaderPath,IDictionary<string,string> approvedClosure,
            byte product,byte mode,byte[] loader,byte[] baseline,byte[] candidate,CancellationToken cancel)
        {
            ValidateInput(product,mode,loader,baseline,candidate);
            cancel.ThrowIfCancellationRequested();
            if(Environment.OSVersion.Platform!=PlatformID.Win32NT||!Path.IsPathRooted(installedLoaderPath))
                throw new InvalidDataException("Worker requires an absolute Windows installation path.");
            string path=Path.GetFullPath(installedLoaderPath);
            if(!string.Equals(path,installedLoaderPath,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Loader location must be canonical.");
            string expected=product==1?"VKiPT.Utilities.dll":"PBCord.Loader.dll";
            string productFolder=product==1?"VKiPT_Utilities":"PBCord";
            string parent=Path.GetDirectoryName(path);
            if(Path.GetFileName(path)!=expected||Path.GetFileName(parent)!=productFolder||
                new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Fixed)
                throw new InvalidDataException("Unexpected loader location.");
            Ordinary(path);
            string directory=Path.Combine(parent,Folder);
            string loaderHash=Hash(loader),baselineHash=baseline.Length==0?"-":Hash(baseline),candidateHash=Hash(candidate);
            using(var closure=OpenClosure(directory,approvedClosure))
            using(var process=new Process())
            {
                var start=new ProcessStartInfo {
                    FileName=Path.Combine(directory,Executable),WorkingDirectory=directory,
                    UseShellExecute=false,CreateNoWindow=true,
                    RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true
                };
                // No inherited CLR profiler/startup-hook variables or arbitrary PATH.
                // CLR registry and hostile same-user changes still require environment acceptance.
                start.EnvironmentVariables.Clear();
                string windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                if(string.IsNullOrEmpty(windows))throw new InvalidDataException("Windows directory unavailable.");
                start.EnvironmentVariables["SystemRoot"]=windows;
                start.EnvironmentVariables["WINDIR"]=windows;
                start.EnvironmentVariables["PATH"]=Environment.SystemDirectory;
                process.StartInfo=start;
                cancel.ThrowIfCancellationRequested();
                var clock=Stopwatch.StartNew();
                if(!process.Start())throw new InvalidDataException("Worker did not start.");
                Task[] tasks=null;
                try
                {
                    // Drain both outputs concurrently with bounded binary input. No ReadToEnd.
                    var input=process.StandardInput.BaseStream;
                    var output=process.StandardOutput.BaseStream;
                    var error=process.StandardError.BaseStream;
                    var write=Task.Run(()=>{using(input)WriteRequest(input,product,mode,loader,baseline,candidate);});
                    var read=Task.Run(()=>ReadOutput(output));
                    var err=Task.Run(()=>ReadOutput(error));
                    var exit=Task.Run(()=>process.WaitForExit());
                    tasks=new Task[]{write,read,err,exit};
                    int remaining=(int)Math.Max(0,TimeoutMs-clock.ElapsedMilliseconds);
                    if(!Task.WaitAll(tasks,remaining,cancel))throw new TimeoutException("Metadata worker deadline.");
                    cancel.ThrowIfCancellationRequested();
                    var result=ParseResponse(read.Result,err.Result,process.ExitCode,loaderHash,baselineHash,candidateHash);
                    if(Hash(loader)!=loaderHash||(baseline.Length!=0&&Hash(baseline)!=baselineHash)||!result.MatchesCandidate(candidate))
                        throw new InvalidDataException("Worker input changed.");
                    return result;
                }
                finally
                {
                    // Bounded cleanup, including cancellation or malformed/oversize output.
                    // Failed termination is not reported as successful inspection.
                    try
                    {
                        if(!process.HasExited)
                        {
                            process.Kill();
                            if(!process.WaitForExit(2000))throw new InvalidOperationException("Worker termination not confirmed.");
                        }
                    }
                    finally
                    {
                        if(tasks!=null)Task.WhenAll(tasks).ContinueWith(t=>{var ignored=t.Exception;},
                            CancellationToken.None,TaskContinuationOptions.OnlyOnFaulted|TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
                    }
                }
            }
        }
    }
}
#endif
