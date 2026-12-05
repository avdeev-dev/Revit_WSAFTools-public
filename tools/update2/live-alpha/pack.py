import argparse, json, os, sys, zipfile, shutil
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"release"))
from audit import validate, read, require, sha
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from update2_package import produce
ap=argparse.ArgumentParser()
ap.add_argument("--year",type=int,required=True)
ap.add_argument("--core",type=Path,required=True)
a=ap.parse_args()
p=json.loads(Path("tools/update2/release/product.json").read_text())
cfg=json.loads(Path("tools/update2/live-alpha/config.json").read_text())
base=Path("live-alpha-baseline")
require(not base.exists(),"Fresh baseline")
base.mkdir()
dest=Path("live-alpha-checked")
dest.mkdir()
validate(p,a.year,"Alpha",Path("live-alpha-input"),dest,Path("live-alpha-pe"))
folder=dest/p["folder"]
shutil.copyfile(folder/"seed.zip",base/"seed.zip")
shutil.copyfile(folder/"seed-release.txt",base/"seed-release.txt")
bp,lp,cp,addin="bootstrap/"+p["bootstrap"]+".dll","version/"+p["loader"]+".dll","version/"+p["core"]+".dll",p["addin"]
stage=Path("live-alpha-stage")
stage.mkdir()
with zipfile.ZipFile(base/"seed.zip") as z:
    for name in (bp,lp,cp,addin):
        path=stage/name
        path.parent.mkdir(parents=True,exist_ok=True)
        path.write_bytes(z.read(name))
old=sha(read(stage/cp))
core=read(a.core)
require(sha(core)!=old,"New Core must differ")
(stage/cp).write_bytes(core)
produce(stage,Path("live-alpha-output"),p["product"],a.year,cfg["next"],"Alpha",os.environ["GITHUB_SHA"],p["contract"],bp,lp,cp,addin)
