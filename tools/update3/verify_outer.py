#!/usr/bin/env python3
import hashlib,sys,zipfile
from pathlib import PurePosixPath
def sha(b):return hashlib.sha256(b).hexdigest()
def main(path):
    with zipfile.ZipFile(path) as z:
        if z.testzip() is not None:raise ValueError("Outer ZIP CRC failure")
        names=z.namelist()
        if len(names)!=len(set(names)):raise ValueError("Duplicate outer ZIP entry")
        files={}
        for name in names:
            p=PurePosixPath(name)
            if p.is_absolute() or ".." in p.parts:raise ValueError("Unsafe outer path")
            if name.endswith("/"):
                if z.getinfo(name).file_size!=0:raise ValueError("Nonempty directory entry")
                continue
            if p.suffix.lower() in {".bat",".cmd",".exe",".msi",".ps1",".vbs",".js",".scr",".com"}:raise ValueError("Unexpected executable/script: "+name)
            files[name]=z.read(name)
        required={"CMD-INSTALL-RU.txt","README-RU.txt","BUILD_INFO.txt","revit_version.txt","SHA256SUMS.txt",
                  "PAYLOAD/VKiPT_Utilities.addin","PAYLOAD/VKiPT_Utilities/VKiPT.Utilities.Bootstrap.Update3.dll",
                  "PAYLOAD/VKiPT_Utilities/seed.zip","PAYLOAD/VKiPT_Utilities/seed-release.txt"}
        if not required.issubset(files):raise ValueError("Missing installer payload")
        rows=files["SHA256SUMS.txt"].decode("ascii").splitlines();seen=set()
        for row in rows:
            digest,relative=row.split("|",1);relative=relative.replace("\\","/")
            if relative in seen or relative not in files or sha(files[relative])!=digest.lower():raise ValueError("Outer checksum mismatch: "+relative)
            seen.add(relative)
        if seen!=set(files)-{"SHA256SUMS.txt"}:raise ValueError("Checksum inventory incomplete")
        descriptor=files["PAYLOAD/VKiPT_Utilities/seed-release.txt"]
        if b"WFAS-UPDATE-3-RELEASE-1" not in descriptor or b"Alpha" in descriptor or b"Stable" in descriptor:
            raise ValueError("Not a channel-free Update3 descriptor")
        if b"EmployeeRollout=false" not in files["BUILD_INFO.txt"] or b"EmployeeScripts=none" not in files["BUILD_INFO.txt"]:raise ValueError("Candidate/script-free safety markers missing")
        if b"CMD first-install candidate" not in files["CMD-INSTALL-RU.txt"]:raise ValueError("CMD guide missing identity")
        if set(files)!=required:raise ValueError("Unexpected file outside exact first-install allowlist")
        if any(name.lower().endswith(".zip") and name!="PAYLOAD/VKiPT_Utilities/seed.zip" for name in files):raise ValueError("Unexpected nested archive")
        if b"Product=WFAS_Tools" not in files["BUILD_INFO.txt"]:raise ValueError("Wrong product identity")
    print("PASS Update3 outer first-install package: "+path)
if __name__=="__main__":
    if len(sys.argv)!=2:raise SystemExit("verify_outer.py installer.zip")
    main(sys.argv[1])
