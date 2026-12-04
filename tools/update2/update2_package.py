"""CI-only WFAS Update 2.0 canonical ZIP + descriptor producer. Never publishes."""
import argparse
import hashlib
import os
from pathlib import Path, PurePosixPath
import re
import stat
import zipfile

MAX_FILE = 64 * 1024 * 1024
MAX_TOTAL = 128 * 1024 * 1024
MAX_MANIFEST = 64 * 1024
PRODUCTS = {"WFAS_Tools", "PBCord", "WFAS_Calculations"}
MANIFEST = "SHA256SUMS.txt"


def sha(data):
    return hashlib.sha256(data).hexdigest()


def validate_path(path, extensions):
    if len(path) > 200 or not re.fullmatch(r"[A-Za-z0-9_-][A-Za-z0-9_.-]*(/[A-Za-z0-9_-][A-Za-z0-9_.-]*)*", path):
        raise ValueError("Noncanonical file path")
    if PurePosixPath(path).suffix.lower() not in extensions:
        raise ValueError("Disallowed extension")
    for segment in path.split("/"):
        if len(segment) > 100 or segment.endswith(".") or re.match(r"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|$)", segment, re.I):
            raise ValueError("Reserved Windows path")
    if re.search(r"\.(exe|bat|cmd|ps1|msi|vbs|js|scr|com)(\.|/|$)", path, re.I):
        raise ValueError("Executable/script alias")
    return path


def ordinary(path):
    s = path.lstat()
    if stat.S_ISLNK(s.st_mode) or getattr(s, "st_file_attributes", 0) & 0x400:
        raise ValueError("Reparse point")
    return s


def inventory(root):
    result = {}
    ordinary(root)
    for parent, dirs, files in os.walk(root, followlinks=False):
        folder = Path(parent)
        for d in dirs:
            if not stat.S_ISDIR(ordinary(folder / d).st_mode):
                raise ValueError("Not a regular directory")
        for f in files:
            p = folder / f
            if not stat.S_ISREG(ordinary(p).st_mode):
                raise ValueError("Not a regular file")
            rel = p.relative_to(root).as_posix()
            if rel in result:
                raise ValueError("Duplicate file")
            result[rel] = p
    return result


def produce(stage, out, product, year, version, channel, commit, contract, bootstrap, loader, core, addin, extra=()):
    if product not in PRODUCTS or year not in range(2024, 2028) or channel not in {"Alpha", "Stable"}:
        raise ValueError("Invalid target")
    if not re.fullmatch(r"(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)", version) or version == "0.0.0" or any(int(x) > 2147483647 for x in version.split(".")):
        raise ValueError("Version must be canonical")
    if not re.fullmatch(r"[0-9a-f]{40}", commit) or not 1 <= contract <= 2147483647:
        raise ValueError("Commit or contract")
    bootstrap, loader, core = [validate_path(x, {".dll"}) for x in (bootstrap, loader, core)]
    addin = validate_path(addin, {".addin"})
    paths = [bootstrap, loader, core, addin] + [validate_path(x, {".dll", ".json", ".txt", ".xml", ".png", ".ico"}) for x in extra]
    folded = [p.lower() for p in paths]
    if len(paths) > 127 or len(set(folded)) != len(paths) or MANIFEST.lower() in folded or any(b.startswith(a + "/") for a in folded for b in folded):
        raise ValueError("Ambiguous layout")
    stage = Path(stage).absolute()
    out = Path(out).absolute()
    if out == stage or stage in out.parents or out in stage.parents:
        raise ValueError("Separate stage and output directories required")
    source = inventory(stage)
    if set(source) != set(paths):
        raise ValueError("Unexpected or missing staging file")
    data, hashes = {}, {}
    total = 0
    for rel in sorted(paths):
        p = source[rel]
        size = ordinary(p).st_size
        if not 0 < size <= MAX_FILE:
            raise ValueError("File size")
        with p.open("rb") as f:
            b = f.read(MAX_FILE + 1)
        if len(b) != size:
            raise ValueError("File changed")
        total += len(b)
        if total > MAX_TOTAL:
            raise ValueError("Expanded size")
        if rel.lower().endswith(".dll") and not b.startswith(b"MZ"):
            raise ValueError("DLL header")
        data[rel] = b
        hashes[rel] = sha(b)
    manifest = "".join(hashes[p] + "|" + p + "\n" for p in sorted(paths)).encode("ascii")
    if len(manifest) > MAX_MANIFEST or total + len(manifest) > MAX_TOTAL:
        raise ValueError("Manifest or expanded size")
    dependency = sha("".join(hashes[p] + "|" + p + "\n" for p in sorted(set(paths) - {bootstrap, loader, core})).encode("ascii"))
    stem = f"{product}-v{version}-Revit{year}"
    out.mkdir(parents=True, exist_ok=True)
    archive = out / (stem + ".zip")
    descriptor = out / (stem + "-release.txt")
    if archive.exists() or descriptor.exists():
        raise FileExistsError("Refusing to replace an existing output")
    created = []
    try:
        with archive.open("xb") as stream:
            created.append(archive)
            with zipfile.ZipFile(stream, "w", compression=zipfile.ZIP_DEFLATED, allowZip64=False) as z:
                for p, b in sorted(dict(data, **{MANIFEST: manifest}).items()):
                    info = zipfile.ZipInfo(p, (2000, 1, 1, 0, 0, 0))
                    info.create_system = 3
                    info.external_attr = (stat.S_IFREG | 0o644) << 16
                    info.compress_type = zipfile.ZIP_DEFLATED
                    z.writestr(info, b)
        if not 0 < archive.stat().st_size <= MAX_FILE:
            raise ValueError("Archive size")
        with zipfile.ZipFile(archive) as z:
            if z.testzip() is not None or set(z.namelist()) != set(paths) | {MANIFEST}:
                raise ValueError("Produced ZIP failed validation")
        archive_digest = sha(archive.read_bytes())
        tag = "v" + version + ("-alpha" if channel == "Alpha" else "")
        identity = "|".join([product, str(year), version, channel, archive_digest, hashes[loader], hashes[core], dependency, hashes[bootstrap], str(contract)])
        encoded = ("WFAS-UPDATE-2-RELEASE-1\n" + tag + "\n" + commit + "\n" + identity + "\n").encode("ascii")
        with descriptor.open("xb") as stream:
            created.append(descriptor)
            stream.write(encoded)
        return archive, descriptor
    except BaseException:
        for path in created:
            path.unlink(missing_ok=True)
        raise


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--stage", required=True)
    parser.add_argument("--out", required=True)
    parser.add_argument("--product", choices=sorted(PRODUCTS), required=True)
    parser.add_argument("--year", type=int, required=True)
    parser.add_argument("--version", required=True)
    parser.add_argument("--channel", choices=["Alpha", "Stable"], required=True)
    parser.add_argument("--commit", required=True)
    parser.add_argument("--contract", type=int, required=True)
    for name in ("bootstrap", "loader", "core", "addin"):
        parser.add_argument("--" + name, required=True)
    parser.add_argument("--extra", action="append", default=[])
    for path in produce(**vars(parser.parse_args())):
        print(sha(path.read_bytes()), path.name)
