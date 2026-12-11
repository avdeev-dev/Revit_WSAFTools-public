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
    # This file is ephemeral CI test machinery, never copied into the package.
    script=tmp/"ci-only-command-test.cmd"
    script.write_text("@echo off\r\n"+"\r\n".join(commands)+"\r\necho CMD_TEST_END\r\n",encoding="utf-8")
    result=subprocess.run(["cmd.exe","/d","/c",str(script)],env=env,capture_output=True,timeout=60)
    output=(result.stdout+result.stderr).decode("utf-8",errors="replace")
    if result.returncode!=0: raise RuntimeError("CMD test failed: "+str(result.returncode)+"\n"+output)
    return output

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
        lines=guide.splitlines()
        base=section(lines,"REM BEGIN CMD","REM BEGIN PREFLIGHT")
        preflight=section(lines,"REM BEGIN PREFLIGHT","REM END PREFLIGHT")
        install=section(lines,"REM BEGIN INSTALL","REM END INSTALL")
        activate=section(lines,"REM BEGIN ACTIVATE","REM END ACTIVATE")
        require(base and preflight and install and activate,"guide command sections")
        require(('set "WFAS_YEAR='+year+'"') in base,"guide has exact target Revit year")
        hash_lines=[line for line in lines if line.lower().startswith("certutil -hashfile ")]
        require(len(hash_lines)==4,"four SHA256 commands")
        expected_hash_targets=[
            f'"%WFAS_SOURCE%\\PAYLOAD\\{folder}.addin"',
            f'"%WFAS_SOURCE%\\PAYLOAD\\{folder}\\{bootstrap}"',
            f'"%WFAS_SOURCE%\\PAYLOAD\\{folder}\\seed.zip"',
            f'"%WFAS_SOURCE%\\PAYLOAD\\{folder}\\seed-release.txt"',
        ]
        for target in expected_hash_targets:
            require(any(target in line for line in hash_lines),"SHA256 command path "+target)
        require(not any(chr(36)+"{m." in line for line in hash_lines),"no unresolved guide template placeholders")
        require(not any("&" in line for line in base+preflight+install+activate),"one command per line; no command chaining")
        require(not any(chr(36)+"{m." in line for line in lines),"no unresolved guide template placeholders")
        commands_all=base+preflight+install+activate
        require(not any(line.strip().lower().startswith(("del ","erase ","rd /s","rmdir /s")) for line in commands_all),"no recursive or file deletion commands")
        require(not any(line.strip().lower().startswith(("copy /y","move /y")) for line in commands_all),"no forced overwrite switches")
        folder_move=next(i for i,line in enumerate(activate) if line.strip().lower().startswith("move ") and line.lower().endswith("\\"+folder.lower()+"\""))
        manifest_move=next(i for i,line in enumerate(activate) if line.strip().lower().startswith("move ") and line.lower().endswith("\\"+folder.lower()+".addin\""))
        require(folder_move<manifest_move,"addin manifest activates after Bootstrap folder")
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
        legacy2=local/"WFAS"/"Update2"/product/year;legacy2.mkdir(parents=True)
        output=run_cmd(tmp,commands,env)
        require("STOP: legacy Update2 store" in output,"legacy Update2 store blocks before copy")
        shutil.rmtree(legacy2)
        current=local/"WFAS"/"Update3"/product/year;current.mkdir(parents=True)
        output=run_cmd(tmp,commands,env)
        require("STOP: existing Update3 store" in output,"existing Update3 store blocks")
        shutil.rmtree(current)
        global_manifest=shared/(folder+".addin");global_manifest.write_text("global install",encoding="ascii")
        output=run_cmd(tmp,commands,env)
        require("STOP: global addin manifest exists" in output,"global install blocks")
        require(global_manifest.read_text(encoding="ascii")=="global install","global file untouched")
        global_manifest.unlink()
        if product=="WFAS_Tools":
            command_strip=shared/"WFAS.CommandStrip.dll";command_strip.write_bytes(b"prototype")
            output=run_cmd(tmp,commands,env)
            require("STOP: global Command Strip DLL exists" in output,"Command Strip prototype blocks Tools install")
            command_strip.unlink()
        if product=="WFAS_Tools":
            # Old folder names are detected for migration only; never used as destinations.
            for old_name in ("VKiPT_Utility","VKiPT_Utilities","VKiPT_Utility_B","VKiPT_Utilities_B"):
                for install_root in (dest,shared):
                    old_dir=install_root/old_name
                    old_dir.mkdir()
                    marker=old_dir/"keep.txt";marker.write_text("legacy",encoding="ascii")
                    output=run_cmd(tmp,commands,env)
                    require("STOP: legacy Tools install "+old_name in output,"legacy folder detected: "+str(old_dir))
                    require(marker.read_text(encoding="ascii")=="legacy","legacy folder untouched")
                    marker.unlink();old_dir.rmdir()
                    old_manifest=install_root/(old_name+".addin")
                    old_manifest.write_text("legacy manifest",encoding="ascii")
                    output=run_cmd(tmp,commands,env)
                    require("STOP: legacy Tools install "+old_name+".addin" in output,"legacy manifest detected: "+str(old_manifest))
                    require(old_manifest.read_text(encoding="ascii")=="legacy manifest","legacy manifest untouched")
                    old_manifest.unlink()
            require(not (dest/(folder+".addin")).exists(),"legacy preflight never activates new plugin")
        all_commands=[x.replace(server_literal,replacement) for x in base+preflight+install+activate]
        output=run_cmd(tmp,all_commands,env)
        require("1 file(s) copied" in output.lower(),"CMD copied payload")
        install_dir=dest/folder;addin=dest/(folder+".addin")
        require(addin.read_bytes()==(product_root/"PAYLOAD"/(folder+".addin")).read_bytes(),"manifest exact")
        expected_files={bootstrap,"seed.zip","seed-release.txt"}
        require({x.name for x in install_dir.iterdir()}==expected_files,"only allowlisted bootstrap payload")
        for name in expected_files: require((install_dir/name).read_bytes()==(product_root/"PAYLOAD"/folder/name).read_bytes(),"payload exact "+name)
        require(sibling.read_text(encoding="ascii")=="other product","other add-in untouched")
        require(not any(p.name.startswith(".WFAS_Update3_CMD_") for p in dest.iterdir()),"no stale staging folder")
        output=run_cmd(tmp,commands,env)
        require("STOP: user addin manifest already exists" in output,"repeat install blocked")
        require(addin.exists(),"repeat install did not remove manifest")

if __name__=="__main__":
    if len(sys.argv)!=7: raise SystemExit("test_cmd_install.py archive product folder bootstrap year version")
    main(*sys.argv[1:])
