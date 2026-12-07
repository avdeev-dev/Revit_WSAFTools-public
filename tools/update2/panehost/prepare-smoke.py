"""Build test-only package fixtures for hot updates under the current contract and a changed-loader rejection."""
import argparse
from pathlib import Path
import shutil
import zipfile
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from update2_package import produce

BOOTSTRAP = "bootstrap/VKiPT.Utilities.Bootstrap.dll"
LOADER = "version/VKiPT.Utilities.dll"
CORE = "version/VKiPT.Utilities.Core.dll"
ADDIN = "VKiPT_Utilities.addin"
REQUIRED = (BOOTSTRAP, LOADER, CORE, ADDIN)


def unique(root: Path, name: str) -> Path:
    matches = list(root.rglob(name))
    if len(matches) != 1:
        raise RuntimeError(f"Expected one {name} below {root}, found {len(matches)}")
    return matches[0]


def extract_stage(archive: Path, stage: Path):
    if stage.exists():
        shutil.rmtree(stage)
    stage.mkdir(parents=True)
    with zipfile.ZipFile(archive) as z:
        names = set(z.namelist())
        if not set(REQUIRED).issubset(names):
            raise RuntimeError(f"Candidate package missing paths: {sorted(set(REQUIRED)-names)}")
        for name in REQUIRED:
            target = stage / name
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(z.read(name))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--year", type=int, required=True)
    parser.add_argument("--base-dir", type=Path, required=True)
    parser.add_argument("--full-dir", type=Path, required=True)
    parser.add_argument("--hot-core-1", type=Path, required=True)
    parser.add_argument("--hot-core-2", type=Path, required=True)
    parser.add_argument("--changed-loader", type=Path, required=True)
    parser.add_argument("--changed-core", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--stage-root", type=Path, required=True)
    parser.add_argument("--commit", required=True)
    parser.add_argument("--base-version", required=True)
    parser.add_argument("--candidate-version", required=True)
    parser.add_argument("--hot-base-version", required=True)
    parser.add_argument("--hot-version-1", required=True)
    parser.add_argument("--hot-version-2", required=True)
    parser.add_argument("--changed-loader-version", required=True)
    a = parser.parse_args()

    base_stem = f"WFAS_Tools-v{a.base_version}-Revit{a.year}"
    base_zip = unique(a.base_dir, base_stem + ".zip")
    base_desc = unique(a.base_dir, base_stem + "-release.txt")
    full_stem = f"WFAS_Tools-v{a.candidate_version}-Revit{a.year}"
    full_zip = unique(a.full_dir, full_stem + ".zip")
    full_desc = unique(a.full_dir, full_stem + "-release.txt")

    if a.hot_base_version != a.candidate_version:
        raise RuntimeError("Hot baseline must be the exact full candidate installed by the preceding NextStart test.")
    if a.out.exists():
        shutil.rmtree(a.out)
    if a.stage_root.exists():
        shutil.rmtree(a.stage_root)
    a.out.mkdir(parents=True)
    a.stage_root.mkdir(parents=True)

    shutil.copyfile(base_zip, a.out / base_zip.name)
    shutil.copyfile(base_desc, a.out / base_desc.name)

    pair = a.out / "TEST_PAIR_ONLY"
    pair.mkdir()
    shutil.copyfile(full_zip, pair / full_zip.name)
    shutil.copyfile(full_desc, pair / full_desc.name)

    # After the real NextStart promotion, this exact candidate becomes the hot-test baseline.
    hot_base = a.out / "HOT_BASELINE"
    hot_base.mkdir()
    shutil.copyfile(full_zip, hot_base / full_zip.name)
    shutil.copyfile(full_desc, hot_base / full_desc.name)

    fields = full_desc.read_text(encoding="ascii").splitlines()
    if len(fields) != 4:
        raise RuntimeError("Unexpected candidate release descriptor")
    identity = fields[3].split("|")
    if len(identity) != 10 or identity[3] != "Alpha":
        raise RuntimeError("Candidate descriptor is not the expected Alpha contract")
    contract = int(identity[9])

    hot_dir = a.out / "TEST_HOT_ONLY"
    hot_dir.mkdir()
    for version, core_path in ((a.hot_version_1, a.hot_core_1), (a.hot_version_2, a.hot_core_2)):
        stage = a.stage_root / ("hot-" + version)
        extract_stage(full_zip, stage)
        (stage / CORE).write_bytes(core_path.read_bytes())
        produce(stage, hot_dir, "WFAS_Tools", a.year, version, "Alpha", a.commit, contract,
                BOOTSTRAP, LOADER, CORE, ADDIN)

    changed_dir = a.out / "TEST_LOADER_CHANGED"
    changed_dir.mkdir()
    stage = a.stage_root / ("loader-" + a.changed_loader_version)
    extract_stage(full_zip, stage)
    (stage / LOADER).write_bytes(a.changed_loader.read_bytes())
    (stage / CORE).write_bytes(a.changed_core.read_bytes())
    produce(stage, changed_dir, "WFAS_Tools", a.year, a.changed_loader_version, "Alpha", a.commit, contract,
            BOOTSTRAP, LOADER, CORE, ADDIN)

    stable_dir = a.out / "STABLE_CANDIDATE"
    stable_dir.mkdir()
    shutil.copyfile(base_zip, stable_dir / base_zip.name)
    stable_fields = list(base_desc.read_text(encoding="ascii").splitlines())
    stable_fields[1] = "v" + a.base_version
    stable_identity = stable_fields[3].split("|")
    stable_identity[3] = "Stable"
    stable_fields[3] = "|".join(stable_identity)
    with (stable_dir / base_desc.name).open("w", encoding="ascii", newline="\\n") as stable_file:
        stable_file.write("\\n".join(stable_fields) + "\\n")

    print("Prepared baseline -> real NextStart candidate; hot baseline -> two same-loader Core updates; changed-loader rejection; Stable identity.")
    print("Hot:", a.hot_base_version, "->", a.hot_version_1, "->", a.hot_version_2,
          "; changed Loader:", a.changed_loader_version)


if __name__ == "__main__":
    main()
