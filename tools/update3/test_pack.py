#!/usr/bin/env python3
import tempfile,sys,zipfile
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent))
import pack

def fixture(root):
    for relative,content in {pack.BOOTSTRAP:b"MZ bootstrap fixture",pack.LOADER:b"MZ loader fixture",
                             pack.CORE:b"MZ core fixture",pack.ADDIN:b"<RevitAddIns/>"}.items():
        path=root/relative;path.parent.mkdir(parents=True,exist_ok=True);path.write_bytes(content)

def reject(action,label):
    try:action()
    except (ValueError,FileExistsError):print("PASS Update3 pack: "+label)
    else:raise AssertionError(label)

def run():
    commit="a"*40
    with tempfile.TemporaryDirectory() as tmp:
        base=Path(tmp);s1=base/"stage1";s2=base/"stage2";s1.mkdir();s2.mkdir();fixture(s1);fixture(s2)
        a1,d1=pack.produce(s1,base/"out1",2024,"4.7.9",commit)
        a2,d2=pack.produce(s2,base/"out2",2024,"4.7.9",commit)
        assert a1.read_bytes()==a2.read_bytes() and d1.read_bytes()==d2.read_bytes()
        rows=d1.read_text("ascii").splitlines()
        assert rows[0]=="WFAS-UPDATE-3-RELEASE-1" and rows[1]=="v4.7.9" and rows[2]==commit
        assert len(rows)==4 and len(rows[3].split("|"))==9
        assert "Alpha" not in d1.read_text("ascii") and "Stable" not in d1.read_text("ascii")
        with zipfile.ZipFile(a1) as z:
            assert z.testzip() is None and set(z.namelist())==set(pack.PATHS)|{"SHA256SUMS.txt"}
            manifest=z.read("SHA256SUMS.txt").decode("ascii").splitlines()
            assert [x.split("|",1)[1] for x in manifest]==sorted(pack.PATHS)
        print("PASS Update3 pack: deterministic channel-free descriptor and canonical ZIP")
        bad=base/"bad";bad.mkdir();fixture(bad);(bad/"extra.txt").write_text("extra")
        reject(lambda:pack.produce(bad,base/"bad-out",2024,"4.7.9",commit),"unexpected staged file denied")
        reject(lambda:pack.produce(s1,base/"bad-commit",2024,"4.7.9","not-a-commit"),"invalid commit denied")
        reject(lambda:pack.produce(s1,base/"out1",2024,"4.7.9",commit),"existing output never overwritten")
    print("PASS Update3 pack regression suite")

if __name__=="__main__":run()
