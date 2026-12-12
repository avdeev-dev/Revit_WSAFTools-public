"""One-time pin of accepted Bootstrap/Loader; never overwrite a versioned pin."""
import json
import sys
from pathlib import Path
from verify_hot_candidate import inspect, require, sha

def main():
    root,product,year,version,commit,loader,run,artifact,digest=sys.argv[1:]
    fields,files,core=inspect(Path(root),product,year,version,commit,"3.0.1")
    components={name.split("/")[-1]:data for name,data in files.items()
                if name.startswith(("bootstrap/","version/")) and name!=core}
    require(len(components)==2,"expected Bootstrap and Loader only")
    path=Path("tools/update3/components")/"Bootstrap-3.0.1"/("Loader-"+loader)/("Revit"+year)
    meta={"product":product,"revit":year,"bootstrap_version":"3.0.1","loader_version":loader,
          "source_commit":commit,"source_run":int(run),"source_artifact":int(artifact),
          "source_artifact_sha256":digest,"bootstrap_sha256":fields[7],"loader_sha256":fields[4],
          "non_hot_sha256":fields[6],"contract":fields[8],
          "files":{name:sha(data) for name,data in sorted(components.items())}}
    expected={**components,"component.json":(json.dumps(meta,sort_keys=True,indent=2)+"\n").encode("ascii")}
    if path.exists():
        require(set(p.name for p in path.iterdir())==set(expected),"existing pin layout differs")
        for name,data in expected.items():
            require(sha((path/name).read_bytes())==sha(data),"existing immutable pin differs: "+name)
    else:
        path.mkdir(parents=True)
        for name,data in expected.items():
            (path/name).write_bytes(data)
    for name,data in expected.items():
        require(sha((path/name).read_bytes())==sha(data),"pin readback failed")
    print("PASS immutable component pin",product,year,meta["bootstrap_sha256"],meta["loader_sha256"])

if __name__=="__main__":
    main()
