#!/usr/bin/env python3
"""Channel-free Update 3 package producer. CI/developer only; never publishes."""
import argparse, hashlib, os, re, stat, zipfile
from pathlib import Path, PurePosixPath
PRODUCT="WFAS_Tools"
BOOTSTRAP="bootstrap/VKiPT.Utilities.Bootstrap.Update3.dll"
LOADER="version/VKiPT.Utilities.dll"
CORE="version/VKiPT.Utilities.Core.dll"
ADDIN="VKiPT_Utilities.addin"
PATHS=(BOOTSTRAP,LOADER,CORE,ADDIN)
MAX_FILE=64*1024*1024
MAX_TOTAL=128*1024*1024

def sha(data): return hashlib.sha256(data).hexdigest()

def ordinary(path):
    info=path.lstat()
    if stat.S_ISLNK(info.st_mode) or getattr(info,"st_file_attributes",0)&0x400:
        raise ValueError("Reparse point or symlink: "+str(path))
    return info

def validate_path(value):
    if (len(value)>200 or not re.fullmatch(r"[A-Za-z0-9_-][A-Za-z0-9_.-]*(/[A-Za-z0-9_-][A-Za-z0-9_.-]*)*",value)
        or PurePosixPath(value).suffix.lower() not in {".dll",".addin"}):
        raise ValueError("Unsafe package path: "+value)
    for part in value.split("/"):
        if len(part)>100 or part.endswith(".") or re.match(r"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|$)",part,re.I):
            raise ValueError("Reserved Windows path: "+value)
    if re.search(r"\.(exe|bat|cmd|ps1|msi|vbs|js|scr|com)(\.|/|$)",value,re.I):
        raise ValueError("Executable/script alias")
    return value

def inventory(root):
    root=Path(root).absolute()
    if not stat.S_ISDIR(ordinary(root).st_mode): raise ValueError("Stage is not a directory")
    result={}
    for parent,dirs,files in os.walk(root,followlinks=False):
        folder=Path(parent)
        for name in dirs:
            if not stat.S_ISDIR(ordinary(folder/name).st_mode): raise ValueError("Non-directory in stage")
        for name in files:
            child=folder/name
            if not stat.S_ISREG(ordinary(child).st_mode): raise ValueError("Non-regular staged file")
            result[child.relative_to(root).as_posix()]=child
    return result

def produce(stage,output,year,version,commit,contract=1):
    if year not in (2024,2025,2026,2027): raise ValueError("Unsupported Revit year")
    if not re.fullmatch(r"(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)",version) or version=="0.0.0" or any(int(x)>2147483647 for x in version.split(".")):
        raise ValueError("Noncanonical product version")
    if not re.fullmatch(r"[0-9a-f]{40}",commit) or not 1<=contract<=2147483647: raise ValueError("Commit or contract")
    paths=[validate_path(x) for x in PATHS]
    files=inventory(stage)
    if set(files)!=set(paths): raise ValueError("Unexpected/missing staged files: "+repr(sorted(set(files)^set(paths))))
    data,hashes={},{}
    total=0
    for relative in sorted(paths):
        path=files[relative];size=ordinary(path).st_size
        if not 0<size<=MAX_FILE: raise ValueError("File size: "+relative)
        content=path.read_bytes()
        if len(content)!=size: raise ValueError("File changed while reading: "+relative)
        if relative.lower().endswith(".dll") and not content.startswith(b"MZ"): raise ValueError("Invalid DLL header: "+relative)
        total+=len(content)
        if total>MAX_TOTAL: raise ValueError("Expanded package size")
        data[relative]=content;hashes[relative]=sha(content)
    manifest="".join(hashes[p]+"|"+p+"\n" for p in sorted(paths)).encode("ascii")
    dependency=sha("".join(hashes[p]+"|"+p+"\n" for p in sorted(set(paths)-{BOOTSTRAP,LOADER,CORE})).encode("ascii"))
    stem=f"{PRODUCT}-v{version}-Revit{year}"
    output=Path(output).absolute()
    if output.exists(): raise FileExistsError("Refusing to overwrite package output")
    output.mkdir(parents=True)
    archive=output/"seed.zip";descriptor=output/"seed-release.txt";created=[]
    try:
        with archive.open("xb") as stream:
            created.append(archive)
            with zipfile.ZipFile(stream,"w",compression=zipfile.ZIP_DEFLATED,compresslevel=9,allowZip64=False) as z:
                for name,content in sorted(dict(data,**{"SHA256SUMS.txt":manifest}).items()):
                    info=zipfile.ZipInfo(name,(2000,1,1,0,0,0));info.create_system=3
                    info.external_attr=(stat.S_IFREG|0o644)<<16;info.compress_type=zipfile.ZIP_DEFLATED
                    z.writestr(info,content)
        if not 0<archive.stat().st_size<=MAX_FILE: raise ValueError("Archive size")
        with zipfile.ZipFile(archive) as z:
            if z.testzip() is not None or set(z.namelist())!=set(paths)|{"SHA256SUMS.txt"}: raise ValueError("Produced archive failed CRC/layout validation")
        identity="|".join([PRODUCT,str(year),version,sha(archive.read_bytes()),hashes[LOADER],hashes[CORE],dependency,hashes[BOOTSTRAP],str(contract)])
        encoded=("WFAS-UPDATE-3-RELEASE-1\nv"+version+"\n"+commit+"\n"+identity+"\n").encode("ascii")
        with descriptor.open("xb") as stream: created.append(descriptor);stream.write(encoded)
        return archive,descriptor
    except BaseException:
        for path in created:
            try:path.unlink()
            except OSError:pass
        try:output.rmdir()
        except OSError:pass
        raise

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--stage",required=True);parser.add_argument("--out",required=True)
    parser.add_argument("--year",type=int,required=True);parser.add_argument("--version",required=True)
    parser.add_argument("--commit",required=True);parser.add_argument("--contract",type=int,default=1)
    args=parser.parse_args()
    archive,descriptor=produce(args.stage,args.out,args.year,args.version,args.commit,args.contract)
    print(sha(archive.read_bytes()),archive.name);print(sha(descriptor.read_bytes()),descriptor.name)

if __name__=="__main__":main()
