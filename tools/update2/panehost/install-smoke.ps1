$ErrorActionPreference = 'Stop'
$source = (Resolve-Path 'tasks-output/FULL_INSTALL').Path
$installer = Join-Path $source 'INSTALL.bat'
if (!(Test-Path $installer)) { throw 'Full-install BAT missing' }
$testRoot = Join-Path $env:RUNNER_TEMP ('WFAS_FullInstallSmoke_' + [guid]::NewGuid().ToString('N'))
$oldAppData = $env:APPDATA
$oldProgramData = $env:PROGRAMDATA
$oldLocalAppData = $env:LOCALAPPDATA
try {
    $profile = Join-Path $testRoot 'profile'
    $programData = Join-Path $testRoot 'programdata'
    $localAppData = Join-Path $testRoot 'localappdata'
    New-Item -ItemType Directory -Force $profile, $programData, $localAppData | Out-Null
    $env:APPDATA = $profile
    $env:PROGRAMDATA = $programData
    $env:LOCALAPPDATA = $localAppData
    $command = '"' + $installer + '" nopause'
    & $env:ComSpec /d /c $command
    if ($LASTEXITCODE -ne 0) { throw "Clean install failed: $LASTEXITCODE" }
    $dest = Join-Path $profile 'Autodesk\Revit\Addins\2024'
    $manifest = Join-Path $dest 'VKiPT_Utilities.addin'
    $bootstrap = Join-Path $dest 'VKiPT_Utilities\VKiPT.Utilities.Bootstrap.dll'
    $seed = Join-Path $dest 'VKiPT_Utilities\seed.zip'
    $descriptor = Join-Path $dest 'VKiPT_Utilities\seed-release.txt'
    $optIn = Join-Path $dest 'VKiPT_Utilities\seed-alpha.opt-in'
    foreach ($path in @($manifest, $bootstrap, $seed, $descriptor, $optIn)) {
        if (!(Test-Path $path -PathType Leaf)) { throw "Installed file missing: $path" }
    }
    if (!(Select-String -Path $manifest -SimpleMatch 'VKiPT.Utilities.Bootstrap.dll' -Quiet)) {
        throw 'Installed Revit manifest does not target Bootstrap'
    }
    $before = (Get-FileHash $seed -Algorithm SHA256).Hash
    & $env:ComSpec /d /c $command
    if ($LASTEXITCODE -eq 0) { throw 'Second install unexpectedly overwrote an existing install' }
    if ((Get-FileHash $seed -Algorithm SHA256).Hash -ne $before) { throw 'Repeat install changed installed files' }

    $env:APPDATA = Join-Path $testRoot 'stored-profile'
    $store = Join-Path $env:LOCALAPPDATA 'WFAS\Update21\WFAS_Tools\2024'
    New-Item -ItemType Directory -Force $store | Out-Null
    & $env:ComSpec /d /c $command
    if ($LASTEXITCODE -eq 0) { throw 'Existing Update2 store was unexpectedly overwritten' }
    $storedDest = Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2024'
    if (Test-Path $storedDest) { throw 'Existing Update2 store conflict touched Addins' }

    $tampered = Join-Path $testRoot 'tampered-package'
    New-Item -ItemType Directory -Force $tampered | Out-Null
    Copy-Item (Join-Path $source '*') $tampered -Recurse -Force
    $tamperedSeed = Join-Path $tampered 'MIGRATION_ALPHA_OPT_IN\VKiPT_Utilities\seed.zip'
    [IO.File]::AppendAllText($tamperedSeed, 'tamper')
    $env:APPDATA = Join-Path $testRoot 'tampered-profile'
    $env:LOCALAPPDATA = Join-Path $testRoot 'tampered-localappdata'
    New-Item -ItemType Directory -Force $env:APPDATA, $env:LOCALAPPDATA | Out-Null
    $tamperedInstaller = Join-Path $tampered 'INSTALL.bat'
    $tamperedCommand = '"' + $tamperedInstaller + '" nopause'
    & $env:ComSpec /d /c $tamperedCommand
    if ($LASTEXITCODE -eq 0) { throw 'Tampered seed was unexpectedly accepted' }
    $tamperedDest = Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2024'
    if (Test-Path $tamperedDest) { throw 'Tampered package touched the target Addins folder' }
    Write-Host 'PASS: clean-profile full installation'
    Write-Host 'PASS: repeat installation is refused without overwriting'
    Write-Host 'PASS: existing Update 2 store is refused without touching Addins'
    Write-Host 'PASS: tampered seed is rejected before touching Addins'
}
finally {
    $env:APPDATA = $oldAppData
    $env:PROGRAMDATA = $oldProgramData
    $env:LOCALAPPDATA = $oldLocalAppData
    if (Test-Path $testRoot) { Remove-Item $testRoot -Recurse -Force }
}
exit 0
