param([Parameter(Mandatory=$true)][ValidateSet('2024','2025','2026','2027')][string]$RevitVersion)
$ErrorActionPreference='Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
$versionFile = Join-Path $root 'VERSION.txt'
$original = [IO.File]::ReadAllBytes($versionFile)
$version = [IO.File]::ReadAllText($versionFile).Trim()
$out = Join-Path $root 'acceptance'
if (Test-Path $out) { throw 'Acceptance output must be fresh' }
New-Item -ItemType Directory -Force "$out/candidate" | Out-Null
function Copy-Package([string]$v,[string]$kind) {
    $src = Join-Path $root "ci-output/Revit$RevitVersion"
    $name = ('VKiPT_Utilities_v{0}_Revit{1}.zip' -f $v,$RevitVersion)
    Copy-Item -LiteralPath (Join-Path $src $name) -Destination "$out/$kind"
    foreach ($file in @('SHA256.txt','BUILD_REPORT.txt')) {
        Copy-Item -LiteralPath (Join-Path $src $file) -Destination "$out/$kind"
    }
}
& "$root/tools/ci-build.ps1" -RevitVersion $RevitVersion -SimpleHotUpdate
Copy-Package $version 'candidate'
if ($version -ne '4.5.14') { return }
if ((Get-Content 'src/Loader/VERSION.txt' -Raw).Trim() -ne '4.5.13') { throw 'Unexpected pinned loader version' }
New-Item -ItemType Directory -Force "$out/baseline" | Out-Null
try {
    [IO.File]::WriteAllText($versionFile,"4.5.13" + [Environment]::NewLine,[Text.Encoding]::ASCII)
    & "$root/tools/ci-build.ps1" -RevitVersion $RevitVersion -SimpleHotUpdate
    Copy-Package '4.5.13' 'baseline'
    Add-Content "$out/baseline/BUILD_REPORT.txt" 'AcceptanceBaseline=true; same engineering source with baseline version; not an official channel artifact.'
} finally {
    [IO.File]::WriteAllBytes($versionFile,$original)
}
python -X utf8 "$root/tools/verify-acceptance-pair.py" 'WFAS_Tools' $RevitVersion '4.5.13' '4.5.14' $out
if ($LASTEXITCODE -ne 0) { throw 'Acceptance pair validation failed' }
