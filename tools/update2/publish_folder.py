"""Admin-only folder publisher for Update 2.1; no client tools or credentials."""
import argparse
import io
import os
from pathlib import Path
import re
import shutil
import stat
import uuid
import zipfile
from update2_package import sha, ordinary, MAX_FILE, MAX_TOTAL, MANIFEST

LAYOUTS = {
    "WFAS_Tools": ("VKiPT.Utilities.Bootstrap", "VKiPT.Utilities", "VKiPT.Utilities.Core", "VKiPT_Utilities.addin"),
    "PBCord": ("PBCord.Bootstrap", "PBCord.Loader", "PBCord", "PBCord.addin"),
    "WFAS_Calculations": ("WFAS.Calculations.Bootstrap", "WFAS.Calculations.Loader", "WFAS.Calculations.Core", "WFAS_Calculations.addin"),
}

def require(ok, reason):
    if not ok:
        raise ValueError(reason)

def version(text):
    require(re.fullmatch(r"(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)", text) is not None, "Noncanonical version")
    value = tuple(map(int, text.split(".")))
    require(value != (0, 0, 0) and all(x <= 2147483647 for x in value), "Invalid version")
    return value

def read(path, limit):
    s = ordinary(path)
    require(stat.S_ISREG(s.st_mode) and 0 < s.st_size <= limit, "Invalid file")
    with path.open("rb") as stream:
        data = stream.read(limit + 1)
    require(len(data) == s.st_size, "Changed file")
    return data

def descriptor(data):
    rows = data.decode("ascii").split("\n")
    require(len(rows) == 5 and rows[0] == "WFAS-UPDATE-2-RELEASE-1" and rows[-1] == "", "Invalid descriptor")
    fields = rows[3].split("|")
    require(len(fields) == 10, "Invalid descriptor fields")
    product, year, v, channel, archive, loader, core, dependency, bootstrap, contract = fields
    require(product in LAYOUTS and year in {"2024", "2025", "2026", "2027"} and channel in {"Alpha", "Stable"}, "Invalid target")
    version(v)
    require(rows[1] == "v" + v + ("-alpha" if channel == "Alpha" else "") and re.fullmatch(r"[0-9a-f]{40}", rows[2]), "Invalid source")
    require(all(re.fullmatch(r"[0-9a-f]{64}", x) for x in fields[4:9]), "Invalid hashes")
    require(re.fullmatch(r"[1-9]\d*", contract) and int(contract) <= 2147483647, "Invalid contract")
    return fields

def verify(zip_path, descriptor_path):
    d = read(descriptor_path, 4096)
    p, y, v, ch, zh, lh, co, dep, bh, _ = descriptor(d)
    stem = f"{p}-v{v}-Revit{y}"
    require(zip_path.name == stem + ".zip" and descriptor_path.name == stem + "-release.txt", "Invalid filenames")
    data = read(zip_path, MAX_FILE)
    require(sha(data) == zh, "ZIP SHA256 mismatch")
    b, l, c, a = LAYOUTS[p]
    paths = ["bootstrap/" + b + ".dll", "version/" + l + ".dll", "version/" + c + ".dll", a]
    with zipfile.ZipFile(io.BytesIO(data)) as z:
        infos = z.infolist()
        require(len(infos) == 5 and set(z.namelist()) == set(paths) | {MANIFEST}, "Unexpected ZIP contents")
        require(all(0 < i.file_size <= MAX_FILE and not stat.S_ISLNK(i.external_attr >> 16) and not i.is_dir() for i in infos) and sum(i.file_size for i in infos) <= MAX_TOTAL, "Invalid ZIP entries")
        hashes = {name: sha(z.read(name)) for name in paths}
        require(z.read(MANIFEST) == "".join(hashes[x] + "|" + x + "\n" for x in sorted(paths)).encode("ascii"), "Internal manifest mismatch")
        require([bh, lh, co, dep] == [hashes[paths[0]], hashes[paths[1]], hashes[paths[2]], sha((hashes[a] + "|" + a + "\n").encode("ascii"))], "DLL identity mismatch")
    return p, y, v, ch, d, data

def mkdir_checked(path):
    # Root should already be an approved administrative folder. Do not follow
    # symlinks/junctions within its existing ancestor chain.
    for entry in reversed((path,) + tuple(path.parents)):
        if entry.exists():
            require(stat.S_ISDIR(ordinary(entry).st_mode), "Not a normal directory")
        else:
            entry.mkdir()
            require(stat.S_ISDIR(ordinary(entry).st_mode), "Not a normal directory")

def write_new(path, data):
    with path.open("xb") as f:
        f.write(data)
        f.flush()
        os.fsync(f.fileno())

def publish(root, zip_path, descriptor_path):
    require(root.is_absolute() and root.is_dir(), "Specify an existing absolute update root")
    p, y, v, ch, d, data = verify(zip_path, descriptor_path)
    target = root / p / ch / ("Revit" + y)
    mkdir_checked(target)
    lock = target / ".publish.lock"
    lock.mkdir()  # single publisher; no automatic deletion of a pre-existing lock
    stage = target / (".stage-" + uuid.uuid4().hex)
    temp = target / (".latest-" + uuid.uuid4().hex)
    final = target / v
    pointer = target / "latest.txt"
    try:
        if pointer.exists():
            old = read(pointer, 4096)
            old_fields = descriptor(old)
            require(old_fields[0:2] == [p, y] and old_fields[3] == ch, "Existing pointer targets another channel")
            require(version(v) >= version(old_fields[2]), "Automatic downgrade denied")
            if version(v) == version(old_fields[2]):
                require(old == d, "Published version cannot be overwritten")
        if final.exists():
            require(stat.S_ISDIR(ordinary(final).st_mode), "Invalid version directory")
            require({x.name for x in final.iterdir()} == {zip_path.name, descriptor_path.name}, "Existing version is incomplete or contains extra files")
            require(read(final / zip_path.name, MAX_FILE) == data and read(final / descriptor_path.name, 4096) == d, "Immutable package conflict")
        else:
            stage.mkdir()
            write_new(stage / zip_path.name, data)
            write_new(stage / descriptor_path.name, d)
            verify(stage / zip_path.name, stage / descriptor_path.name)
            stage.rename(final)
        write_new(temp, d)
        # Same-directory replace after all immutable data is visible.
        os.replace(temp, pointer)
        require(read(pointer, 4096) == d, "Pointer readback mismatch")
        print(f"Published folder candidate: {p} {ch} {y} {v}")
    finally:
        if stage.exists():
            shutil.rmtree(stage)
        if temp.exists():
            temp.unlink()
        lock.rmdir()

if __name__ == "__main__":
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--root", required=True, type=Path)
    ap.add_argument("--zip", required=True, type=Path)
    ap.add_argument("--descriptor", required=True, type=Path)
    args = ap.parse_args()
    publish(args.root, args.zip, args.descriptor)
