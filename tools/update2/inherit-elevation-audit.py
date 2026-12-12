"""Static acceptance checks for the inherit-elevation toggle state and one-shot activation."""
from pathlib import Path

root = Path(__file__).resolve().parents[2]

def read(path):
    return (root / path).read_text(encoding="utf-8-sig")

source = read("src/Loader/InheritElevation.cs")
tests = read("tools/network-tests/InheritElevationTests.cs")
program = read("tools/network-tests/Program.cs")
loader_project = read("src/Loader/VKiPT.Utilities.csproj")
test_project = read("tools/network-tests/NetworkTests.csproj")
workflow = read(".github/workflows/command-strip-4.7.0-wip.yml")
build = read("tools/update2/panehost/build.ps1")
verify = read("tools/update2/panehost/Verify/Program.cs")
baseline = read("tools/update2/panehost/baseline.json")

if "target.IsChecked = true;\n                        if (handler != null) handler.Execute(target);" not in source:
    raise SystemExit("Native toggle must be checked before invoking its command handler")
if "Activation.MarkInvoked(context);" not in source:
    raise SystemExit("One-shot activation latch is not marked after command execution")
if "if (!target.IsChecked) target.IsChecked = true;" not in source:
    raise SystemExit("Stale native checked state is not reasserted")
if "if (target == null || !target.IsEnabled || !target.IsVisible)" not in source or "Activation.Reset();" not in source:
    raise SystemExit("Activation latch is not reset when the contextual target disappears")
if "_lastPress" in source or "h.Execute(tb)" in source:
    raise SystemExit("Legacy repeated command execution remains")
if 'Button.ItemText = Enabled ? "Наследовать отметку: вкл" : "Наследовать отметку";' not in source:
    raise SystemExit("Plugin ribbon button does not expose a persistent on/off label")
print("PASS: native toggle state is set before command invocation")
print("PASS: one-shot activation latch prevents repeated command toggles")
print("PASS: missing/hidden/disabled contextual target resets the latch")
print("PASS: plugin ribbon button exposes explicit enabled label")

if "InheritElevationActivationGate" not in loader_project or "InheritElevationActivationGate" not in test_project:
    raise SystemExit("Shared activation gate is not linked into loader and tests")
if "InheritElevationTests.Run(Check);" not in program or "inherit-elevation-audit.py" not in workflow:
    raise SystemExit("Regression tests/audit are not wired into CI")
if "inherit elevation does not re-execute when AdWindows leaves IsChecked false" not in tests:
    raise SystemExit("Regression test for stale IsChecked is missing")
print("PASS: activation-gate regression tests are included in CI")

import json

candidate_version = read("VERSION.txt").strip()
try:
    major, minor, patch = (int(part) for part in candidate_version.split("."))
except ValueError:
    raise SystemExit("Candidate VERSION.txt must be a three-part numeric version")
# Current Update3 packages are independent of historical Update2 fixture versions.
# Legacy workflows retain the original pinned baseline checks when no flag is supplied.
import sys
if sys.argv[1:] == ["--update3"]:
    current_build = read("tools/update3/build-first-install.ps1")
    current_workflow = read(".github/workflows/unified-candidate.yml")
    if "$version=(Get-Content VERSION.txt -Raw).Trim()" not in current_build or "if($version -notmatch" not in current_build:
        raise SystemExit("Update3 build script must validate the current VERSION.txt")
    if "__PLUGIN_VERSION__" not in current_build or "Pinned component SHA256 mismatch" not in current_build:
        raise SystemExit("Update3 package must use dynamic version and checked component pins")
    if "inherit-elevation-audit.py --update3" not in current_workflow or "needs: ui-audit" not in current_workflow:
        raise SystemExit("Update3 regression audit must gate package generation")
    if "tools/update3/Verify/Verify.csproj" not in current_build or "--export-local-update" not in current_build:
        raise SystemExit("Update3 package verification and LOCAL_UPDATE export are missing")
    print(f"PASS: {candidate_version} Update3 build gate; historical Update2 fixture preserved")
    sys.exit(0)
if sys.argv[1:]:
    raise SystemExit("Unsupported audit arguments")

fixture = json.loads(baseline)
try:
    base_parts = tuple(int(part) for part in fixture["version"].split("."))
except (KeyError, ValueError):
    raise SystemExit("Pinned full-update baseline version is invalid")
if len(base_parts) != 3 or base_parts >= (major, minor, patch):
    raise SystemExit("Pinned full-update baseline must be older than the candidate")
expected_fixture = {
    "hotBaseVersion": candidate_version,
    "hotVersion1": f"{major}.{minor}.{patch + 1}",
    "hotVersion2": f"{major}.{minor}.{patch + 2}",
    "changedLoaderVersion": f"{major}.{minor}.{patch + 3}",
}
if f"if($v -ne '{candidate_version}'" not in build:
    raise SystemExit(f"Candidate build script does not validate VERSION {candidate_version}")
for key, value in expected_fixture.items():
    if fixture.get(key) != value:
        raise SystemExit(f"Hot-update fixture {key} must be {value}, got {fixture.get(key)}")
if "tasks-baseline tasks-package $Year $p.version $v $env:GITHUB_SHA" not in build or "x.Version==baseVersion&&y.Version==candidateVersion&&desc.Commit==a[5]" not in verify:
    raise SystemExit("Package smoke verifier still assumes a fixed baseline version")
print("PASS: package smoke verifier follows the pinned previous-to-candidate baseline")
print(f"PASS: {candidate_version} build gate and non-colliding hot-update fixture versions")
" not in current_build:
        raise SystemExit("Update3 build script must validate the current three-part VERSION.txt")
    if "__PLUGIN_VERSION__" not in current_build or "Pinned component SHA256 mismatch" not in current_build:
        raise SystemExit("Update3 package must use dynamic version and checked component pins")
    if "inherit-elevation-audit.py --update3" not in current_workflow or "needs: ui-audit" not in current_workflow:
        raise SystemExit("Update3 regression audit must gate package generation")
    if "tools/update3/Verify/Verify.csproj" not in current_build or "--export-local-update" not in current_build:
        raise SystemExit("Update3 package verification and LOCAL_UPDATE export are missing")
    print(f"PASS: {candidate_version} Update3 build gate; historical Update2 fixture preserved")
    sys.exit(0)
if sys.argv[1:]:
    raise SystemExit("Unsupported audit arguments")

fixture = json.loads(baseline)
try:
    base_parts = tuple(int(part) for part in fixture["version"].split("."))
except (KeyError, ValueError):
    raise SystemExit("Pinned full-update baseline version is invalid")
if len(base_parts) != 3 or base_parts >= (major, minor, patch):
    raise SystemExit("Pinned full-update baseline must be older than the candidate")
expected_fixture = {
    "hotBaseVersion": candidate_version,
    "hotVersion1": f"{major}.{minor}.{patch + 1}",
    "hotVersion2": f"{major}.{minor}.{patch + 2}",
    "changedLoaderVersion": f"{major}.{minor}.{patch + 3}",
}
if f"if($v -ne '{candidate_version}'" not in build:
    raise SystemExit(f"Candidate build script does not validate VERSION {candidate_version}")
for key, value in expected_fixture.items():
    if fixture.get(key) != value:
        raise SystemExit(f"Hot-update fixture {key} must be {value}, got {fixture.get(key)}")
if "tasks-baseline tasks-package $Year $p.version $v $env:GITHUB_SHA" not in build or "x.Version==baseVersion&&y.Version==candidateVersion&&desc.Commit==a[5]" not in verify:
    raise SystemExit("Package smoke verifier still assumes a fixed baseline version")
print("PASS: package smoke verifier follows the pinned previous-to-candidate baseline")
print(f"PASS: {candidate_version} build gate and non-colliding hot-update fixture versions")
