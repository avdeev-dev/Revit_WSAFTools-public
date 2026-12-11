"""Validate a script-free CMD first-install package and its manual command guide.

Run the exact three documented lines in an interactive CMD via stdin. No employee script is required.
"""
import hashlib
import os
import shutil
import subprocess
import sys
import tempfile
import zipfile
import xml.etree.ElementTree as ET
from pathlib import Path, PurePosixPath

FORBIDDEN={".bat",".cmd",".ps1",".exe",".msi",".vbs",".js",".scr",".com"}
IDENTITIES={
 "WFAS_Tools":("VKiPT.Utilities.dll","VKiPT.Utilities.Core.dll"),
 "PBCord":("PBCord.Loader.dll","PBCord.dll"),
 "WFAS_Calculations":("WFAS.Calculations.Loader.dll","WFAS.Calculations.Core.dll"),
}

def require(ok,label):
    if not ok: raise AssertionError(label)
    print("PASS CMD package:",label)

def section(lines,start,end):
    a=lines.index(start);b=lines.index(end,a+1)
    return lines[a+1:b]

def run_cmd(tmp,commands,env):
    # Interactive percent syntax (%F, not %%F) must be tested unchanged.
    result=subprocess.run(["cmd.exe","/d","/q","/e:on","/v:off"],input=("\r\n".join(commands)+"\r\nexit 0\r\n").encode("ascii"),env=env,capture_output=True,timeout=60)
    if result.returncode!=0: raise RuntimeError("CMD process failed: "+str(result.returncode))
    return (result.stdout+result.stderr).decode("utf-8",errors="replace")

def main(archive,product,folder,bootstrap,year,version):
    if os.name!="nt": raise RuntimeError("CMD install test requires Windows")
    loader,core=IDENTITIES[product]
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
        require((package/"revit_version.txt").read_text(encoding="ascii").strip()==year,"target Revit year file")
        readme=(package/"README-RU.txt").read_text(encoding="utf-8-sig")
        require(f"Revit{year}\\WFAS_Tools" in readme,"README has exact target year")
        require("__REVIT_YEAR__" not in readme,"README has no unresolved year token")
        sums={}
        for row in (package/"SHA256SUMS.txt").read_text(encoding="ascii").splitlines():
            digest,rel=row.split("|",1);rel=rel.replace("\\","/")
            require(len(digest)==64 and all(c in "0123456789abcdefABCDEF" for c in digest),"SHA format "+rel)
            require(rel not in sums,"unique SHA row "+rel);sums[rel]=digest.lower()
        actual={p.relative_to(package).as_posix():p for p in package.rglob("*") if p.is_file() and p.name!="SHA256SUMS.txt"}
        require(set(actual)==set(sums),"complete SHA inventory")
        for rel,path in actual.items(): require(hashlib.sha256(path.read_bytes()).hexdigest()==sums[rel],"SHA256 "+rel)
        manifest=ET.fromstring((package/"PAYLOAD"/(folder+".addin")).read_bytes())
        assembly=next((x.text for x in manifest.iter() if x.tag.lower()=="assembly"),"")
        require((assembly or "").replace("/","\\")==folder+"\\"+bootstrap,"addin points to staged Bootstrap")
        seed_path=package/"PAYLOAD"/folder/"seed.zip"
        with zipfile.ZipFile(seed_path) as seed:
            require(seed.testzip() is None,"seed ZIP CRC")
            inner=seed.namelist()
            expected={f"bootstrap/{bootstrap}",f"version/{loader}",f"version/{core}",folder+".addin","SHA256SUMS.txt"}
            require(set(inner)==expected and len(inner)==len(expected),"seed exact allowlist")
            inner_sums={}
            for row in seed.read("SHA256SUMS.txt").decode("ascii").splitlines():
                digest,rel=row.split("|",1)
                require(rel not in inner_sums,"unique inner SHA row "+rel)
                inner_sums[rel]=digest.lower()
            require(set(inner_sums)==expected-{"SHA256SUMS.txt"},"complete inner SHA inventory")
            for rel,digest in inner_sums.items(): require(hashlib.sha256(seed.read(rel)).hexdigest()==digest,"inner SHA256 "+rel)
        guide=(package/"CMD-INSTALL-RU.txt").read_text(encoding="utf-8-sig")
        commands=section(guide.splitlines(),"REM BEGIN CMD","REM END CMD")
        require(len(commands)==3,"exactly three interactive CMD lines")
        require(all(len(c)<7000 for c in commands),"CMD length within limit")
        require(f"Revit{year}\\{product}" in commands[0] and "__REVIT_YEAR__" not in guide,"guide target year")
        require("if not defined WFAS_READY" in commands[2],"activation gated")
        require(not any(x in " ".join(commands).lower() for x in ("copy /y","move /y","powershell","certutil","rd /s","rmdir /s","%%")),"no extra executables, destructive switches, or batch syntax")
        share=tmp/"server share";product_root=share/f"Revit{year}"/product
        shutil.copytree(package,product_root)
        appdata=tmp/"Roaming";local=tmp/"Local";programdata=tmp/"ProgramData";temp=tmp/"Temp"
        for p in (appdata,local,programdata,temp): p.mkdir()
        dest=appdata/"Autodesk"/"Revit"/"Addins"/year;dest.mkdir(parents=True)
        shared=programdata/"Autodesk"/"Revit"/"Addins"/year;shared.mkdir(parents=True)
        sibling=dest/"OtherPlugin.addin";sibling.write_text("other product",encoding="ascii")
        env=dict(os.environ,APPDATA=str(appdata),LOCALAPPDATA=str(local),PROGRAMDATA=str(programdata),TEMP=str(temp),COPYCMD="/-Y")
        commands=[c.replace(r"\\SERVER\WFAS\InitialInstall",str(share)) for c in commands]
        addin=dest/(folder+".addin");install_dir=dest/folder
        stage=dest/(".WFAS_Update3_CMD_"+product)
        def blocked(label):
            output=run_cmd(tmp,commands,env)
            require("STOP: installation blocked" in output and "STOP: run preflight first" in output,label+" blocked by preflight:\n"+output[-6000:])
            require(not addin.exists() and not install_dir.exists(),label+" no activation")
        for store in ("Update2","Update21","Update3"):
            path=local/"WFAS"/store/product/year;path.mkdir(parents=True)
            blocked(store);shutil.rmtree(path)
        names=[folder,folder+"_B"]
        if product=="WFAS_Tools":
            names+=["VKiPT_Utility","VKiPT_Utilities","VKiPT_Utility_B","VKiPT_Utilities_B"]
        for root in (dest,shared):
            for name in names:
                for suffix in ("",".addin"):
                    path=root/(name+suffix)
                    if suffix:path.write_text("keep",encoding="ascii")
                    else:path.mkdir()
                    output=run_cmd(tmp,commands,env)
                    require("STOP: installation blocked" in output and str(path).lower() in output.lower(),"existing "+str(path)+" blocks:\n"+output[-6000:])
                    require(path.exists(),"existing path untouched")
                    if path.is_file():
                        require(path.read_text(encoding="ascii")=="keep","existing manifest unchanged")
                        path.unlink()
                    else:path.rmdir()
                    require(not addin.exists() and not install_dir.exists(),"conflict did not activate")
        if product=="WFAS_Tools":
            for root in (dest,shared):
                for name in ("WFAS.CommandStrip.dll","WFAS.CommandStrip.addin"):
                    path=root/name;path.write_bytes(b"keep")
                    blocked(name);require(path.read_bytes()==b"keep","prototype untouched");path.unlink()
        stage.mkdir();blocked("stale staging");stage.rmdir()
        seed=product_root/"PAYLOAD"/folder/"seed.zip";backup=seed.with_name("seed.saved")
        seed.rename(backup);blocked("missing source");backup.rename(seed)
        output=run_cmd(tmp,[commands[0],commands[2]],env)
        require("STOP:" in output and not addin.exists() and not install_dir.exists(),"skipped preflight cannot install")
        output=run_cmd(tmp,commands,env)
        require(any(line.strip().endswith("WFAS_READY") for line in output.splitlines()),"clean preflight succeeds:\n"+output[-6000:])
        require(any(line.strip().endswith("INSTALL_OK") for line in output.splitlines()),"three-line interactive CMD install:\n"+output[-6000:])
        require(addin.read_bytes()==(product_root/"PAYLOAD"/(folder+".addin")).read_bytes(),"manifest exact")
        expected_files={bootstrap,"seed.zip","seed-release.txt"}
        require({x.name for x in install_dir.iterdir()}==expected_files,"only allowlisted bootstrap payload")
        for name in expected_files: require((install_dir/name).read_bytes()==(product_root/"PAYLOAD"/folder/name).read_bytes(),"payload exact "+name)
        require(sibling.read_text(encoding="ascii")=="other product","other add-in untouched")
        require(not stage.exists(),"no stale staging folder")
        original=addin.read_bytes()
        output=run_cmd(tmp,commands,env)
        require("STOP: installation blocked" in output and addin.read_bytes()==original,"repeat install blocked")

if __name__=="__main__":
    if len(sys.argv)!=7: raise SystemExit("test_cmd_install.py archive product folder bootstrap year version")
    main(*sys.argv[1:])
