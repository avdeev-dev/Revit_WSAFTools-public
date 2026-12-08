"""Execute the real pilot BAT on Windows with disposable profile directories."""
import os
import subprocess
import sys
import tempfile
import zipfile
from pathlib import Path

def require(condition, label):
    if not condition:
        raise AssertionError(label)
    print("PASS installer:", label)

def main(archive, product, folder, bootstrap, year):
    if os.name != "nt":
        raise RuntimeError("Windows installer test requires Windows")
    with tempfile.TemporaryDirectory(prefix="WFAS Installer Test ", dir=os.environ.get("RUNNER_TEMP")) as tmp:
        root=Path(tmp)
        package=root/"extracted package"
        with zipfile.ZipFile(archive) as z:
            z.extractall(package)  # called only after the strict package verifier
        appdata=root/"Roaming"
        local=root/"Local"
        globaldata=root/"Global"
        for p in (appdata,local,globaldata):
            p.mkdir()
        dest=appdata/"Autodesk"/"Revit"/"Addins"/year
        shared=globaldata/"Autodesk"/"Revit"/"Addins"/year
        shared.mkdir(parents=True)
        dest.mkdir(parents=True)
        env=dict(os.environ,APPDATA=str(appdata),LOCALAPPDATA=str(local),PROGRAMDATA=str(globaldata))
        def run(ok):
            result=subprocess.run(["cmd.exe","/d","/c","call","INSTALL.bat","nopause"],
                cwd=package,env=env,capture_output=True,timeout=120)
            if (result.returncode==0)!=ok:
                raise RuntimeError("Unexpected BAT result: "+str(result.returncode)+"\n"+
                    result.stdout.decode("utf-8",errors="replace")+"\n"+result.stderr.decode("utf-8",errors="replace"))
        addin=dest/(folder+".addin")
        install=dest/folder
        source=package/"PAYLOAD"/folder
        seed=source/"seed.zip"
        original=seed.read_bytes()
        seed.write_bytes(original+b"corrupt")
        run(False)
        require(not addin.exists() and not install.exists(),"corrupt seed rejected without destination writes")
        seed.write_bytes(original)
        conflict=shared/(folder+".addin")
        conflict.write_bytes(b"existing global manifest")
        run(False)
        require(conflict.read_bytes()==b"existing global manifest" and not addin.exists(),"global installation preserved")
        conflict.unlink()
        legacy=local/"WFAS"/"Update21"/product/year
        legacy.mkdir(parents=True)
        run(False)
        require(legacy.is_dir() and not addin.exists(),"legacy store prevents overwrite")
        legacy.rmdir()
        sibling=dest/"IndependentProduct.addin"
        sibling.write_bytes(b"other product")
        (source/"UNVERIFIED.dll").write_bytes(b"must not copy")
        run(True)
        require(addin.read_bytes()==(package/"PAYLOAD"/(folder+".addin")).read_bytes(),"installed manifest exact")
        expected={bootstrap,"seed.zip","seed-release.txt"}
        require({p.name for p in install.iterdir()}==expected,"only the three allowlisted payload files copied")
        require(all((install/n).read_bytes()==(source/n).read_bytes() for n in expected),"installed payload exact")
        before={p.name:p.read_bytes() for p in install.iterdir()}
        run(False)
        require(before=={p.name:p.read_bytes() for p in install.iterdir()} and sibling.read_bytes()==b"other product",
            "repeat install refused; other product untouched")
        require(not any(p.name.startswith(".") for p in dest.iterdir()),"no leftover staging or lock")
if __name__=="__main__":
    if len(sys.argv)!=6: raise SystemExit("test_installer.py archive product folder bootstrap year")
    main(*sys.argv[1:])
