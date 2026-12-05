import argparse,json,os,sys,zipfile,shutil
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from update2_package import produce,sha
from publish_folder import verify,publish,descriptor,require
ap=argparse.ArgumentParser()
ap.add_argument("--year",type=int,required=True)
ap.add_argument("--core",type=Path,required=True)
ap.add_argument("--loader",type=Path,required=True)
a=ap.parse_args()
p=json.loads(Path("tools/update2/tasks-docking/baseline.json").read_text())
base=Path("tasks-baseline")
base.mkdir()
folder=Path("tasks-baseline-input/MIGRATION_ALPHA_OPT_IN")/p["folder"]
shutil.copyfile(folder/"seed.zip",base/"seed.zip")
shutil.copyfile(folder/"seed-release.txt",base/"seed-release.txt")
stem=f"WFAS_Tools-v{p['version']}-Revit{a.year}"
old=base/(stem+".zip")
desc=base/(stem+"-release.txt")
shutil.copyfile(base/"seed.zip",old)
shutil.copyfile(base/"seed-release.txt",desc)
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
require((stage/bp).read_bytes()==(folder/"VKiPT.Utilities.Bootstrap.dll").read_bytes(),"Installed seed Bootstrap mismatch")
require((stage/addin).read_bytes()==(folder.parent/addin).read_bytes(),"Installed manifest mismatch")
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
(out/"README-RU.txt").write_text("Тестовый пакет, не релиз. Только для установленного Update 2.1 / Alpha. Укажите полный путь к LOCAL_UPDATE в центре обновлений WFAS_Tools. Проверьте и установите 4.5.22. Изменён Loader: требуется один перезапуск Revit. Не копируйте DLL вручную. Не публикуйте для сотрудников. Откат — к предыдущей принятой версии через центр обновлений с перезапуском. Сохраните прежний комплект. Нативная стыковка Revit в CI не тестировалась.\n",encoding="utf-8")
