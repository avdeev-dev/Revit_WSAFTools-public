"""Build deterministic package fixtures for sequential hot, NextStart and rollback smoke tests."""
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
            raise RuntimeError(f"Baseline package missing paths: {sorted(set(REQUIRED)-names)}")
        for name in REQUIRED:
            target = stage / name
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(z.read(name))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--year", type=int, required=True)
    parser.add_argument("--base-dir", type=Path, required=True)
    parser.add_argument("--previous-dir", type=Path, required=True)
    parser.add_argument("--full-dir", type=Path, required=True)
    parser.add_argument("--current-core", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--stage-root", type=Path, required=True)
    parser.add_argument("--commit", required=True)
    parser.add_argument("--base-version", required=True)
    parser.add_argument("--hot-version", required=True)
    parser.add_argument("--candidate-version", required=True)
    a = parser.parse_args()

    stem = f"WFAS_Tools-v{a.base_version}-Revit{a.year}"
    base_zip = unique(a.base_dir, stem + ".zip")
    base_desc = unique(a.base_dir, stem + "-release.txt")
    prior_stem = f"WFAS_Tools-v{a.hot_version}-Revit{a.year}"
    prior_zip = unique(a.previous_dir, prior_stem + ".zip")
    full_stem = f"WFAS_Tools-v{a.candidate_version}-Revit{a.year}"
    full_zip = unique(a.full_dir, full_stem + ".zip")
    full_desc = unique(a.full_dir, full_stem + "-release.txt")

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

    with zipfile.ZipFile(prior_zip) as z:
        prior_core = z.read(CORE)
    current_core = a.current_core.read_bytes()
    hot_dir = a.out / "TEST_HOT_ONLY"
    hot_dir.mkdir()
    base_fields = base_desc.read_text(encoding="ascii").splitlines()
    if len(base_fields) != 4:
        raise RuntimeError("Unexpected baseline release descriptor")
    base_identity = base_fields[3].split("|")
    if len(base_identity) != 10 or base_identity[3] != "Alpha":
        raise RuntimeError("Baseline descriptor is not the expected Alpha contract")
    contract = int(base_identity[9])

    for version, core_bytes in ((a.hot_version, prior_core), (a.candidate_version, current_core)):
        stage = a.stage_root / version
        extract_stage(base_zip, stage)
        (stage / CORE).write_bytes(core_bytes)
        produce(stage, hot_dir, "WFAS_Tools", a.year, version, "Alpha", a.commit, contract,
                BOOTSTRAP, LOADER, CORE, ADDIN)

    stable_dir = a.out / "STABLE_CANDIDATE"
    stable_dir.mkdir()
    shutil.copyfile(base_zip, stable_dir / base_zip.name)
    stable_fields = list(base_fields)
    stable_fields[1] = "v" + a.base_version
    stable_identity = stable_fields[3].split("|")
    stable_identity[3] = "Stable"
    stable_fields[3] = "|".join(stable_identity)
    (stable_dir / base_desc.name).write_text("\n".join(stable_fields) + "\n", encoding="ascii")

    print("Prepared exact baseline, full NextStart candidate, sequential same-loader hot packages, and Stable identity.")
    print("Base:", base_zip.name, "; hot:", a.hot_version, "->", a.candidate_version, "; full:", full_zip.name)


if __name__ == "__main__":
    main()
