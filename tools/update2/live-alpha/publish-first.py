"""Single-use owner-authorized live Alpha acceptance publication, never Stable."""
import hashlib, json, os, re, subprocess, zipfile
from pathlib import Path
from io import BytesIO

def require(ok, label):
    if not ok:
        raise RuntimeError(label)
def gh(*args):
    return subprocess.check_output(["gh", *map(str,args)], text=True, encoding="utf-8").strip()
def api(path):
    return json.loads(gh("api",f"repos/{repo}/{path}"))
def digest(b):
    return hashlib.sha256(b).hexdigest()
def read(path,limit):
    require(path.is_file() and not path.is_symlink() and 0<path.stat().st_size<=limit,"Bad asset size")
    return path.read_bytes()
cfg=json.loads(Path("tools/update2/live-alpha/publish-first.json").read_text())
p=json.loads(Path("tools/update2/release/product.json").read_text())
repo=p["repository"]
version=cfg["version"]
tag="v"+version+"-alpha"
commit=cfg["commit"]
run=cfg["run"]
require(os.environ["GITHUB_REPOSITORY"]==repo and os.environ["GITHUB_REF_NAME"]=="dev/update-2.0-live-alpha-publish-1" and os.environ["GITHUB_EVENT_NAME"]=="push","Wrong publication scope")
require(Path("VERSION.txt").read_text().strip()==version and re.fullmatch(r"[0-9a-f]{40}",commit) and re.fullmatch(r"\d+\.\d+\.\d+",version),"Wrong version/source")
require(api("git/ref/heads/dev/update-2.0-live-alpha-1")["object"]["sha"]==commit,"Candidate branch moved")
ci=api(f"actions/runs/{run}")
require(ci["head_sha"]==commit and ci["head_branch"]=="dev/update-2.0-live-alpha-1" and ci["status"]=="completed" and ci["conclusion"]=="success" and ci["name"]=="Update 2.0 live Alpha first candidate","Wrong CI provenance")
jobs=api(f"actions/runs/{run}/jobs?per_page=100")["jobs"]
require(len(jobs)==4,"Expected four build jobs")
for year in range(2024,2028):
    require(sum(j["name"]==f"Exact installed baseline / Revit {year}" and j["conclusion"]=="success" for j in jobs)==1,"Build failed or missing")
artifacts=api(f"actions/runs/{run}/artifacts?per_page=100")["artifacts"]
require(len(artifacts)==4,"Wrong artifact count")
assets=Path("first-alpha-assets")
assets.mkdir()
paths=["bootstrap/"+p["bootstrap"]+".dll","version/"+p["loader"]+".dll","version/"+p["core"]+".dll",p["addin"]]
for year in range(2024,2028):
    name=f"LIVE-ALPHA-1-REVIEW-Revit{year}"
    matches=[a for a in artifacts if a["name"]==name and a["id"]==cfg["ids"][str(year)] and not a["expired"]]
    require(len(matches)==1,"Pinned artifact missing")
    folder=Path("first-alpha-input")/str(year)
    folder.mkdir(parents=True)
    gh("run","download",run,"--repo",repo,"--name",name,"--dir",folder)
    stem=f"{p['product']}-v{version}-Revit{year}"
    zipname,descname=stem+".zip",stem+"-release.txt"
    require({x.name for x in folder.iterdir()}=={zipname,descname,"REPORT.txt"},"Unexpected build files")
    z=read(folder/zipname,64*1024*1024)
    d=read(folder/descname,4096)
    rows=d.decode("ascii").split("\n")
    require(len(rows)==5 and rows[:3]==["WFAS-UPDATE-2-RELEASE-1",tag,commit] and rows[4]=="","Descriptor provenance")
    fields=rows[3].split("|")
    require(len(fields)==10 and fields[:4]==[p["product"],str(year),version,"Alpha"] and fields[9]==str(p["contract"]),"Descriptor target")
    require(all(re.fullmatch(r"[0-9a-f]{64}",h) for h in fields[4:9]) and digest(z)==fields[4],"Archive digest")
    with zipfile.ZipFile(BytesIO(z)) as archive:
        require(len(archive.infolist())==5 and set(archive.namelist())==set(paths)|{"SHA256SUMS.txt"},"ZIP allowlist")
        require(all(0<i.file_size<=64*1024*1024 for i in archive.infolist()) and sum(i.file_size for i in archive.infolist())<=128*1024*1024,"ZIP expanded size")
        hashes={x:digest(archive.read(x)) for x in paths}
        manifest="".join(hashes[x]+"|"+x+"\n" for x in sorted(paths)).encode("ascii")
        require(archive.read("SHA256SUMS.txt")==manifest,"Internal SHA256")
        require(fields[5:9]==[hashes[paths[1]],hashes[paths[2]],digest((hashes[paths[3]]+"|"+paths[3]+"\n").encode("ascii")),hashes[paths[0]]],"DLL/manifest identities")
    (assets/zipname).write_bytes(z)
    (assets/descname).write_bytes(d)
    print("PASS pinned candidate",year)
files=sorted(assets.iterdir())
(assets/"SHA256SUMS.txt").write_text("".join(digest(x.read_bytes())+"  "+x.name+"\n" for x in files),encoding="ascii")
files=sorted(assets.iterdir())
def verify_assets(release):
    require(release["tag_name"]==tag and release["prerelease"] and len(release["assets"])==len(files),"Unexpected release")
    for x in files:
        a=[a for a in release["assets"] if a["name"]==x.name]
        require(len(a)==1 and a[0]["state"]=="uploaded" and a[0]["size"]==x.stat().st_size and a[0]["digest"]=="sha256:"+digest(x.read_bytes()),"GitHub asset digest differs")
refs=api("git/matching-refs/tags/"+tag)
require(not any(x["ref"]=="refs/tags/"+tag for x in refs),"Tag already exists; no overwrite")
releases=api("releases?per_page=100")
require(len(releases)<100 and not any(x["tag_name"]==tag for x in releases),"Release exists or list incomplete")
for x in releases:
    m=re.fullmatch(r"v(\d+)\.(\d+)\.(\d+)-alpha",x["tag_name"])
    require(not (m and not x["draft"] and x["prerelease"] and tuple(map(int,m.groups()))>=tuple(map(int,version.split(".")))),"Newer test release already exists")
require(api("git/ref/heads/dev/update-2.0-live-alpha-1")["object"]["sha"]==commit,"Candidate moved before publication")
gh("api","-X","POST",f"repos/{repo}/git/refs","-f","ref=refs/tags/"+tag,"-f","sha="+commit)
require(api("git/ref/tags/"+tag)["object"]["sha"]==commit,"Wrong tag target")
gh("release","create",tag,"--repo",repo,"--verify-tag","--draft","--prerelease","--latest=false","--title",p["product"]+" "+version+" Alpha — Update 2.0 acceptance test","--notes",f"TEST ONLY. Not accepted for production. Owner-authorized first live hot-update acceptance candidate. Core only; exact baseline Bootstrap/Loader. Verified source {commit}, build {run}. Stable untouched.",*[str(x) for x in files])
drafts=api("releases?per_page=100")
matches=[x for x in drafts if x["tag_name"]==tag]
require(len(matches)==1 and matches[0]["draft"],"Draft missing")
verify_assets(matches[0])
require(api("git/ref/tags/"+tag)["object"]["sha"]==commit,"Tag moved")
gh("release","edit",tag,"--repo",repo,"--draft=false","--prerelease","--latest=false")
release=api("releases/tags/"+tag)
require(not release["draft"],"Publication incomplete")
verify_assets(release)
require(api("git/ref/tags/"+tag)["object"]["sha"]==commit,"Tag moved after publication")
print("PUBLISHED ACCEPTANCE PRERELEASE",release["html_url"])
