#!/usr/bin/env python3
"""Developer-only staging for an independently reviewed net48 worker closure."""
import argparse
import hashlib
import os
from pathlib import Path
import re
import shutil
import stat
import tempfile
import unittest

EXE = "WFAS.MetadataWorker.exe"
REQUIRED = {EXE, EXE + ".config"}
PRODUCTS = {"WFAS_Tools": "VKiPT_Utilities", "PBCord": "PBCord"}
MAX_FILES = 32
MAX_FILE = 64 * 1024 * 1024
MAX_TOTAL = 128 * 1024 * 1024
NAME = re.compile(r"[A-Za-z0-9][A-Za-z0-9_.-]{0,100}", re.ASCII)
RESERVED = re.compile(r"(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)", re.I | re.ASCII)
DIGEST = re.compile(r"[0-9A-F]{64}", re.ASCII)


def allowed(name):
    return bool(NAME.fullmatch(name) and not RESERVED.match(name)
                and (name in REQUIRED or name.lower().endswith(".dll")))


def ordinary(path, directory=False):
    """Reject symlinks/reparse points in the path, including ancestors."""
    path = Path(os.path.abspath(path))
    for node in (path, *path.parents):
        info = node.lstat()
        if stat.S_ISLNK(info.st_mode) or getattr(info, "st_file_attributes", 0) & 0x400:
            raise ValueError("Reparse point: " + str(node))
        if node != path and not stat.S_ISDIR(info.st_mode):
            raise ValueError("Non-directory ancestor")
    if not (stat.S_ISDIR(info_for(path).st_mode) if directory else
            stat.S_ISREG(info_for(path).st_mode)):
        raise ValueError("Unexpected file type: " + str(path))
    return path


def info_for(path):
    return path.lstat()


def validate_names(names):
    names = list(names)
    if not 2 <= len(names) <= MAX_FILES or not REQUIRED.issubset(names):
        raise ValueError("Missing executable/config or invalid file count")
    if any(not allowed(n) for n in names) or len({n.lower() for n in names}) != len(names):
        raise ValueError("Unexpected or ambiguous worker filename")
    return sorted(names)


def scan(directory, destination=None):
    """Hash a flat closure; if copying, hash the exact bytes written."""
    directory = ordinary(directory, True)
    entries = {}
    with os.scandir(directory) as iterator:
        for entry in iterator:
            if len(entries) >= MAX_FILES:
                raise ValueError("Too many worker files")
            entries[entry.name] = Path(entry.path)
    names = validate_names(entries)
    total = 0
    hashes = {}
    for name in names:
        source = ordinary(entries[name])
        h = hashlib.sha256()
        size = 0
        with source.open("rb") as stream:
            out = (destination / name).open("xb") if destination is not None else None
            try:
                while True:
                    data = stream.read(1024 * 1024)
                    if not data:
                        break
                    size += len(data)
                    total += len(data)
                    if size > MAX_FILE or total > MAX_TOTAL:
                        raise ValueError("Worker closure size limit")
                    h.update(data)
                    if out is not None:
                        out.write(data)
            finally:
                if out is not None:
                    out.close()
        if size == 0:
            raise ValueError("Empty worker component")
        hashes[name] = h.hexdigest().upper()
    return hashes


def canonical(hashes):
    return "".join(hashes[n] + "|" + n + "\n" for n in sorted(hashes)).encode("ascii")


def approved_pins(path):
    path = ordinary(path)
    with path.open("rb") as stream:
        raw = stream.read(8193)
    if len(raw) > 8192:
        raise ValueError("Pin file too large")
    pins = {}
    for line in raw.decode("ascii").splitlines():
        digest, sep, name = line.partition("|")
        if not sep or not DIGEST.fullmatch(digest) or name in pins:
            raise ValueError("Malformed pin file")
        pins[name] = digest
    validate_names(pins)
    if raw != canonical(pins):
        raise ValueError("Noncanonical pin file")
    return pins


def stage(source, pins_path, output, product, year):
    if year != "2024" or product not in PRODUCTS:
        raise ValueError("Worker supports only Tools/PBCord Revit 2024")
    source = ordinary(source, True)
    pins_path = ordinary(pins_path)
    output = Path(os.path.abspath(output))
    ordinary(output.parent, True)
    if source == pins_path.parent or source in pins_path.parents:
        raise ValueError("Approved pins must be outside the worker directory")
    if output == source or source in output.parents or output in source.parents:
        raise ValueError("Output must be separate from source")
    pins = approved_pins(pins_path)
    if scan(source) != pins:
        raise ValueError("Source differs from approved closure")
    # A new staging root only. Never merge with an existing/live installation.
    output.mkdir()
    try:
        worker = output / PRODUCTS[product] / "MetadataWorker"
        worker.mkdir(parents=True)
        if scan(source, worker) != pins or scan(worker) != pins:
            raise ValueError("Copied closure differs from approved pins")
    except BaseException:
        shutil.rmtree(output)
        raise
    return worker


def embedded_pins(policy, product, year):
    """Read the exact canonical source literals compiled into the consumer."""
    if product not in PRODUCTS or year not in ("2024", "2025", "2026", "2027"):
        raise ValueError("Unsupported package target")
    policy = ordinary(policy)
    if policy.stat().st_size > 128 * 1024:
        raise ValueError("Pin policy source too large")
    text = policy.read_text(encoding="utf-8-sig")
    tables = {}
    pattern = r'^[ \t]*internal const string (Tools2024Pins|PBCord2024Pins) = "((?:[A-Za-z0-9_.|\-]|\\n)*)";[ \t]*$'
    for name, encoded in re.findall(pattern, text, re.MULTILINE):
        if name in tables:
            raise ValueError("Duplicate pin table")
        tables[name] = encoded.replace(r"\n", "\n")
    if set(tables) != {"Tools2024Pins", "PBCord2024Pins"}:
        raise ValueError("Missing canonical pin policy source")
    if year != "2024":
        return {}
    raw = tables["Tools2024Pins" if product == "WFAS_Tools" else "PBCord2024Pins"].encode("ascii")
    if not raw:
        return {}
    if len(raw) > 8192:
        raise ValueError("Pin table too large")
    pins = {}
    for line in raw.decode("ascii").splitlines():
        digest, sep, name = line.partition("|")
        if not sep or not DIGEST.fullmatch(digest) or name in pins:
            raise ValueError("Malformed embedded pin")
        pins[name] = digest
    validate_names(pins)
    if raw != canonical(pins):
        raise ValueError("Noncanonical embedded pins")
    return pins


def attach(stage_root, policy, product, year, runtime=None, require=False):
    """Add an approved closure before the outer package manifest is written."""
    pins = embedded_pins(policy, product, year)
    stage_root = ordinary(stage_root, True)
    if not re.fullmatch(r"(?:package-|ci-stage-)[0-9a-f]{32}|native-package", stage_root.name):
        raise ValueError("Not a recognized fresh build staging root")
    folder = PRODUCTS[product]
    plugin = ordinary(stage_root / folder, True)
    worker = plugin / "MetadataWorker"
    if worker.exists() or worker.is_symlink() or (stage_root / "SHA256SUMS.txt").exists():
        raise ValueError("Worker or package manifest already exists")
    if year != "2024":
        if runtime is not None:
            raise ValueError("No worker for this Revit year")
        return "not-applicable"
    if not pins:
        if runtime is not None or require:
            raise ValueError("Worker pins not accepted")
        return "legacy-review-only"
    if runtime is None:
        raise ValueError("Approved worker runtime required")
    runtime = ordinary(runtime, True)
    if runtime == stage_root or stage_root in runtime.parents or runtime in stage_root.parents:
        raise ValueError("Worker runtime must be outside the package stage")
    if scan(runtime) != pins:
        raise ValueError("Worker runtime differs from compiled pin policy")
    worker.mkdir()
    try:
        if scan(runtime, worker) != pins or scan(worker) != pins:
            raise ValueError("Worker copy differs from compiled pin policy")
    except BaseException:
        shutil.rmtree(worker)
        raise
    return "approved-closure"


class Fixtures(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.source = self.root / "source"
        self.source.mkdir()
        for name in (*REQUIRED, "System.Reflection.Metadata.dll"):
            (self.source / name).write_bytes(name.encode("ascii"))
        self.pins = self.root / "approved.txt"
        self.pins.write_bytes(canonical(scan(self.source)))
        self.output = self.root / "output"

    def run_stage(self, product="WFAS_Tools", year="2024"):
        return stage(self.source, self.pins, self.output, product, year)

    def test_exact_tools(self):
        self.assertEqual(self.run_stage(), self.output / "VKiPT_Utilities" / "MetadataWorker")
        self.assertEqual(scan(self.output / "VKiPT_Utilities" / "MetadataWorker"),
                         approved_pins(self.pins))

    def test_exact_pbcord(self):
        self.assertEqual(self.run_stage("PBCord"), self.output / "PBCord" / "MetadataWorker")

    def test_wrong_year_or_product(self):
        for product, year in (("PBCord", "2025"), ("WFAS_Calculations", "2024")):
            with self.assertRaises(ValueError):
                self.run_stage(product, year)
        self.assertFalse(self.output.exists())

    def test_extra_file(self):
        (self.source / "extra.dll").write_bytes(b"extra")
        with self.assertRaises(ValueError):
            self.run_stage()
        self.assertFalse(self.output.exists())

    def test_changed_file(self):
        (self.source / EXE).write_bytes(b"changed")
        with self.assertRaises(ValueError):
            self.run_stage()

    def test_missing_config(self):
        (self.source / (EXE + ".config")).unlink()
        with self.assertRaises(ValueError):
            self.run_stage()

    def test_existing_output(self):
        self.output.mkdir()
        marker = self.output / "keep"
        marker.write_bytes(b"keep")
        with self.assertRaises(FileExistsError):
            self.run_stage()
        self.assertEqual(marker.read_bytes(), b"keep")

    def test_unexpected_subdir(self):
        (self.source / "nested.dll").mkdir()
        with self.assertRaises(ValueError):
            self.run_stage()

    def test_pin_case_alias(self):
        raw = self.pins.read_bytes()
        self.pins.write_bytes(raw + b"A" * 64 + b"|system.reflection.metadata.dll\n")
        with self.assertRaises(ValueError):
            self.run_stage()

    def test_invalid_names(self):
        for name in ("CON.dll", "../evil.dll", "x.exe", "x.dll:stream", "x.dll."):
            self.assertFalse(allowed(name))

    def test_empty_component(self):
        (self.source / EXE).write_bytes(b"")
        with self.assertRaises(ValueError):
            self.run_stage()

    def test_noncanonical_pins(self):
        self.pins.write_bytes(self.pins.read_bytes().replace(b"\n", b"\r\n"))
        with self.assertRaises(ValueError):
            self.run_stage()

    def policy(self, pins=None):
        path = self.root / "MetadataWorkerPackage.cs"
        rows = canonical(pins).decode("ascii").replace("\n", r"\n") if pins else ""
        path.write_text('internal const string Tools2024Pins = "' + rows +
                        '";\ninternal const string PBCord2024Pins = "";\n', encoding="ascii")
        return path

    def build_stage(self):
        stage = self.root / ("package-" + "a" * 32)
        (stage / PRODUCTS["WFAS_Tools"]).mkdir(parents=True)
        return stage

    def test_attach_approved(self):
        stage = self.build_stage()
        pins = scan(self.source)
        self.assertEqual(attach(stage, self.policy(pins), "WFAS_Tools", "2024", self.source), "approved-closure")
        self.assertEqual(scan(stage / PRODUCTS["WFAS_Tools"] / "MetadataWorker"), pins)

    def test_attach_legacy(self):
        self.assertEqual(attach(self.build_stage(), self.policy(), "WFAS_Tools", "2024"), "legacy-review-only")

    def test_attach_required_without_pins(self):
        with self.assertRaises(ValueError):
            attach(self.build_stage(), self.policy(), "WFAS_Tools", "2024", require=True)

    def test_attach_runtime_without_pins(self):
        with self.assertRaises(ValueError):
            attach(self.build_stage(), self.policy(), "WFAS_Tools", "2024", self.source)

    def test_attach_approved_without_runtime(self):
        with self.assertRaises(ValueError):
            attach(self.build_stage(), self.policy(scan(self.source)), "WFAS_Tools", "2024")

    def test_attach_modern(self):
        stage = self.build_stage()
        policy = self.policy(scan(self.source))
        self.assertEqual(attach(stage, policy, "WFAS_Tools", "2027", require=True), "not-applicable")
        with self.assertRaises(ValueError):
            attach(stage, policy, "WFAS_Tools", "2027", self.source)

    def test_attach_after_manifest(self):
        stage = self.build_stage()
        (stage / "SHA256SUMS.txt").write_text("already written")
        with self.assertRaises(ValueError):
            attach(stage, self.policy(scan(self.source)), "WFAS_Tools", "2024", self.source)

    def test_attach_tampered_runtime(self):
        stage = self.build_stage()
        policy = self.policy(scan(self.source))
        (self.source / EXE).write_bytes(b"tampered")
        with self.assertRaises(ValueError):
            attach(stage, policy, "WFAS_Tools", "2024", self.source)
        self.assertFalse((stage / PRODUCTS["WFAS_Tools"] / "MetadataWorker").exists())

    def test_attach_malformed_policy(self):
        policy = self.policy()
        policy.write_text('internal const string Tools2024Pins = "bad";')
        with self.assertRaises(ValueError):
            attach(self.build_stage(), policy, "WFAS_Tools", "2024")

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="command", required=True)
    inventory = sub.add_parser("inventory", help="UNTRUSTED evidence for human review")
    inventory.add_argument("source", type=Path)
    prepare = sub.add_parser("stage", help="stage only against independently approved pins")
    prepare.add_argument("source", type=Path)
    prepare.add_argument("pins", type=Path)
    prepare.add_argument("output", type=Path)
    prepare.add_argument("--product", choices=sorted(PRODUCTS), required=True)
    prepare.add_argument("--year", choices=["2024"], required=True)
    add = sub.add_parser("attach", help="use exactly the consumer's embedded pins")
    add.add_argument("stage_root", type=Path)
    add.add_argument("policy", type=Path)
    add.add_argument("--product", choices=sorted(PRODUCTS), required=True)
    add.add_argument("--year", choices=["2024", "2025", "2026", "2027"], required=True)
    add.add_argument("--runtime", type=Path)
    add.add_argument("--require-approved", action="store_true")
    sub.add_parser("self-test")
    args = parser.parse_args()
    if args.command == "self-test":
        result = unittest.TextTestRunner(verbosity=2).run(
            unittest.defaultTestLoader.loadTestsFromTestCase(Fixtures))
        return 0 if result.wasSuccessful() else 1
    try:
        if args.command == "inventory":
            import sys
            sys.stdout.buffer.write(canonical(scan(args.source)))
        elif args.command == "attach":
            print(attach(args.stage_root, args.policy, args.product, args.year, args.runtime, args.require_approved))
        else:
            print(stage(args.source, args.pins, args.output, args.product, args.year))
        return 0
    except (OSError, ValueError) as error:
        parser.exit(1, "Rejected: " + str(error) + "\n")


if __name__ == "__main__":
    raise SystemExit(main())
