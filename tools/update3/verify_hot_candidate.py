"""Verify an actual compiled core-only candidate against a pinned CI baseline."""
import hashlib
import io
import re
import sys
import zipfile
from pathlib import Path

def require(ok, message):
    if not ok:
        raise ValueError(message)

def sha(data):
    return hashlib.sha256(data).hexdigest()

def inspect(root, product, year, version, commit, bootstrap_version="3.0.0"):
    info=dict(row.split("=",1) for row in (root/"BUILD_INFO.txt").read_text(encoding="ascii").splitlines() if "=" in row)
    require(all(info.get(k)==v for k,v in {"Product":product,"Revit":year,"Version":version,"Commit":commit,"BootstrapVersion":bootstrap_version}.items()),"build identity mismatch: "+str(root))
    path=root/"PAYLOAD"/product
    rows=(path/"seed-release.txt").read_text(encoding="ascii").splitlines()
    require(len(rows)==4 and rows[:3]==["WFAS-UPDATE-3-RELEASE-1","v"+version,commit],"descriptor header mismatch")
    fields=rows[3].split("|")
    require(len(fields)==9 and fields[:3]==[product,year,version],"descriptor identity mismatch")
    require(all(re.fullmatch(r"[a-f0-9]{64}",v) for v in fields[3:8]),"invalid descriptor digest")
    archive=(path/"seed.zip").read_bytes()
    require(sha(archive)==fields[3],"archive hash mismatch")
    with zipfile.ZipFile(io.BytesIO(archive)) as z:
        names=z.namelist()
        require(z.testzip() is None and len(names)==len(set(names)),"invalid seed ZIP")
        files={name:z.read(name) for name in names}
    rows=files.pop("SHA256SUMS.txt").decode("ascii").splitlines()
    hashes={}
    for row in rows:
        digest,name=row.split("|",1)
        require(name not in hashes and name in files and sha(files[name])==digest,"seed file mismatch: "+name)
        hashes[name]=digest
    require(set(files)==set(hashes) and len(files)==4,"seed allowlist mismatch")
    identities={
        "WFAS_Tools":("VKiPT.Utilities.Bootstrap.Update3.dll","VKiPT.Utilities.dll","VKiPT.Utilities.Core.dll", "1"),
        "WFAS_Calculations":("WFAS.Calculations.Bootstrap.dll","WFAS.Calculations.Loader.dll","WFAS.Calculations.Core.dll","2"),
        "PBCord":("PBCord.Bootstrap.dll","PBCord.Loader.dll","PBCord.dll","2"),
    }
    bootstrap,loader,core,contract=identities[product]
    bootstrap_key="bootstrap/"+bootstrap
    loader_key="version/"+loader
    core_key="version/"+core
    manifest=product+".addin"
    require(set(files)=={bootstrap_key,loader_key,core_key,manifest},"wrong seed layout")
    require(fields[4]==hashes[loader_key] and fields[5]==hashes[core_key] and fields[7]==hashes[bootstrap_key] and fields[8]==contract,"descriptor file identity mismatch")
    dependency=sha((hashes[manifest]+"|"+manifest+"\n").encode("ascii"))
    require(fields[6]==dependency,"non-hot digest mismatch")
    require(sha((path/bootstrap).read_bytes())==hashes[bootstrap_key] and sha((root/"PAYLOAD"/manifest).read_bytes())==hashes[manifest],"installed payload hash mismatch")
    return fields,files,core_key

def main():
    old,new,product,year,oldver,newver,oldcommit,newcommit=sys.argv[1:]
    require(tuple(map(int,newver.split(".")))>tuple(map(int,oldver.split("."))),"version must increase")
    a,oldfiles,core=inspect(Path(old),product,year,oldver,oldcommit)
    b,newfiles,newcore=inspect(Path(new),product,year,newver,newcommit)
    require(core==newcore and set(oldfiles)==set(newfiles),"layout changed")
    require(all(a[i]==b[i] for i in (4,6,7,8)),"hot compatibility digest mismatch")
    require(a[5]!=b[5],"Core must have a new SHA256")
    print("PASS exact baseline compatibility:",product,year,oldver,"->",newver)
    print("Bootstrap SHA256:",b[7])
    print("Loader SHA256:",b[4])
    print("Non-hot digest:",b[6])
    print("Old Core SHA256:",a[5])
    print("New Core SHA256:",b[5])
    print("PASS core-only package; live Revit activation not tested")

def reuse():
    _,root,stage,product,year,version,commit=sys.argv[1:]
    _,files,core=inspect(Path(root),product,year,version,commit)
    stage=Path(stage)
    manifest=product+".addin"
    require(sha((stage/manifest).read_bytes())==sha(files[manifest]),"manifest changed; reuse denied")
    for name,data in files.items():
        if name!=core and name!=manifest:
            dest=stage/name
            dest.write_bytes(data)
            require(sha(dest.read_bytes())==sha(data),"component SHA256 mismatch: "+name)
    print("PASS verified baseline components reused",product,year,version)

def reuse_for_bootstrap():
    _,root,stage,product,year,version,commit=sys.argv[1:]
    _,files,core=inspect(Path(root),product,year,version,commit)
    stage=Path(stage)
    manifest=product+".addin"
    require(sha((stage/manifest).read_bytes())==sha(files[manifest]),"manifest changed; reuse denied")
    for name,data in files.items():
        if not name.startswith("version/"):
            continue
        dest=stage/name
        if name!=core and dest.exists():
            require(sha(dest.read_bytes())==sha(data),"Loader changed between retest versions")
        dest.write_bytes(data)
        require(sha(dest.read_bytes())==sha(data),"component SHA256 mismatch: "+name)
    print("PASS reused verified Core/Loader for Bootstrap retest",product,year,version)

if __name__=="__main__":
    if len(sys.argv)>1 and sys.argv[1]=="--reuse-bootstrap":
        reuse_for_bootstrap()
    elif len(sys.argv)>1 and sys.argv[1]=="--reuse":
        reuse()
    else:
        main()
