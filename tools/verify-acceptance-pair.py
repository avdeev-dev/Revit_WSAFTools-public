import hashlib, pathlib, re, sys, zipfile
product,year,old,new,root=sys.argv[1:]
root=pathlib.Path(root)
if not __debug__: raise RuntimeError("Run without -O")
assert year in {"2024","2025","2026","2027"}
if product=="WFAS_Tools":
    prefix="VKiPT_Utilities"
    core=prefix+"/VKiPT.Utilities.Core.dll"
    loader=prefix+"/VKiPT.Utilities.dll"
    optional={prefix+"/VKiPT.Utilities.Core.pdb"}
    required={core,loader,prefix+".addin",prefix+"_B.addin","INSTALL.bat","UNINSTALL.bat","ROLLBACK.bat","revit_version.txt"}
elif product=="PBCord":
    prefix="PBCord"
    core="PBCord/PBCord.dll"
    loader="PBCord/PBCord.Loader.dll"
    optional=set()
    required={core,loader,"PBCord.addin"}
else: raise ValueError(product)
def sha(b): return hashlib.sha256(b).hexdigest()
def check(kind,version):
    folder=root/kind
    name=f"{prefix}_v{version}_Revit{year}.zip"
    archive=folder/name
    line=(folder/"SHA256.txt").read_text(encoding="utf-8-sig").strip()
    assert re.fullmatch(r"[a-fA-F0-9]{64}  "+re.escape(name),line)
    digest=sha(archive.read_bytes())
    assert digest==line.split()[0].lower(),"Outer hash mismatch"
    with zipfile.ZipFile(archive) as z:
        assert z.testzip() is None,"ZIP CRC"
        data={};seen=set()
        for entry in z.infolist():
            n=entry.filename.replace("\\","/")
            assert not n.startswith("/") and not any(c in (".","..") for c in n.split("/")) and ":" not in n,n
            assert "metadataworker" not in n.lower(),n
            if entry.is_dir(): continue
            assert n.lower() not in seen,n
            seen.add(n.lower());data[n]=z.read(entry)
        files=set(data)-{"SHA256SUMS.txt"}
        assert required<=files<=required|optional,files
        covered=set()
        for row in data["SHA256SUMS.txt"].decode("ascii").splitlines():
            d,n=row.split("|");n=n.replace("\\","/")
            assert n in files and n not in covered,n
            assert re.fullmatch(r"[0-9a-fA-F]{64}",d) and sha(data[n])==d.lower(),n
            covered.add(n)
        assert covered==files,"Incomplete internal manifest"
        if product=="WFAS_Tools": assert data["revit_version.txt"].decode("ascii").strip()==year
        assert data[core][:2]==data[loader][:2]==b"MZ"
        return data,digest
b,bh=check("baseline",old)
n,nh=check("candidate",new)
exclude={core,"SHA256SUMS.txt"}|optional
assert set(b)-exclude==set(n)-exclude,"Non-core layout changed"
for key in set(b)-exclude:
    assert b[key]==n[key],f"Non-core bytes changed: {key}"
assert b[core]!=n[core],"Core must differ"
report="\n".join([f"Product={product}",f"Revit={year}",f"Baseline={old}",f"Candidate={new}",f"BaselineSHA256={bh.upper()}",f"CandidateSHA256={nh.upper()}",f"LoaderSHA256={sha(b[loader]).upper()}","NonCoreBytesIdentical=PASS","OuterAndInnerSHA256=PASS","MetadataWorkerAbsent=PASS","LiveRevitAcceptance=NOT_RUN"])+"\n"
(root/"PAIR_REPORT.txt").write_text(report,encoding="utf-8")
print(report)
