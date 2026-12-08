import argparse,json,os,sys,zipfile,shutil,stat
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from update2_package import produce,sha
from publish_folder import verify,publish,descriptor,require
ap=argparse.ArgumentParser()
ap.add_argument("--year",type=int,required=True)
ap.add_argument("--core",type=Path,required=True)
ap.add_argument("--loader",type=Path,required=True)
a=ap.parse_args()
p=json.loads(Path("tools/update2/panehost/baseline.json").read_text())
base=Path("tasks-baseline")
base.mkdir()
folder=Path("tasks-baseline-input/LOCAL_UPDATE/WFAS_Tools/Alpha")/f"Revit{a.year}"
stem=f"WFAS_Tools-v{p['version']}-Revit{a.year}"
old=base/(stem+".zip")
desc=base/(stem+"-release.txt")
shutil.copyfile(folder/p["version"]/(stem+".zip"),old)
shutil.copyfile(folder/p["version"]/(stem+"-release.txt"),desc)
require(desc.read_bytes()==(folder/"latest.txt").read_bytes(),"Baseline pointer mismatch")
shutil.copyfile(old,base/"seed.zip")
shutil.copyfile(desc,base/"seed-release.txt")
_,_,_,_,d,_=verify(old,desc)
x=descriptor(d)
require(x[:4]==["WFAS_Tools",str(a.year),p["version"],"Alpha"] and d.decode("ascii").splitlines()[2]==p["commit"] and x[9]=="1","Baseline identity")
bp,lp,cp,addin="bootstrap/VKiPT.Utilities.Bootstrap.dll","version/VKiPT.Utilities.dll","version/VKiPT.Utilities.Core.dll","VKiPT_Utilities.addin"
stage=Path("tasks-stage")
stage.mkdir()
with zipfile.ZipFile(old) as z:
    for name in (bp,lp,cp,addin):
        path=stage/name
        path.parent.mkdir(parents=True,exist_ok=True)
        path.write_bytes(z.read(name))
(stage/lp).write_bytes(a.loader.read_bytes())
(stage/cp).write_bytes(a.core.read_bytes())
v=Path("VERSION.txt").read_text().strip()
z,d=produce(stage,Path("tasks-package"),"WFAS_Tools",a.year,v,"Alpha",os.environ["GITHUB_SHA"],1,bp,lp,cp,addin)
_,_,_,_,raw,_=verify(z,d)
y=descriptor(raw)
require(y[8]==x[8] and y[7]==x[7] and y[9]==x[9] and y[5]!=x[5] and y[6]!=x[6],"Expected exact Bootstrap/manifest, changed Loader/Core")
out=Path("tasks-output")
out.mkdir()
root=out/"LOCAL_UPDATE"
root.mkdir()
publish(root.absolute(),z,d)
(out/"README-RU.txt").write_text(f"Тестовый пакет, не релиз. Для установленного WFAS_Tools {p['version']} / Alpha (Update 2); в пакете устанавливается кандидат {v}. Укажите полный путь к LOCAL_UPDATE в центре обновлений WFAS_Tools. Проверьте и установите {v}. Изменён Loader: требуется один перезапуск Revit. Не копируйте DLL вручную. Не публикуйте для сотрудников. Откат — к предыдущей принятой версии через центр обновлений с перезапуском. Сохраните прежний комплект. Новая командная строка Revit в CI не тестировалась. Перед запуском удалите только отдельный прототип WFAS.CommandStrip.dll и WFAS.CommandStrip.addin при закрытом Revit. См. docs/PROGRESS_4.7.md. На неизвестных сборках Revit ленты являются плавающими окнами. Не проверяйте экспериментальные обработчики на рабочей модели.\n",encoding="utf-8")

# A first-install package is distinct from LOCAL_UPDATE: Revit discovers the Bootstrap
# manifest, then Bootstrap verifies and seeds the exact candidate into the user store.
if a.year == 2024:
    full = out / "FULL_INSTALL"
    if full.exists():
        raise FileExistsError("Fresh full-install output required")
    migration = full / "MIGRATION_ALPHA_OPT_IN"
    plugin = migration / "VKiPT_Utilities"
    plugin.mkdir(parents=True)
    shutil.copyfile(stage / addin, migration / addin)
    shutil.copyfile(stage / bp, plugin / "VKiPT.Utilities.Bootstrap.dll")
    shutil.copyfile(z, plugin / "seed.zip")
    shutil.copyfile(d, plugin / "seed-release.txt")
    (plugin / "seed-alpha.opt-in").write_bytes(b"Alpha\n")
    (full / "revit_version.txt").write_text("2024\n", encoding="ascii")
    shutil.copyfile("tools/update2/panehost/install-full-2024.bat", full / "INSTALL.bat")
    shutil.copyfile("tools/update2/panehost/README-FULL-INSTALL-RU.txt", full / "README-RU.txt")
    build_info = (
        f"Product=WFAS_Tools\nVersion={v}\nLoaderVersion={v}\nRevit=2024\n"
        f"Channel=Alpha (explicit test opt-in)\nBranch={p['branch']}\nCommit={os.environ['GITHUB_SHA']}\n"
        f"BootstrapSHA256={sha((stage / bp).read_bytes())}\n"
        f"LoaderSHA256={sha((stage / lp).read_bytes())}\n"
        f"CoreSHA256={sha((stage / cp).read_bytes())}\n"
        f"SeedPackageSHA256={sha(z.read_bytes())}\n"
        "InstallMode=Bootstrap first-install migration; no legacy installer or PowerShell required\n"
    )
    (full / "BUILD_INFO.txt").write_text(build_info, encoding="ascii")

    # Verify the embedded seed ZIP and its descriptor before wrapping it.
    with zipfile.ZipFile(z) as seed:
        required_seed = {bp, lp, cp, addin, "SHA256SUMS.txt"}
        require(set(seed.namelist()) == required_seed, "Unexpected first-install seed layout")
        rows = [line.split("|", 1) for line in seed.read("SHA256SUMS.txt").decode("ascii").splitlines()]
        require(len(rows) == 4 and {row[1] for row in rows} == {bp, lp, cp, addin},
                "Seed SHA256 manifest layout")
        for digest, path in rows:
            require(sha(seed.read(path)) == digest, "Seed SHA256 mismatch: " + path)
        require(seed.read(addin) == (migration / addin).read_bytes(), "Seed manifest differs from installed manifest")
    identity = descriptor(raw)
    require(identity[:4] == ["WFAS_Tools", "2024", v, "Alpha"], "First-install identity")
    require(identity[4] == sha(z.read_bytes()), "First-install seed ZIP digest")
    require(identity[5] == sha((stage / lp).read_bytes()), "First-install Loader digest")
    require(identity[6] == sha((stage / cp).read_bytes()), "First-install Core digest")
    require(identity[8] == sha((stage / bp).read_bytes()), "First-install Bootstrap digest")
    require((plugin / "seed-release.txt").read_bytes() == raw, "First-install release descriptor")
    require((plugin / "seed-alpha.opt-in").read_bytes() == b"Alpha\n", "Explicit Alpha opt-in")
    require(b"VKiPT.Utilities.Bootstrap.dll" in (migration / addin).read_bytes(),
            "First-install manifest does not point to Bootstrap")
    require(not any("MetadataWorker" in name or name.lower().endswith((".exe", ".msi"))
                    for name in (bp, lp, cp, addin)), "Unexpected executable/worker in seed")

    # Hash every distributable file except the checksum list itself.
    checksum_rows = []
    for file in sorted(x for x in full.rglob("*") if x.is_file()):
        relative = file.relative_to(full).as_posix()
        checksum_rows.append(f"{sha(file.read_bytes())}|{relative.replace('/', chr(92))}\n")
    (full / "SHA256SUMS.txt").write_text("".join(checksum_rows), encoding="ascii")
    for line in (full / "SHA256SUMS.txt").read_text(encoding="ascii").splitlines():
        digest, relative = line.split("|", 1)
        file = full / relative.replace("\\", "/")
        require(file.is_file() and sha(file.read_bytes()) == digest, "Full-install checksum mismatch: " + relative)

    full_zip = out / f"WFAS_Tools_{v}_FULL_INSTALL_Revit2024_WIP.zip"
    with zipfile.ZipFile(full_zip, "w", compression=zipfile.ZIP_DEFLATED,
                         compresslevel=9, allowZip64=False) as archive:
        for file in sorted(x for x in full.rglob("*") if x.is_file()):
            relative = file.relative_to(full).as_posix()
            info = zipfile.ZipInfo(relative, (2000, 1, 1, 0, 0, 0))
            info.create_system = 3
            info.external_attr = (stat.S_IFREG | 0o644) << 16
            info.compress_type = zipfile.ZIP_DEFLATED
            archive.writestr(info, file.read_bytes())
    with zipfile.ZipFile(full_zip) as archive:
        require(archive.testzip() is None, "Full-install ZIP CRC check")
        require("INSTALL.bat" in archive.namelist() and "MIGRATION_ALPHA_OPT_IN/VKiPT_Utilities/seed.zip" in archive.namelist(),
                "Full-install ZIP is incomplete")
    (out / "FULL_INSTALL_SHA256.txt").write_text(
        f"{sha(full_zip.read_bytes())}  {full_zip.name}\n", encoding="ascii")

