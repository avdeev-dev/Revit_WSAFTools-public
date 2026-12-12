param([Parameter(Mandatory=$true)][ValidateSet('2024','2025','2026','2027')][string]$RevitVersion)
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '../..')
$version=(Get-Content VERSION.txt -Raw).Trim()
$loaderVersion=(Get-Content src/Loader/VERSION.txt -Raw).Trim()
$commit=$env:GITHUB_SHA
if($version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+ -or $commit -notmatch '^[0-9a-f]{40}$'){throw 'Unexpected product version or source commit'}
$checkedOutCommit=(& git rev-parse HEAD 2>$null)
if($LASTEXITCODE -ne 0 -or $checkedOutCommit.Trim() -cne $commit){throw 'Checked-out source commit differs from GITHUB_SHA'}
$outRoot='tasks-output/UPDATE3_CMD_INITIAL_INSTALL'
$out=Join-Path $outRoot "Revit$RevitVersion"
if(Test-Path $out){throw 'Fresh Update3 installer output required'}
New-Item -ItemType Directory -Force $out | Out-Null
dotnet build src/Core/VKiPT.Utilities.Core.csproj -c Release "-p:RevitVersion=$RevitVersion" '-p:DeployToRevit=false' --no-incremental
    if($LASTEXITCODE -ne 0){throw 'Core build failed'}
$core="src/Core/bin/Release/$RevitVersion/VKiPT.Utilities.Core.dll"
$bootstrapVersion='3.0.1'
$componentDir="tools/update3/components/Bootstrap-$bootstrapVersion/Loader-$loaderVersion/Revit$RevitVersion"
$pin=Get-Content (Join-Path $componentDir 'component.json') -Raw | ConvertFrom-Json
if($pin.product -cne 'WFAS_Tools' -or $pin.revit -cne $RevitVersion -or $pin.bootstrap_version -cne $bootstrapVersion -or $pin.loader_version -cne $loaderVersion -or $pin.contract -cne '1'){throw 'Pinned component identity mismatch'}
$loader=Join-Path $componentDir 'VKiPT.Utilities.dll'
$bootstrap=Join-Path $componentDir 'VKiPT.Utilities.Bootstrap.Update3.dll'
if((Get-FileHash $loader -Algorithm SHA256).Hash -ine $pin.loader_sha256 -or (Get-FileHash $bootstrap -Algorithm SHA256).Hash -ine $pin.bootstrap_sha256){throw 'Pinned component SHA256 mismatch'}
if([Reflection.AssemblyName]::GetAssemblyName((Resolve-Path $loader).Path).Version.ToString(3) -cne $loaderVersion -or [Reflection.AssemblyName]::GetAssemblyName((Resolve-Path $bootstrap).Path).Version.ToString(3) -cne $bootstrapVersion){throw 'Pinned component assembly version mismatch'}
Write-Host "PASS verified permanent component pins: Bootstrap $bootstrapVersion / Loader $loaderVersion / Revit $RevitVersion"
if(!(Test-Path $core -PathType Leaf)){throw "Missing Core: $core"}
$stage=Join-Path $env:RUNNER_TEMP ("WFAS_Update3_Tools_Stage_"+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force "$stage/bootstrap","$stage/version" | Out-Null
Copy-Item $core "$stage/version/VKiPT.Utilities.Core.dll"
Copy-Item 'tools/update3/WFAS_Tools.addin' "$stage/WFAS_Tools.addin"
Copy-Item $bootstrap "$stage/bootstrap/VKiPT.Utilities.Bootstrap.Update3.dll"
Copy-Item $loader "$stage/version/VKiPT.Utilities.dll"
python tools/update3/test_pack.py
if($LASTEXITCODE -ne 0){throw 'Update3 packer regression failed'}
$seedOut=Join-Path $env:RUNNER_TEMP ("WFAS_Update3_Seed_"+[guid]::NewGuid().ToString('N'))
python tools/update3/pack.py --stage $stage --out $seedOut --year ([int]$RevitVersion) --version $version --commit $commit --contract 1
if($LASTEXITCODE -ne 0){throw 'Update3 seed producer failed'}
$fields=((Get-Content (Join-Path $seedOut 'seed-release.txt'))[3] -split '\|')
if($fields[4] -cne $pin.loader_sha256 -or $fields[6] -cne $pin.non_hot_sha256 -or $fields[7] -cne $pin.bootstrap_sha256 -or $fields[8] -cne $pin.contract){throw 'Core-only package changed non-hot identity'}
Write-Host 'PASS Core-only package matches pinned non-hot SHA256 and contract'
$payload=Join-Path $out 'PAYLOAD'
$plugin=Join-Path $payload 'WFAS_Tools'
New-Item -ItemType Directory -Force $plugin | Out-Null
Copy-Item $bootstrap $plugin
Copy-Item (Join-Path $seedOut 'seed.zip') (Join-Path $plugin 'seed.zip')
Copy-Item (Join-Path $seedOut 'seed-release.txt') (Join-Path $plugin 'seed-release.txt')
Copy-Item 'tools/update3/WFAS_Tools.addin' (Join-Path $payload 'WFAS_Tools.addin')
$cmdGuide=(Get-Content 'tools/update3/CMD-INSTALL-RU.txt' -Raw).Replace('__REVIT_YEAR__',$RevitVersion).Replace('__PLUGIN_VERSION__',$version)
if($cmdGuide.Contains('__REVIT_YEAR__')){throw 'CMD guide Revit year token was not replaced'}
Set-Content (Join-Path $out 'CMD-INSTALL-RU.txt') $cmdGuide -Encoding utf8
$readme=(Get-Content 'tools/update3/README-RU.txt' -Raw).Replace('__REVIT_YEAR__',$RevitVersion).Replace('__PLUGIN_VERSION__',$version)
if($readme.Contains('__REVIT_YEAR__')){throw 'README Revit year token was not replaced'}
Set-Content (Join-Path $out 'README-RU.txt') $readme -Encoding utf8
Set-Content (Join-Path $out 'revit_version.txt') $RevitVersion -Encoding ascii
dotnet run --project tools/update3/Verify/Verify.csproj -c Release -- (Join-Path $plugin 'seed-release.txt') (Join-Path $plugin 'seed.zip') 'WFAS_Tools' $RevitVersion $commit
if($LASTEXITCODE -ne 0){throw 'C# Update3 package verification failed'}
$bootstrapHash=(Get-FileHash $bootstrap -Algorithm SHA256).Hash
$loaderHash=(Get-FileHash $loader -Algorithm SHA256).Hash
$coreHash=(Get-FileHash $core -Algorithm SHA256).Hash
$seedHash=(Get-FileHash (Join-Path $plugin 'seed.zip') -Algorithm SHA256).Hash
$descriptorHash=(Get-FileHash (Join-Path $plugin 'seed-release.txt') -Algorithm SHA256).Hash
@("Product=WFAS_Tools","Version=$version","Revit=$RevitVersion","Commit=$commit","BootstrapVersion=$bootstrapVersion","ComponentSourceCommit=$($pin.source_commit)",
  "BootstrapSHA256=$bootstrapHash","LoaderSHA256=$loaderHash","CoreSHA256=$coreHash",
  "SeedSHA256=$seedHash","DescriptorSHA256=$descriptorHash",
  "InstallMode=Update3 first-install via manual CMD commands","EmployeeRollout=false","EmployeeScripts=none",
  "No PowerShell/SDK/EXE dependency on employee workstation") | Set-Content (Join-Path $out 'BUILD_INFO.txt') -Encoding ascii
$rows=Get-ChildItem $out -File -Recurse | Sort-Object FullName | ForEach-Object {
  $relative=[IO.Path]::GetRelativePath($out,$_.FullName).Replace('/','\')
  "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash)|$relative"
}
$rows | Set-Content (Join-Path $out 'SHA256SUMS.txt') -Encoding ascii
$zipTemp=Join-Path $outRoot "WFAS_Tools_${version}_Update3_CMD_InitialInstall_Revit${RevitVersion}_PILOT.zip"
Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zipTemp -Force
python tools/update3/verify_outer.py $zipTemp
if($LASTEXITCODE -ne 0){throw 'Outer first-install package verification failed'}
python tools/update3/test_cmd_install.py $zipTemp 'WFAS_Tools' 'WFAS_Tools' 'VKiPT.Utilities.Bootstrap.Update3.dll' $RevitVersion $version
if($LASTEXITCODE -ne 0){throw 'Windows CMD first-install acceptance failed'}
$zip=Join-Path $out (Split-Path $zipTemp -Leaf)
Copy-Item $zipTemp $zip
Remove-Item $zipTemp -Force
"$((Get-FileHash $zip -Algorithm SHA256).Hash)  $(Split-Path $zip -Leaf)" | Set-Content (Join-Path $out 'FULL_INSTALL_SHA256.txt') -Encoding ascii
dotnet run --project tools/update3/Verify/Verify.csproj -c Release -- (Join-Path $plugin 'seed-release.txt') (Join-Path $plugin 'seed.zip') 'WFAS_Tools' $RevitVersion $commit --export-local-update
if($LASTEXITCODE -ne 0){throw 'LOCAL_UPDATE candidate export/readback failed'}
Remove-Item -LiteralPath $stage -Recurse -Force
Remove-Item -LiteralPath $seedOut -Recurse -Force
 -or $commit -notmatch '^[0-9a-f]{40}$'){throw 'Unexpected product version or source commit'}
$checkedOutCommit=(& git rev-parse HEAD 2>$null)
if($LASTEXITCODE -ne 0 -or $checkedOutCommit.Trim() -cne $commit){throw 'Checked-out source commit differs from GITHUB_SHA'}
$outRoot='tasks-output/UPDATE3_CMD_INITIAL_INSTALL'
$out=Join-Path $outRoot "Revit$RevitVersion"
if(Test-Path $out){throw 'Fresh Update3 installer output required'}
New-Item -ItemType Directory -Force $out | Out-Null
if($env:WFAS_HOT_BASELINE){
    dotnet build src/Core/VKiPT.Utilities.Core.csproj -c Release "-p:RevitVersion=$RevitVersion" '-p:DeployToRevit=false' --no-incremental
    if($LASTEXITCODE -ne 0){throw 'Core build failed'}
}else{
    & ./tools/ci-build.ps1 -RevitVersion $RevitVersion -SimpleHotUpdate
    if($LASTEXITCODE -ne 0){throw 'WFAS_Tools product build failed'}
    # The normal legacy/simple build deliberately omits the private net48 PE
    # closure. Update3 requires it for hot compatibility in Revit 2024.
    if($RevitVersion -eq '2024'){
        if($LASTEXITCODE -ne 0){throw 'Isolated Tools metadata build failed'}
        dotnet build src/Loader/VKiPT.Utilities.csproj -c Release "-p:RevitVersion=$RevitVersion" '-p:DeployToRevit=false' '-p:WFASUpdate2Metadata48=false' --no-incremental
        if($LASTEXITCODE -ne 0){throw 'Update3 Tools Loader metadata closure build failed'}
        $versionedLoader="src/Loader/bin/Release/$RevitVersion/VKiPT.Utilities.dll"
        $loaderHash=(Get-FileHash $versionedLoader -Algorithm SHA256).Hash
        dotnet build src/Loader/VKiPT.Utilities.csproj -c Release "-p:RevitVersion=$RevitVersion" '-p:DeployToRevit=false' '-p:WFASUpdate2Metadata48=false' '-p:PluginVersion=99.99.99' --no-incremental
        if($LASTEXITCODE -ne 0 -or (Get-FileHash $versionedLoader -Algorithm SHA256).Hash -ne $loaderHash){throw 'Update3 Loader changed with core-only version'}
    }
    & ./tools/update3/build-bootstrap.ps1 -RevitVersion $RevitVersion
    if($LASTEXITCODE -ne 0){throw 'Update3 Bootstrap build failed'}
}
$core="src/Core/bin/Release/$RevitVersion/VKiPT.Utilities.Core.dll"
$loader="src/Loader/bin/Release/$RevitVersion/VKiPT.Utilities.dll"
$bootstrap="src/Bootstrap/Update3/bin/Release/$RevitVersion/VKiPT.Utilities.Bootstrap.Update3.dll"
if(!(Test-Path $core -PathType Leaf)){throw "Missing Core: $core"}
$stage=Join-Path $env:RUNNER_TEMP ("WFAS_Update3_Tools_Stage_"+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force "$stage/bootstrap","$stage/version" | Out-Null
Copy-Item $core "$stage/version/VKiPT.Utilities.Core.dll"
Copy-Item 'tools/update3/WFAS_Tools.addin' "$stage/WFAS_Tools.addin"
# Hot-test packages carry the exact verified baseline non-hot binaries.
if($env:WFAS_HOT_BASELINE){
    python tools/update3/verify_hot_candidate.py --reuse $env:WFAS_HOT_BASELINE $stage 'WFAS_Tools' $RevitVersion '4.8.0' '4224511b8e30fbd8489b1903bf12bc47ed8f035b'
    if($LASTEXITCODE -ne 0){throw 'Pinned baseline reuse rejected'}
    $bootstrap=Join-Path $stage 'bootstrap/VKiPT.Utilities.Bootstrap.Update3.dll'
    $loader=Join-Path $stage 'version/VKiPT.Utilities.dll'
}else{
    Copy-Item $bootstrap "$stage/bootstrap/VKiPT.Utilities.Bootstrap.Update3.dll"
    Copy-Item $loader "$stage/version/VKiPT.Utilities.dll"
}
python tools/update3/test_pack.py
if($LASTEXITCODE -ne 0){throw 'Update3 packer regression failed'}
$seedOut=Join-Path $env:RUNNER_TEMP ("WFAS_Update3_Seed_"+[guid]::NewGuid().ToString('N'))
python tools/update3/pack.py --stage $stage --out $seedOut --year ([int]$RevitVersion) --version $version --commit $commit --contract 1
if($LASTEXITCODE -ne 0){throw 'Update3 seed producer failed'}
$payload=Join-Path $out 'PAYLOAD'
$plugin=Join-Path $payload 'WFAS_Tools'
New-Item -ItemType Directory -Force $plugin | Out-Null
Copy-Item $bootstrap $plugin
Copy-Item (Join-Path $seedOut 'seed.zip') (Join-Path $plugin 'seed.zip')
Copy-Item (Join-Path $seedOut 'seed-release.txt') (Join-Path $plugin 'seed-release.txt')
Copy-Item 'tools/update3/WFAS_Tools.addin' (Join-Path $payload 'WFAS_Tools.addin')
$cmdGuide=(Get-Content 'tools/update3/CMD-INSTALL-RU.txt' -Raw).Replace('__REVIT_YEAR__',$RevitVersion).Replace('__PLUGIN_VERSION__',$version)
if($cmdGuide.Contains('__REVIT_YEAR__')){throw 'CMD guide Revit year token was not replaced'}
Set-Content (Join-Path $out 'CMD-INSTALL-RU.txt') $cmdGuide -Encoding utf8
$readme=(Get-Content 'tools/update3/README-RU.txt' -Raw).Replace('__REVIT_YEAR__',$RevitVersion).Replace('__PLUGIN_VERSION__',$version)
if($readme.Contains('__REVIT_YEAR__')){throw 'README Revit year token was not replaced'}
Set-Content (Join-Path $out 'README-RU.txt') $readme -Encoding utf8
Set-Content (Join-Path $out 'revit_version.txt') $RevitVersion -Encoding ascii
dotnet run --project tools/update3/Verify/Verify.csproj -c Release -- (Join-Path $plugin 'seed-release.txt') (Join-Path $plugin 'seed.zip') 'WFAS_Tools' $RevitVersion $commit
if($LASTEXITCODE -ne 0){throw 'C# Update3 package verification failed'}
$bootstrapHash=(Get-FileHash $bootstrap -Algorithm SHA256).Hash
$loaderHash=(Get-FileHash $loader -Algorithm SHA256).Hash
$coreHash=(Get-FileHash $core -Algorithm SHA256).Hash
$seedHash=(Get-FileHash (Join-Path $plugin 'seed.zip') -Algorithm SHA256).Hash
$descriptorHash=(Get-FileHash (Join-Path $plugin 'seed-release.txt') -Algorithm SHA256).Hash
@("Product=WFAS_Tools","Version=$version","Revit=$RevitVersion","Commit=$commit","BootstrapVersion=3.0.1",
  "BootstrapSHA256=$bootstrapHash","LoaderSHA256=$loaderHash","CoreSHA256=$coreHash",
  "SeedSHA256=$seedHash","DescriptorSHA256=$descriptorHash",
  "InstallMode=Update3 first-install via manual CMD commands","EmployeeRollout=false","EmployeeScripts=none",
  "No PowerShell/SDK/EXE dependency on employee workstation") | Set-Content (Join-Path $out 'BUILD_INFO.txt') -Encoding ascii
$rows=Get-ChildItem $out -File -Recurse | Sort-Object FullName | ForEach-Object {
  $relative=[IO.Path]::GetRelativePath($out,$_.FullName).Replace('/','\')
  "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash)|$relative"
}
$rows | Set-Content (Join-Path $out 'SHA256SUMS.txt') -Encoding ascii
$zipTemp=Join-Path $outRoot "WFAS_Tools_${version}_Update3_CMD_InitialInstall_Revit${RevitVersion}_PILOT.zip"
Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zipTemp -Force
python tools/update3/verify_outer.py $zipTemp
if($LASTEXITCODE -ne 0){throw 'Outer first-install package verification failed'}
python tools/update3/test_cmd_install.py $zipTemp 'WFAS_Tools' 'WFAS_Tools' 'VKiPT.Utilities.Bootstrap.Update3.dll' $RevitVersion $version
if($LASTEXITCODE -ne 0){throw 'Windows CMD first-install acceptance failed'}
$zip=Join-Path $out (Split-Path $zipTemp -Leaf)
Copy-Item $zipTemp $zip
Remove-Item $zipTemp -Force
"$((Get-FileHash $zip -Algorithm SHA256).Hash)  $(Split-Path $zip -Leaf)" | Set-Content (Join-Path $out 'FULL_INSTALL_SHA256.txt') -Encoding ascii
dotnet run --project tools/update3/Verify/Verify.csproj -c Release -- (Join-Path $plugin 'seed-release.txt') (Join-Path $plugin 'seed.zip') 'WFAS_Tools' $RevitVersion $commit --export-local-update
if($LASTEXITCODE -ne 0){throw 'LOCAL_UPDATE candidate export/readback failed'}
Remove-Item -LiteralPath $stage -Recurse -Force
Remove-Item -LiteralPath $seedOut -Recurse -Force
