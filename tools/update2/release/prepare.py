"""Prepare verified release assets from a successful CI run. Draft only; no publish."""
import argparse
import json
import os
import re
import shutil
import subprocess
from pathlib import Path
from audit import validate, require, sha, read

HERE = Path(__file__).resolve().parent
YEARS = range(2024, 2028)
def gh(*args):
    return subprocess.check_output(["gh", *map(str,args)], text=True, encoding="utf-8").strip()
def api(repo, path):
    return json.loads(gh("api", f"repos/{repo}/{path}"))
def tag_commit(repo, tag):
    ref=api(repo, "git/ref/tags/"+tag)
    require(ref["ref"]=="refs/tags/"+tag,"Wrong tag reference")
    obj=ref["object"]
    for _ in range(4):
        if obj["type"]=="commit": return obj["sha"]
        require(obj["type"]=="tag","Unsupported tag")
        obj=api(repo,"git/tags/"+obj["sha"])["object"]
    raise ValueError("Tag depth")
def check_head(p, branch):
    require(api(p["repository"],"git/ref/heads/"+branch)["object"]["sha"]==p["commit"],"Channel branch moved")
def check_run(p):
    run=api(p["repository"],f"actions/runs/{p['run']}")
    require(run["conclusion"]=="success" and run["status"]=="completed" and run["head_sha"]==p["commit"] and run["workflow_id"]==p["workflowId"],"CI run identity")
    require(run["head_branch"].lower() in {"dev/update-2.0","alpha","stable"},"Unexpected build branch")
    jobs=api(p["repository"],f"actions/runs/{p['run']}/jobs?per_page=100")["jobs"]
    for y in YEARS:
        matches=[j for j in jobs if j["name"]==f"Update2 candidate / Revit {y}"]
        require(len(matches)==1 and matches[0]["conclusion"]=="success",f"Missing successful Revit {y} build")
def collect(p, channels, output):
    check_run(p)
    require(not output.exists(),"Fresh output required")
    output.mkdir(parents=True)
    for y in YEARS:
        source=output/"source"/str(y)
        source.mkdir(parents=True)
        gh("run","download",p["run"],"--repo",p["repository"],"--name",p["artifact"]+str(y),"--dir",source)
        hashes={}
        for channel in channels:
            dest=output/"checked"/str(y)/channel
            dest.mkdir(parents=True)
            hashes[channel]=validate(p,y,channel,source,dest,output/"pe"/str(y))
            stem=f"{p['product']}-v{p['version']}-Revit{y}"
            release=output/"assets"/channel
            release.mkdir(parents=True,exist_ok=True)
            folder=dest/p["folder"]
            shutil.copyfile(folder/"seed.zip",release/(stem+".zip"))
            shutil.copyfile(folder/"seed-release.txt",release/(stem+"-release.txt"))
        if len(channels)==2: require(hashes["Stable"]==hashes["Alpha"],"Channel payload mismatch")
    for channel in channels:
        release=output/"assets"/channel
        files=sorted(release.iterdir())
        require(len(files)==8,"Release asset count")
        (release/"SHA256SUMS.txt").write_text("".join(sha(read(x))+"  "+x.name+"\n" for x in files),encoding="ascii")
    print("Verified release assets only; no installation, no publication.")
def require_alpha(p, stable):
    tag="v"+p["version"]+"-alpha"
    require(tag_commit(p["repository"],tag)==p["commit"],"Alpha tag commit differs")
    release=api(p["repository"],"releases/tags/"+tag)
    require(release["tag_name"]==tag and not release["draft"] and release["prerelease"],"Published Alpha prerequisite")
    for path in stable.glob("*.zip"):
        matches=[a for a in release["assets"] if a["name"]==path.name]
        require(len(matches)==1 and matches[0]["digest"]=="sha256:"+sha(read(path)),"Stable must promote exact Alpha ZIP bytes")
    require(tag_commit(p["repository"],tag)==p["commit"],"Alpha tag moved")
def main():
    ap=argparse.ArgumentParser()
    ap.add_argument("--mode",choices=["check","prepare","draft"],required=True)
    ap.add_argument("--channel",choices=["Alpha","Stable"])
    ap.add_argument("--run",type=int)
    ap.add_argument("--approval",default="")
    ap.add_argument("--output",type=Path,required=True)
    a=ap.parse_args()
    p=json.loads((HERE/"product.json").read_text(encoding="utf-8"))
    require(os.environ.get("GITHUB_REPOSITORY")==p["repository"],"Wrong product repository")
    if a.mode=="check":
        require(os.environ.get("GITHUB_REF_NAME")=="dev/update-2.0","Check branch only")
        collect(p,["Alpha","Stable"],a.output)
        return
    require(os.environ.get("GITHUB_EVENT_NAME")=="workflow_dispatch","Manual workflow only")
    branch=os.environ["GITHUB_REF_NAME"]
    require(a.channel and branch.lower()==a.channel.lower() and a.run and a.run>0,"Select matching channel branch and successful CI run")
    p["commit"]=os.environ["GITHUB_SHA"]
    p["run"]=a.run
    p["version"]=Path("VERSION.txt").read_text(encoding="utf-8-sig").strip()
    p["loaderVersion"]=Path("src/Loader/VERSION.txt").read_text(encoding="utf-8-sig").strip()
    require(all(re.fullmatch(r"\d+\.\d+\.\d+",p[k]) for k in ("version","loaderVersion")),"Invalid version")
    check_head(p,branch)
    collect(p,[a.channel],a.output)
    if a.mode=="prepare": return
    require(a.approval=="REVIT_ACCEPTED","Explicit acceptance attestation required")
    assets=a.output/"assets"/a.channel
    if a.channel=="Stable": require_alpha(p,assets)
    check_head(p,branch)
    tag="v"+p["version"]+("-alpha" if a.channel=="Alpha" else "")
    # Refuse an existing tag (including tags without a release). Network failures fail closed.
    refs=gh("api","--paginate",f"repos/{p['repository']}/git/matching-refs/tags/{tag}", "--jq",".[].ref").splitlines()
    require("refs/tags/"+tag not in refs,"Tag already exists")
    args=["release","create",tag,"--repo",p["repository"],"--target",p["commit"],"--draft","--title",p["product"]+" "+p["version"]+" "+a.channel,"--notes",f"Draft only. Verified CI run {p['run']}; owner attests Revit acceptance. Review all assets before manual publication."]
    if a.channel=="Alpha": args+=["--prerelease"]
    args += [str(x) for x in sorted(assets.iterdir())]
    print(gh(*args))
    print("Draft created. No public release was published.")
if __name__=="__main__":
    main()
