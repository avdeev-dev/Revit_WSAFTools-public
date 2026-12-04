"""Verify pinned Update2 migration kits; never deploy or publish."""
import argparse
import hashlib
import json
import shutil
import stat
import subprocess
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path

LIMIT = 64 * 1024 * 1024
def require(ok, reason):
    if not ok:
        raise ValueError(reason)

def sha(b):
    return hashlib.sha256(b).hexdigest()

def read(path, cap=LIMIT):
    s = path.lstat()
    require(stat.S_ISREG(s.st_mode) and not getattr(s, "st_file_attributes", 0) & 0x400, f"Not ordinary: {path}")
    require(0 < s.st_size <= cap, f"Size: {path}")
    b = path.read_bytes()
    require(len(b) == s.st_size, f"Changed: {path}")
    return b

def validate(p, year, channel, source, dest, pe):
    folder, addin = p["folder"], p["addin"]
    boot, loader, core = (p[x] + ".dll" for x in ("bootstrap", "loader", "core"))
    migration = source / ("MIGRATION_STABLE_DEFAULT" if channel == "Stable" else "MIGRATION_ALPHA_OPT_IN")
    expected = {addin, f"{folder}/{boot}", f"{folder}/seed.zip", f"{folder}/seed-release.txt"}
    if channel == "Alpha":
        expected.add(f"{folder}/seed-alpha.opt-in")
    actual = {x.relative_to(migration).as_posix() for x in migration.rglob("*") if x.is_file()}
    require(actual == expected, f"Migration layout {p['product']} {channel}")
    desc = read(migration / folder / "seed-release.txt", 4096)
    lines = desc.decode("ascii").splitlines()
    tag = "v" + p["version"] + ("-alpha" if channel == "Alpha" else "")
    require(len(lines) == 4 and lines[:3] == ["WFAS-UPDATE-2-RELEASE-1", tag, p["commit"]], "Descriptor provenance")
    identity = lines[3].split("|")
    require(len(identity) == 10 and identity[:4] == [p["product"], str(year), p["version"], channel] and identity[-1] == str(p["contract"]), "Descriptor identity")
    archive = read(migration / folder / "seed.zip")
    require(sha(archive) == identity[4], "Archive hash")
    import io
    paths = {f"bootstrap/{boot}", f"version/{loader}", f"version/{core}", addin}
    with zipfile.ZipFile(io.BytesIO(archive)) as z:
        infos = z.infolist()
        require(len(infos) == len(paths)+1 and set(z.namelist()) == paths | {"SHA256SUMS.txt"}, "ZIP allowlist")
        require(all(0 < i.file_size <= LIMIT and not i.is_dir() and not stat.S_ISLNK(i.external_attr >> 16) for i in infos), "ZIP entry limits")
        require(sum(i.file_size for i in infos) <= 2 * LIMIT, "Expanded size")
        data = {k: z.read(k) for k in paths}
        manifest = "".join(sha(data[k])+"|"+k+"\n" for k in sorted(paths)).encode("ascii")
        require(z.read("SHA256SUMS.txt") == manifest, "Canonical manifest")
    require([sha(data[f"version/{loader}"]), sha(data[f"version/{core}"]), sha((sha(data[addin])+"|"+addin+"\n").encode("ascii")), sha(data[f"bootstrap/{boot}"])] == identity[5:9], "DLL identity")
    require(read(migration / folder / boot) == data[f"bootstrap/{boot}"] and read(migration / addin, 65536) == data[addin], "Seed binding")
    if channel == "Alpha":
        require(read(migration / folder / "seed-alpha.opt-in", 32).strip() == b"Alpha", "Alpha marker")
    xml = ET.fromstring(data[addin])
    nodes = xml.findall("AddIn")
    require(xml.tag == "RevitAddIns" and len(nodes) == 1, "Addin XML")
    node = nodes[0]
    require(node.attrib.get("Type") == "Application" and node.findtext("AddInId").lower() == p["addinId"], "Addin id")
    require(node.findtext("Assembly").replace("\\", "/") == f"{folder}/{boot}" and node.findtext("FullClassName") == p["bootstrap"]+".BootstrapApp", "Manifest route")
    for dll, version in [(boot,"2.0.0.0"),(loader,p["loaderVersion"]+".0"),(core,p["version"]+".0")]:
        path = pe / p["product"] / dll
        path.parent.mkdir(parents=True,exist_ok=True)
        path.write_bytes(data[("bootstrap/" if dll==boot else "version/")+dll])
        subprocess.run(["pwsh","-NoProfile","-File",str(Path(__file__).with_name("check-assembly.ps1")),str(path),dll[:-4],version],check=True)
    for rel in sorted(expected):
        dst = dest / rel
        require(not dst.exists(), f"Collision: {dst}")
        dst.parent.mkdir(parents=True,exist_ok=True)
        dst.write_bytes(read(migration / rel))
    return identity[4]

def main():
    ap=argparse.ArgumentParser()
    ap.add_argument("--year",type=int,choices=range(2024,2028),required=True)
    ap.add_argument("--input",type=Path,required=True)
    ap.add_argument("--output",type=Path,required=True)
    ap.add_argument("--pe",type=Path,required=True)
    a=ap.parse_args()
    lock=json.loads(Path(__file__).with_name("products.json").read_text(encoding="utf-8"))
    for field in ("product","folder","addin","addinId","key"):
        require(len({p[field].lower() for p in lock})==3,"Collision: "+field)
    names=[p[k].lower() for p in lock for k in ("bootstrap","loader","core")]
    require(len(set(names))==9,"Assembly name collision")
    require(not a.output.exists(),"Fresh output required")
    a.output.mkdir(parents=True)
    results=[]
    for p in lock:
        hashes={}
        for channel in ("Stable","Alpha"):
            dest=a.output / channel
            hashes[channel]=validate(p,a.year,channel,a.input/p["product"],dest,a.pe)
        require(hashes["Stable"]==hashes["Alpha"],"Channel payload differs")
        results.append({"product":p["product"],"version":p["version"],"commit":p["commit"],"run":p["run"],"archiveSha256":hashes["Stable"]})
    report={"revit":a.year,"products":results,"status":"PACKAGE_COMPATIBILITY_ONLY","liveRevitAccepted":False,"releaseApproved":False}
    (a.output/"REPORT.json").write_text(json.dumps(report,indent=2)+"\n",encoding="utf-8")
    shutil.copyfile(Path(__file__).with_name("INSTALL-RU.txt"),a.output/"INSTALL-RU.txt")
    sums=[]
    for file in sorted(a.output.rglob("*")):
        if file.is_file(): sums.append(sha(file.read_bytes())+"  "+file.relative_to(a.output).as_posix()+"\n")
    (a.output/"SHA256SUMS.txt").write_text("".join(sums),encoding="ascii")
    print(json.dumps(report,indent=2))
if __name__=="__main__":
    main()
