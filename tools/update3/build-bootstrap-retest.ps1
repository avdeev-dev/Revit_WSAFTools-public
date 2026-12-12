param([Parameter(Mandatory=$true)][ValidateSet('2024','2025','2026','2027')][string]$RevitVersion)
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '../..')
$targetVersion=(Get-Content VERSION.txt -Raw).Trim()
$version='4.8.0'
$commit=$env:GITHUB_SHA
if($targetVersion -ne '4.8.1' -or $commit -notmatch '^[0-9a-f]{40}$'){throw 'Unexpected product version or source commit'}
$checkedOutCommit=(& git rev-parse HEAD 2>$null)
if($LASTEXITCODE -ne 0 -or $checkedOutCommit.Trim() -cne $commit){throw 'Checked-out source commit differs from GITHUB_SHA'}
$outRoot='tasks-output/UPDATE3_CMD_INITIAL_INSTALL'
$out=Join-Path $outRoot "Revit$RevitVersion"
if(Test-Path $out){throw 'Fresh Update3 installer output required'}
New-Item -ItemType Directory -Force $out | Out-Null
if(!$env:WFAS_BOOTSTRAP_BASELINE -or !$env:WFAS_BOOTSTRAP_TARGET){throw 'Both pinned retest inputs are required'}
& ./tools/update3/build-bootstrap.ps1 -RevitVersion $RevitVersion
if($LASTEXITCODE -ne 0){throw 'Update3 Bootstrap build failed'}
$bootstrap="src/Bootstrap/Update3/bin/Release/$RevitVersion/VKiPT.Utilities.Bootstrap.Update3.dll"
$stage=Join-Path $env:RUNNER_TEMP ("WFAS_Update3_Tools_Stage_"+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force "$stage/bootstrap","$stage/version" | Out-Null
Copy-Item $bootstrap "$stage/bootstrap/VKiPT.Utilities.Bootstrap.Update3.dll"
Copy-Item 'tools/update3/WFAS_Tools.addin' "$stage/WFAS_Tools.addin"
python tools/update3/verify_hot_candidate.py --reuse-bootstrap $env:WFAS_BOOTSTRAP_BASELINE $stage 'WFAS_Tools' $RevitVersion $version '4224511b8e30fbd8489b1903bf12bc47ed8f035b'
if($LASTEXITCODE -ne 0){throw 'Pinned baseline reuse rejected'}
$loader=Join-Path $stage 'version/VKiPT.Utilities.dll'
$core=Join-Path $stage 'version/VKiPT.Utilities.Core.dll'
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
$cmdGuide=(Get-Content 'tools/update3/CMD-INSTALL-RU.txt' -Raw).Replace('__REVIT_YEAR__',$RevitVersion).Replace($targetVersion,$version)
if($cmdGuide.Contains('__REVIT_YEAR__')){throw 'CMD guide Revit year token was not replaced'}
Set-Content (Join-Path $out 'CMD-INSTALL-RU.txt') $cmdGuide -Encoding utf8
$readme=(Get-Content 'tools/update3/README-RU.txt' -Raw).Replace('__REVIT_YEAR__',$RevitVersion).Replace($targetVersion,$version)
if($readme.Contains('__REVIT_YEAR__')){throw 'README Revit year token was not replaced'}
$readme += "`r`nBootstrap 3.0.1: этот комплект предназначен для повторной приёмки. Не копируйте поверх действующей установки. Закройте Revit, сохраните старую папку продукта, .addin и его хранилище Update3 (только этот продукт/год) в резервной папке вне Addins/Update3; затем выполните чистую установку. Настройки источника/темы сохранены в резервной копии. Для проверки используйте отдельный LOCAL_UPDATE версии $targetVersion с Bootstrap 3.0.1; старые пакеты 3.0.0 несовместимы.`r`n"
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
  "CoreAndLoaderSourceCommit=4224511b8e30fbd8489b1903bf12bc47ed8f035b","BootstrapSHA256=$bootstrapHash","LoaderSHA256=$loaderHash","CoreSHA256=$coreHash",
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
# Retest target: reuse the previously accepted newer Core with the same new Bootstrap/Loader.
$baselineFields=((Get-Content (Join-Path $plugin 'seed-release.txt'))[3] -split '\|')
python tools/update3/verify_hot_candidate.py --reuse-bootstrap $env:WFAS_BOOTSTRAP_TARGET $stage 'WFAS_Tools' $RevitVersion $targetVersion '97d1b16c64a7d3dec87a102817ace991557b79e8'
if($LASTEXITCODE -ne 0){throw 'Pinned target reuse rejected'}
$targetOut=Join-Path $env:RUNNER_TEMP ("WFAS_Update3_Retest_"+[guid]::NewGuid().ToString('N'))
python tools/update3/pack.py --stage $stage --out $targetOut --year ([int]$RevitVersion) --version $targetVersion --commit $commit --contract 1
if($LASTEXITCODE -ne 0){throw 'Retest target package failed'}
$targetFields=((Get-Content (Join-Path $targetOut 'seed-release.txt'))[3] -split '\|')
foreach($i in @(4,6,7,8)){if($baselineFields[$i] -cne $targetFields[$i]){throw 'Retest non-hot identity differs'}}
if($baselineFields[5] -ceq $targetFields[5]){throw 'Retest Core must differ'}
dotnet run --project tools/update3/Verify/Verify.csproj -c Release -- (Join-Path $targetOut 'seed-release.txt') (Join-Path $targetOut 'seed.zip') 'WFAS_Tools' $RevitVersion $commit --export-local-update
if($LASTEXITCODE -ne 0){throw 'LOCAL_UPDATE retest export failed'}
Write-Host "PASS Bootstrap 3.0.1 retest pair: $version -> $targetVersion, same Bootstrap/Loader"
Remove-Item -LiteralPath $stage -Recurse -Force
Remove-Item -LiteralPath $seedOut -Recurse -Force
Remove-Item -LiteralPath $targetOut -Recurse -Force
