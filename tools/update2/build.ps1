param([Parameter(Mandatory=$true)][ValidateSet('2024','2025','2026','2027')][string]$RevitVersion)
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '../..')
$v=(Get-Content VERSION.txt -Raw).Trim()
$lv=(Get-Content src/Loader/VERSION.txt -Raw).Trim()
if($v -notmatch '^\d+\.\d+\.\d+
$root=Join-Path (Get-Location) 'update2-output'
$out=Join-Path $root "Revit$RevitVersion"
if(Test-Path $out){throw 'Fresh output required'}
New-Item -ItemType Directory -Force $out | Out-Null
if($RevitVersion -eq '2024'){
  dotnet build tools/update2/Metadata48/Metadata48.csproj -c Release --no-incremental
  if($LASTEXITCODE -ne 0){throw 'Isolated metadata DLL build failed'}
}
function Build-Project([string]$Project,[string]$ProductVersion,[string]$LoaderVersion) {
  dotnet build $Project -c Release "-p:RevitVersion=$RevitVersion" '-p:DeployToRevit=false' "-p:PluginVersion=$ProductVersion" "-p:LoaderVersion=$LoaderVersion" "-p:WFASUpdate2Metadata48=$($RevitVersion -eq '2024')" --no-incremental
  if($LASTEXITCODE -ne 0){throw "Build failed: $Project"}
}
$bootProject='src/Bootstrap/VKiPT.Utilities.Bootstrap.csproj'
$bootDll="src/Bootstrap/bin/Release/$RevitVersion/VKiPT.Utilities.Bootstrap.dll"
Build-Project $bootProject $v $lv
$bootHash=(Get-FileHash $bootDll -Algorithm SHA256).Hash
function Pack([string]$Version,[string]$LoaderVersion,[string]$Destination,[string]$StageName,[string]$Channel='Alpha') {
  $stage=Join-Path $root "$StageName-$RevitVersion"
  if(Test-Path $stage){throw 'Fresh stage required'}
  New-Item -ItemType Directory -Force "$stage/bootstrap","$stage/version" | Out-Null
  Build-Project 'src/Core/VKiPT.Utilities.Core.csproj' $Version $LoaderVersion
  Build-Project 'src/Loader/VKiPT.Utilities.csproj' $Version $LoaderVersion
  $assemblies=@(
    @{Path=$bootDll;Target='bootstrap';Version='2.1.0.0'},
    @{Path="src/Loader/bin/Release/$RevitVersion/VKiPT.Utilities.dll";Target='version';Version="$LoaderVersion.0"},
    @{Path="src/Core/bin/Release/$RevitVersion/VKiPT.Utilities.Core.dll";Target='version';Version="$Version.0"})
  foreach($a in $assemblies){
    if(!(Test-Path $a.Path -PathType Leaf)){throw "Missing DLL: $($a.Path)"}
    if([Reflection.AssemblyName]::GetAssemblyName((Resolve-Path $a.Path).Path).Version.ToString() -ne $a.Version){throw "Unexpected DLL version: $($a.Path)"}
    Copy-Item $a.Path "$stage/$($a.Target)/"
  }
  Copy-Item tools/update2/VKiPT_Utilities.addin "$stage/VKiPT_Utilities.addin"
  python tools/update2/update2_package.py --stage $stage --out $Destination --product WFAS_Tools --year $RevitVersion --version $Version --channel $Channel --commit $env:GITHUB_SHA --contract 1 --bootstrap bootstrap/VKiPT.Utilities.Bootstrap.dll --loader version/VKiPT.Utilities.dll --core version/VKiPT.Utilities.Core.dll --addin VKiPT_Utilities.addin
  if($LASTEXITCODE -ne 0){throw 'Package creation failed'}
}
Pack $v $lv $out 'initial'
# Promote the exact same bytes in this fixture, not a second compilation.
$stableStage=Join-Path $root "initial-$RevitVersion"
python tools/update2/update2_package.py --stage $stableStage --out "$out/STABLE_CANDIDATE" --product WFAS_Tools --year $RevitVersion --version $v --channel Stable --commit $env:GITHUB_SHA --contract 1 --bootstrap bootstrap/VKiPT.Utilities.Bootstrap.dll --loader version/VKiPT.Utilities.dll --core version/VKiPT.Utilities.Core.dll --addin VKiPT_Utilities.addin
if($LASTEXITCODE -ne 0){throw 'Stable fixture creation failed'}
Build-Project $bootProject $next $next
if((Get-FileHash $bootDll -Algorithm SHA256).Hash -ne $bootHash){throw 'Bootstrap changed for product-version-only build'}
Pack $next $next "$out/TEST_PAIR_ONLY" 'next'
Pack $hot1 $lv "$out/TEST_HOT_ONLY" 'hot1'
Pack $hot2 $lv "$out/TEST_HOT_ONLY" 'hot2'
$tf=switch($RevitVersion){'2024'{'net48'} '2027'{'net10.0'} default{'net8.0'}}
dotnet build tools/update2/Smoke/Smoke.csproj -c Release -f $tf
if($LASTEXITCODE -ne 0){throw 'Smoke build failed'}
$smoke="tools/update2/Smoke/bin/Release/$tf"
if($tf -eq 'net48'){& "$smoke/Smoke.exe" $out $RevitVersion $v $next $hot1 $hot2 | Tee-Object -FilePath "$out/SMOKE.txt"}
else{dotnet "$smoke/Smoke.dll" $out $RevitVersion $v $next $hot1 $hot2 | Tee-Object -FilePath "$out/SMOKE.txt"}
if($LASTEXITCODE -ne 0){throw 'Real package smoke failed'}
$uiTf=switch($RevitVersion){'2024'{'net48'} '2027'{'net10.0-windows'} default{'net8.0-windows'}}
dotnet build tools/update2/UiSmoke/UiSmoke.csproj -c Release -f $uiTf
if($LASTEXITCODE -ne 0){throw 'WPF smoke build failed'}
$uiSmoke="tools/update2/UiSmoke/bin/Release/$uiTf"
if($uiTf -eq 'net48'){& "$uiSmoke/UiSmoke.exe" | Tee-Object -FilePath "$out/UI_SMOKE.txt"}
else{dotnet "$uiSmoke/UiSmoke.dll" | Tee-Object -FilePath "$out/UI_SMOKE.txt"}
if($LASTEXITCODE -ne 0){throw 'WPF smoke failed'}

$stem="WFAS_Tools-v$v-Revit$RevitVersion"
function Migration([string]$Channel,[string]$PackageDir,[string]$StageName,[string]$Destination) {
  $stage=Join-Path $root "$StageName-$RevitVersion"
  New-Item -ItemType Directory -Force "$Destination/VKiPT_Utilities" | Out-Null
  Copy-Item "$stage/VKiPT_Utilities.addin" $Destination
  Copy-Item "$stage/bootstrap/VKiPT.Utilities.Bootstrap.dll" "$Destination/VKiPT_Utilities/"
  Copy-Item "$PackageDir/$stem.zip" "$Destination/VKiPT_Utilities/seed.zip"
  Copy-Item "$PackageDir/$stem-release.txt" "$Destination/VKiPT_Utilities/seed-release.txt"
  if($Channel -eq 'Alpha'){"Alpha" | Set-Content "$Destination/VKiPT_Utilities/seed-alpha.opt-in" -Encoding ascii}
}
Migration 'Stable' "$out/STABLE_CANDIDATE" 'initial' "$out/MIGRATION_STABLE_DEFAULT"
Migration 'Alpha' $out 'initial' "$out/MIGRATION_ALPHA_OPT_IN"
@("Version=$v; Loader=$lv; Revit=$RevitVersion; Commit=$env:GITHUB_SHA","CoreSource=dbb69812ce3eddf9030c56841343245510717673","DefaultChannel=Stable","PublicReleaseApproved=false","All packages are acceptance candidates, not releases. Synthetic pair versions are TEST ONLY.","Revit startup and hot activation not tested.") | Set-Content "$out/BUILD_REPORT.txt" -Encoding ascii
 -or $lv -ne $v){throw 'Invalid product or loader version'}
$parsed=[version]$v
$hot1="$($parsed.Major).$($parsed.Minor).$($parsed.Build+1)"
$hot2="$($parsed.Major).$($parsed.Minor).$($parsed.Build+2)"
$next="$($parsed.Major).$($parsed.Minor).$($parsed.Build+3)"
$root=Join-Path (Get-Location) 'update2-output'
$out=Join-Path $root "Revit$RevitVersion"
if(Test-Path $out){throw 'Fresh output required'}
New-Item -ItemType Directory -Force $out | Out-Null
if($RevitVersion -eq '2024'){
  dotnet build tools/update2/Metadata48/Metadata48.csproj -c Release --no-incremental
  if($LASTEXITCODE -ne 0){throw 'Isolated metadata DLL build failed'}
}
function Build-Project([string]$Project,[string]$ProductVersion,[string]$LoaderVersion) {
  dotnet build $Project -c Release "-p:RevitVersion=$RevitVersion" '-p:DeployToRevit=false' "-p:PluginVersion=$ProductVersion" "-p:LoaderVersion=$LoaderVersion" "-p:WFASUpdate2Metadata48=$($RevitVersion -eq '2024')" --no-incremental
  if($LASTEXITCODE -ne 0){throw "Build failed: $Project"}
}
$bootProject='src/Bootstrap/VKiPT.Utilities.Bootstrap.csproj'
$bootDll="src/Bootstrap/bin/Release/$RevitVersion/VKiPT.Utilities.Bootstrap.dll"
Build-Project $bootProject $v $lv
$bootHash=(Get-FileHash $bootDll -Algorithm SHA256).Hash
function Pack([string]$Version,[string]$LoaderVersion,[string]$Destination,[string]$StageName,[string]$Channel='Alpha') {
  $stage=Join-Path $root "$StageName-$RevitVersion"
  if(Test-Path $stage){throw 'Fresh stage required'}
  New-Item -ItemType Directory -Force "$stage/bootstrap","$stage/version" | Out-Null
  Build-Project 'src/Core/VKiPT.Utilities.Core.csproj' $Version $LoaderVersion
  Build-Project 'src/Loader/VKiPT.Utilities.csproj' $Version $LoaderVersion
  $assemblies=@(
    @{Path=$bootDll;Target='bootstrap';Version='2.0.0.0'},
    @{Path="src/Loader/bin/Release/$RevitVersion/VKiPT.Utilities.dll";Target='version';Version="$LoaderVersion.0"},
    @{Path="src/Core/bin/Release/$RevitVersion/VKiPT.Utilities.Core.dll";Target='version';Version="$Version.0"})
  foreach($a in $assemblies){
    if(!(Test-Path $a.Path -PathType Leaf)){throw "Missing DLL: $($a.Path)"}
    if([Reflection.AssemblyName]::GetAssemblyName((Resolve-Path $a.Path).Path).Version.ToString() -ne $a.Version){throw "Unexpected DLL version: $($a.Path)"}
    Copy-Item $a.Path "$stage/$($a.Target)/"
  }
  Copy-Item tools/update2/VKiPT_Utilities.addin "$stage/VKiPT_Utilities.addin"
  python tools/update2/update2_package.py --stage $stage --out $Destination --product WFAS_Tools --year $RevitVersion --version $Version --channel $Channel --commit $env:GITHUB_SHA --contract 1 --bootstrap bootstrap/VKiPT.Utilities.Bootstrap.dll --loader version/VKiPT.Utilities.dll --core version/VKiPT.Utilities.Core.dll --addin VKiPT_Utilities.addin
  if($LASTEXITCODE -ne 0){throw 'Package creation failed'}
}
Pack $v $lv $out 'initial'
# Promote the exact same bytes in this fixture, not a second compilation.
$stableStage=Join-Path $root "initial-$RevitVersion"
python tools/update2/update2_package.py --stage $stableStage --out "$out/STABLE_CANDIDATE" --product WFAS_Tools --year $RevitVersion --version $v --channel Stable --commit $env:GITHUB_SHA --contract 1 --bootstrap bootstrap/VKiPT.Utilities.Bootstrap.dll --loader version/VKiPT.Utilities.dll --core version/VKiPT.Utilities.Core.dll --addin VKiPT_Utilities.addin
if($LASTEXITCODE -ne 0){throw 'Stable fixture creation failed'}
Build-Project $bootProject $next $next
if((Get-FileHash $bootDll -Algorithm SHA256).Hash -ne $bootHash){throw 'Bootstrap changed for product-version-only build'}
Pack $next $next "$out/TEST_PAIR_ONLY" 'next'
Pack $hot1 $lv "$out/TEST_HOT_ONLY" 'hot1'
Pack $hot2 $lv "$out/TEST_HOT_ONLY" 'hot2'
$tf=switch($RevitVersion){'2024'{'net48'} '2027'{'net10.0'} default{'net8.0'}}
dotnet build tools/update2/Smoke/Smoke.csproj -c Release -f $tf
if($LASTEXITCODE -ne 0){throw 'Smoke build failed'}
$smoke="tools/update2/Smoke/bin/Release/$tf"
if($tf -eq 'net48'){& "$smoke/Smoke.exe" $out $RevitVersion $v $next $hot1 $hot2 | Tee-Object -FilePath "$out/SMOKE.txt"}
else{dotnet "$smoke/Smoke.dll" $out $RevitVersion $v $next $hot1 $hot2 | Tee-Object -FilePath "$out/SMOKE.txt"}
if($LASTEXITCODE -ne 0){throw 'Real package smoke failed'}
$uiTf=switch($RevitVersion){'2024'{'net48'} '2027'{'net10.0-windows'} default{'net8.0-windows'}}
dotnet build tools/update2/UiSmoke/UiSmoke.csproj -c Release -f $uiTf
if($LASTEXITCODE -ne 0){throw 'WPF smoke build failed'}
$uiSmoke="tools/update2/UiSmoke/bin/Release/$uiTf"
if($uiTf -eq 'net48'){& "$uiSmoke/UiSmoke.exe" | Tee-Object -FilePath "$out/UI_SMOKE.txt"}
else{dotnet "$uiSmoke/UiSmoke.dll" | Tee-Object -FilePath "$out/UI_SMOKE.txt"}
if($LASTEXITCODE -ne 0){throw 'WPF smoke failed'}

$stem="WFAS_Tools-v$v-Revit$RevitVersion"
function Migration([string]$Channel,[string]$PackageDir,[string]$StageName,[string]$Destination) {
  $stage=Join-Path $root "$StageName-$RevitVersion"
  New-Item -ItemType Directory -Force "$Destination/VKiPT_Utilities" | Out-Null
  Copy-Item "$stage/VKiPT_Utilities.addin" $Destination
  Copy-Item "$stage/bootstrap/VKiPT.Utilities.Bootstrap.dll" "$Destination/VKiPT_Utilities/"
  Copy-Item "$PackageDir/$stem.zip" "$Destination/VKiPT_Utilities/seed.zip"
  Copy-Item "$PackageDir/$stem-release.txt" "$Destination/VKiPT_Utilities/seed-release.txt"
  if($Channel -eq 'Alpha'){"Alpha" | Set-Content "$Destination/VKiPT_Utilities/seed-alpha.opt-in" -Encoding ascii}
}
Migration 'Stable' "$out/STABLE_CANDIDATE" 'initial' "$out/MIGRATION_STABLE_DEFAULT"
Migration 'Alpha' $out 'initial' "$out/MIGRATION_ALPHA_OPT_IN"
@("Version=$v; Loader=$lv; Revit=$RevitVersion; Commit=$env:GITHUB_SHA","CoreSource=7af4dc78a898dc0bcbaed5258b6197fb41cdc1da","DefaultChannel=Stable","PublicReleaseApproved=false","All packages are acceptance candidates, not releases. Pairs 4.5.17–4.5.19 are TEST ONLY.","Revit startup and hot activation not tested.") | Set-Content "$out/BUILD_REPORT.txt" -Encoding ascii
