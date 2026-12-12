"""One-time owner-authorized retirement of the exact old branch inventory.
Only runs in the public repository's main workflow. No main/tag overwrite."""
import os, subprocess, sys
from pathlib import Path

def git(*args):
    return subprocess.check_output(["git",*args],text=True).strip()
def require(ok,msg):
    if not ok: raise RuntimeError(msg)
def refs(*args):
    return {ref:sha for sha,ref in (row.split("\t",1) for row in git("ls-remote",*args,"origin").splitlines() if row)}
allowed={"avdeev-dev/Revit_WSAFCore-public","avdeev-dev/Revit_WSAFTools-public","avdeev-dev/Revit_WSAFCalculations-public","avdeev-dev/Revit_PBCord-public"}
require(os.environ["GITHUB_REPOSITORY"] in allowed and os.environ["GITHUB_REF"]=="refs/heads/main","wrong repository/ref")
require(git("rev-parse","HEAD")==os.environ["GITHUB_SHA"],"checkout mismatch")
plan={}
for row in Path("docs/BRANCH_ARCHIVE_2026-12-12.tsv").read_text().splitlines():
    name,sha=row.split("\t")
    require(name!="main" and name not in plan and len(sha)==40 and all(c in "0123456789abcdef" for c in sha),"invalid plan")
    git("check-ref-format","refs/heads/"+name)
    plan[name]=sha
heads=refs("--heads")
require(heads.get("refs/heads/main")==os.environ["GITHUB_SHA"],"main changed")
require({k[len("refs/heads/"):]:v for k,v in heads.items() if k!="refs/heads/main"}==plan,"branch inventory changed")
git("fetch","--no-tags","origin","+refs/heads/*:refs/remotes/origin/*")
tags=refs("--tags","--refs")
leases=[]; updates=[]; archived={}
for name,sha in sorted(plan.items()):
    git("cat-file","-e",sha+"^{commit}")
    rc=subprocess.run(["git","merge-base","--is-ancestor",sha,"HEAD"]).returncode
    require(rc in (0,1),"ancestry check failed")
    if rc==1:
        tag="refs/tags/archive/retired-2026-12-12/"+name
        git("check-ref-format",tag)
        require(tag not in tags or tags[tag]==sha,"archive tag collision: "+tag)
        if tag not in tags:
            leases.append("--force-with-lease="+tag+":")
            updates.append(sha+":"+tag)
        archived[tag]=sha
        print("ARCHIVE",name,sha,tag,flush=True)
    else:
        print("IN_MAIN",name,sha,flush=True)
    ref="refs/heads/"+name
    leases.append("--force-with-lease="+ref+":"+sha)
    updates.append(":"+ref)
# Atomic transaction: either all archive tags + branch deletions, or none.
if updates:
    subprocess.run(["git","push","--atomic",*leases,"origin",*updates],check=True)
after=refs("--heads")
require(set(after)=={"refs/heads/main"} and after["refs/heads/main"]==os.environ["GITHUB_SHA"],"postcondition: main only")
remote_tags=refs("--tags","--refs")
require(all(remote_tags.get(k)==v for k,v in archived.items()),"archive verification failed")
print("PASS MAIN_ONLY removed="+str(len(plan))+" archived="+str(len(archived)),flush=True)
