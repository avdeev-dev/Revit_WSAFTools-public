"""Validate a script-free CMD first-install package and its manual command guide.

The temporary .cmd file is generated only inside CI to exercise the documented
native CMD commands. No .bat/.cmd file is included in the employee package.
"""
import hashlib
import os
import shutil
import subprocess
import sys
import tempfile
import zipfile
from pathlib import Path, PurePosixPath

FORBIDDEN={".bat",".cmd",".ps1",".exe",".msi",".vbs",".js",".scr",".com"}

def require(ok,label):
    if not ok: raise AssertionError(label)
    print("PASS CMD package:",label)

def section(lines,start,end):
    a=lines.index(start);b=lines.index(end,a+1)
    return lines[a+1:b]

def run_cmd(tmp,commands,env):
    script=tmp/"ci-only-command-test.cmd"
    script.write_text("@echo off\r\n"+"\r\n".join(commands)+"\r\necho CMD_TEST_END\r\n",encoding="utf-8")
    result=subprocess.run(["cmd.exe","/d","/c",str(script)],env=env,capture_output=True,timeout=60)
    output=(result.stdout+result.stderr).decode("utf-8",errors="replace")
    if result.returncode!=0: raise RuntimeError("CMD test failed: "+str(result.returncode)+"\n"+output)
    return output

def main(archive,product,folder,bootstrap,year,version):
    if os.name!="nt": raise RuntimeError("CMD install test requires Windows")
    with tempfile.TemporaryDirectory(prefix="WFAS CMD Install Test ") as raw:
        tmp=Path(raw);package=tmp/"package";package.mkdir()
        with zipfile.ZipFile(archive) as z:
            require(z.testzip() is None,"outer ZIP CRC")
            names=z.namelist()
            require(len(names)==len(set(names)),"no duplicate ZIP entries")
            for name in names:
                p=PurePosixPath(name)
                require(not p.is_absolute() and ".." not in p.parts,"safe ZIP path "+name)
                require(p.suffix.lower() not in FORBIDDEN,"no executable/script "+name)
            z.extractall(package)
        require(not (package/"INSTALL.bat").exists(),"legacy BAT absent")
        require(not (package/"INSTALL.cmd").exists(),"CMD script absent")
        required=["CMD-INSTALL-RU.txt","README-RU.txt","BUILD_INFO.txt","revit_version.txt","SHA256SUMS.txt",
                  f"PAYLOAD/{folder}.addin",f"PAYLOAD/{folder}/{bootstrap}",
                  f"PAYLOAD/{folder}/seed.zip",f"PAYLOAD/{folder}/seed-release.txt"]
        for item in required: require((package/Path(item)).is_file(),"required file "+item)
        build=(package/"BUILD_INFO.txt").read_text(encoding="ascii")
        require(f"Product={product}" in build and f"Version={version}" in build,"product/version identity")
        require(f"Revit={year}" in build and "EmployeeRollout=false" in build,"year and candidate gate")
        require("EmployeeScripts=none" in build,"no employee scripts marker")
        sums={}
        for row in (package/"SHA256SUMS.txt").read_text(encoding="ascii").splitlines():
            digest,rel=row.split("|",1);rel=rel.replace("\\","/")
            require(rel not in sums,"unique SHA row "+rel);sums[rel]=digest.lower()
        actual={p.relative_to(package).as_posix():p for p in package.rglob("*") if p.is_file() and p.name!="SHA256SUMS.txt"}
        require(set(actual)==set(sums),"complete SHA inventory")
        for rel,path in actual.items(): require(hashlib.sha256(path.read_bytes()).hexdigest()==sums[rel],"SHA256 "+rel)
        with zipfile.ZipFile(package/"PAYLOAD"/folder/"seed.zip") as seed:
            require(seed.testzip() is None,"seed ZIP CRC")
            inner=seed.namelist()
            require(len(inner)==len(set(inner)),"unique seed entries")
            require(all(PurePosixPath(x).suffix.lower() in {".dll",".addin",".txt"} for x in inner),"seed contains only DLL/data/manifest")
            require(not any(PurePosixPath(x).suffix.lower() in FORBIDDEN for x in inner),"seed has no scripts/executables")
        guide=(package/"CMD-INSTALL-RU.txt").read_text(encoding="utf-8-sig")
        lines=guide.splitlines()
        base=section(lines,"REM BEGIN CMD","REM BEGIN PREFLIGHT")
        preflight=section(lines,"REM BEGIN PREFLIGHT","REM END PREFLIGHT")
        install=section(lines,"REM BEGIN INSTALL","REM END INSTALL")
        activate=section(lines,"REM BEGIN ACTIVATE","REM END ACTIVATE")
        require(base and preflight and install and activate,"guide command sections")
        require(not any("&" in line for line in base+preflight+install+activate),"one command per line; no command chaining")
        share=tmp/"server share";product_root=share/f"Revit{year}"/product
        shutil.copytree(package,product_root)
        appdata=tmp/"Roaming";local=tmp/"Local";programdata=tmp/"ProgramData";temp=tmp/"Temp"
        for p in (appdata,local,programdata,temp): p.mkdir()
        dest=appdata/"Autodesk"/"Revit"/"Addins"/year;dest.mkdir(parents=True)
        shared=programdata/"Autodesk"/"Revit"/"Addins"/year;shared.mkdir(parents=True)
        sibling=dest/"OtherPlugin.addin";sibling.write_text("other product",encoding="ascii")
        env=dict(os.environ,APPDATA=str(appdata),LOCALAPPDATA=str(local),PROGRAMDATA=str(programdata),TEMP=str(temp))
                server_literal=r"\\SERVER\WFAS\InitialInstall"
        replacement=str(share)
        commands=[x.replace(server_literal,replacement) for x in base+preflight]
        legacy=local/"WFAS"/"Update21"/product/year;legacy.mkdir(parents=True)
        output=run_cmd(tmp,commands,env)
        require("STOP: legacy Update21 store" in output,"legacy store blocks before copy")
        require(not (dest/(folder+".addin")).exists(),"legacy conflict causes no activation")
        shutil.rmtree(legacy)
        global_manifest=shared/(folder+".addin");global_manifest.write_text("global install",encoding="ascii")
        output=run_cmd(tmp,commands,env)
        require("STOP: global addin manifest exists" in output,"global install blocks")
        require(global_manifest.read_text(encoding="ascii")=="global install","global file untouched")
        global_manifest.unlink()
        all_commands=[x.replace(server_literal,replacement) for x in base+preflight+install+activate]
        output=run_cmd(tmp,all_commands,env)
        require("1 file(s) copied" in output.lower(),"CMD copied payload")
        install_dir=dest/folder;addin=dest/(folder+".addin")
        require(addin.read_bytes()==(product_root/"PAYLOAD"/(folder+".addin")).read_bytes(),"manifest exact")
        expected={bootstrap,"seed.zip","seed-release.txt"}
        require({x.name for x in install_dir.iterdir()}==expected,"only allowlisted bootstrap payload")
        for name in expected: require((install_dir/name).read_bytes()==(product_root/"PAYLOAD"/folder/name).read_bytes(),"payload exact "+name)
        require(sibling.read_text(encoding="ascii")=="other product","other add-in untouched")
        require(not (dest/".WFAS_Update3_CMD_"+product+"_"+year).exists(),"no stale stage folder")
        output=run_cmd(tmp,commands,env)
        require("STOP: user addin manifest already exists" in output,"repeat install blocked")
        require(addin.exists(),"repeat install did not remove manifest")

if __name__=="__main__":
    if len(sys.argv)!=7: raise SystemExit("test_cmd_install.py archive product folder bootstrap year version")
    main(*sys.argv[1:])
