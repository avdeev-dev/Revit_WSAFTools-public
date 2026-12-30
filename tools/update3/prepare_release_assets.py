#!/usr/bin/env python3
"""Verify already-built CI artifacts and assemble exact GitHub Release assets.

This does not build, publish, retag or deploy anything. Both outer Actions
artifacts must be pinned by digest. The full install asset is the byte-exact
nested installer that passed Windows CMD checks, not another recompression.
"""
import argparse, hashlib, io, json, re, zipfile
from pathlib import Path
from verify_outer import main as verify_install

def require(ok,message):
    if not ok: raise ValueError(message)

def sha(data): return hashlib.sha256(data).hexdigest()

def zipfiles(data):
    with zipfile.ZipFile(io.BytesIO(data)) as z:
        names=z.namelist()
        require(z.testzip() is None and len(names)==len(set(names)),"Invalid or duplicate ZIP entry")
        require(all(not n.startswith('/') and '\\' not in n and '..' not in n.split('/') for n in names),"Unsafe ZIP path")
        return {n:z.read(n) for n in names if not n.endswith('/')}

def prepare(local,full,local_sha,full_sha,version,commit,pin_path,output):
    require(re.fullmatch(r'\d+\.\d+\.\d+',version) and re.fullmatch(r'[0-9a-f]{40}',commit),"Version/commit")
    local=Path(local).read_bytes();full=Path(full).read_bytes()
    require(sha(local)==local_sha and sha(full)==full_sha,"CI artifact digest mismatch")
    pin=json.loads(Path(pin_path).read_text(encoding='ascii'))
    require(pin['product']=='WFAS_Tools' and pin['revit']=='2024' and pin['bootstrap_version']=='3.0.1' and pin['contract']=='1',"Wrong pin identity")
    stem=f'WFAS_Tools-v{version}-Revit2024';root='LOCAL_UPDATE/WFAS_Tools/Revit2024/';path=root+version+'/'+stem
    tree=zipfiles(local);require(set(tree)=={path+'.zip',path+'-release.txt',root+'latest.txt'},"LOCAL_UPDATE exact inventory")
    inner=tree[path+'.zip'];descriptor=tree[path+'-release.txt'];require(descriptor==tree[root+'latest.txt'],"latest pointer/descriptor mismatch")
    lines=descriptor.decode('ascii').splitlines();require(len(lines)==4 and lines[:3]==['WFAS-UPDATE-3-RELEASE-1','v'+version,commit],"Wrong descriptor version/commit")
    fields=lines[3].split('|');require(len(fields)==9 and fields[:3]==['WFAS_Tools','2024',version] and all(re.fullmatch(r'[0-9a-f]{64}',s) for s in fields[3:8]),"Wrong descriptor fields")
    require(fields[3]==sha(inner) and fields[4]==pin['loader_sha256'] and fields[6]==pin['non_hot_sha256'] and fields[7]==pin['bootstrap_sha256'] and fields[8]==pin['contract'],"Package vs pinned identities")
    inner_files=zipfiles(inner);loader='version/VKiPT.Utilities.dll';core='version/VKiPT.Utilities.Core.dll';boot='bootstrap/VKiPT.Utilities.Bootstrap.Update3.dll';addin='WFAS_Tools.addin';sums='SHA256SUMS.txt'
    expected={loader,core,boot,addin};require(set(inner_files)==expected|{sums},"Inner allowlist")
    rows=[row.split('|',1) for row in inner_files[sums].decode('ascii').splitlines()];require(len(rows)==4 and all(len(r)==2 for r in rows),"Inner manifest rows")
    digest={name:h for h,name in rows};require(set(digest)==expected and all(sha(inner_files[n])==h for n,h in digest.items()),"Inner manifest SHA256 mismatch")
    require(digest[loader]==fields[4] and digest[core]==fields[5] and digest[boot]==fields[7] and sha((digest[addin]+'|'+addin+'\n').encode('ascii'))==fields[6],"Inner component identity mismatch")
    full_tree=zipfiles(full);nested=f'WFAS_Tools_{version}_Update3_CMD_InitialInstall_Revit2024_PILOT.zip';full_hash='FULL_INSTALL_SHA256.txt'
    require(nested in full_tree and full_hash in full_tree,"Missing verified full installer")
    install=full_tree[nested];verify_row=full_tree[full_hash].decode('ascii').strip().split(None,1)
    require(len(verify_row)==2 and verify_row[0].lower()==sha(install) and verify_row[1]==nested,"Full installer digest mismatch")
    install_tree=zipfiles(install);require(set(full_tree)==set(install_tree)|{nested,full_hash} and all(full_tree[n]==v for n,v in install_tree.items()),"Full wrapper vs installer differs")
    require(install_tree['PAYLOAD/WFAS_Tools/seed.zip']==inner and install_tree['PAYLOAD/WFAS_Tools/seed-release.txt']==descriptor,"Full/local seed identity differs")
    require(install_tree['PAYLOAD/WFAS_Tools/VKiPT.Utilities.Bootstrap.Update3.dll']==inner_files[boot] and install_tree['PAYLOAD/WFAS_Tools.addin']==inner_files[addin],"Full actual Bootstrap/manifest differs")
    info=dict(row.split('=',1) for row in install_tree['BUILD_INFO.txt'].decode('ascii').splitlines() if '=' in row)
    exact=dict(Product='WFAS_Tools',Version=version,Revit='2024',Commit=commit,BootstrapVersion='3.0.1',ComponentSourceCommit=pin['source_commit'],EmployeeRollout='false',EmployeeScripts='none')
    require(all(info.get(k)==v for k,v in exact.items()),"Full BUILD_INFO identity")
    for k,v in dict(BootstrapSHA256=fields[7],LoaderSHA256=fields[4],CoreSHA256=fields[5],SeedSHA256=fields[3],DescriptorSHA256=sha(descriptor)).items():require(info.get(k,'').lower()==v,"Full BUILD_INFO SHA256 "+k)
    output=Path(output);require(not output.exists(),"Fresh release output required");output.mkdir(parents=True)
    assets={f'WFAS_Tools_{version}_LOCAL_UPDATE_Revit2024.zip':local,f'WFAS_Tools_{version}_FullInstall_Revit2024.zip':install,stem+'.zip':inner,stem+'-release.txt':descriptor}
    for name,value in assets.items(): (output/name).write_bytes(value)
    verify_install(str(output/f'WFAS_Tools_{version}_FullInstall_Revit2024.zip'))
    manifest=''.join(f'{sha(data)}  {name}\n' for name,data in sorted(assets.items()))
    (output/'SHA256SUMS.txt').write_text(manifest,encoding='ascii',newline='\n')
    print('PASS exact local and full CI payloads, runtime ZIP/descriptor, component pins, CMD installer')
    for name,data in sorted(assets.items()):print(f'{sha(data)}  {name}  ({len(data)} bytes)')
    print(f'{sha(manifest.encode("ascii"))}  SHA256SUMS.txt')

if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--local',required=True);p.add_argument('--full',required=True);p.add_argument('--local-sha',required=True);p.add_argument('--full-sha',required=True);p.add_argument('--version',required=True);p.add_argument('--commit',required=True);p.add_argument('--pin',required=True);p.add_argument('--out',required=True);a=p.parse_args();prepare(a.local,a.full,a.local_sha,a.full_sha,a.version,a.commit,a.pin,a.out)
