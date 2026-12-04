param([Parameter(Mandatory=$true)][ValidateSet('2024','2025','2026','2027')][string]$RevitVersion)
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '../..')
$v=(Get-Content VERSION.txt -Raw).Trim()
$lv=(Get-Content src/Loader/VERSION.txt -Raw).Trim()
if($v -ne '4.5.15' -or $lv -ne $v){throw 'This acceptance fixture is pinned to 4.5.15'}
$next='4.5.16'
$root=Join-Path (Get-Location) 'update2-output'
$out=Join-Path $root "Revit$RevitVersion"
if(Test-Path $out){throw 'Fresh output required'}
New-Item -ItemType Directory -Force $out | Out-Null
function Build-Project([string]$Project,[string]$ProductVersion,[string]$LoaderVersion) {
  dotnet build $Project -c Release "-p:RevitVersion=$RevitVersion" '-p:DeployToRevit=false' "-p:PluginVersion=$ProductVersion" "-p:LoaderVersion=$LoaderVersion" --no-incremental
  if($LASTEXITCODE -ne 0){throw "Build failed: $Project"}
}
$bootProject='src/Bootstrap/VKiPT.Utilities.Bootstrap.csproj'
$bootDll="src/Bootstrap/bin/Release/$RevitVersion/VKiPT.Utilities.Bootstrap.dll"
Build-Project $bootProject $v $lv
$bootHash=(Get-FileHash $bootDll -Algorithm SHA256).Hash
function Pack([string]$Version,[string]$LoaderVersion,[string]$Destination,[string]$StageName) {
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
  python tools/update2/update2_package.py --stage $stage --out $Destination --product WFAS_Tools --year $RevitVersion --version $Version --channel Alpha --commit $env:GITHUB_SHA --contract 1 --bootstrap bootstrap/VKiPT.Utilities.Bootstrap.dll --loader version/VKiPT.Utilities.dll --core version/VKiPT.Utilities.Core.dll --addin VKiPT_Utilities.addin
  if($LASTEXITCODE -ne 0){throw 'Package creation failed'}
}
Pack $v $lv $out 'initial'
Build-Project $bootProject $next $next
if((Get-FileHash $bootDll -Algorithm SHA256).Hash -ne $bootHash){throw 'Bootstrap changed for product-version-only build'}
Pack $next $next "$out/TEST_PAIR_ONLY" 'next'
$tf=switch($RevitVersion){'2024'{'net48'} '2027'{'net10.0'} default{'net8.0'}}
dotnet build tools/update2/Smoke/Smoke.csproj -c Release -f $tf
if($LASTEXITCODE -ne 0){throw 'Smoke build failed'}
$smoke="tools/update2/Smoke/bin/Release/$tf"
if($tf -eq 'net48'){& "$smoke/Smoke.exe" $out $RevitVersion $v $next | Tee-Object -FilePath "$out/SMOKE.txt"}
else{dotnet "$smoke/Smoke.dll" $out $RevitVersion $v $next | Tee-Object -FilePath "$out/SMOKE.txt"}
if($LASTEXITCODE -ne 0){throw 'Real package smoke failed'}
$stage=Join-Path $root "initial-$RevitVersion"
$m="$out/MIGRATION_ALPHA_ONLY"
New-Item -ItemType Directory -Force "$m/VKiPT_Utilities" | Out-Null
Copy-Item "$stage/VKiPT_Utilities.addin" $m
Copy-Item "$stage/bootstrap/VKiPT.Utilities.Bootstrap.dll" "$m/VKiPT_Utilities/"
$stem="WFAS_Tools-v$v-Revit$RevitVersion"
Copy-Item "$out/$stem.zip" "$m/VKiPT_Utilities/seed.zip"
Copy-Item "$out/$stem-release.txt" "$m/VKiPT_Utilities/seed-release.txt"
@("Version=$v; Loader=$lv; Revit=$RevitVersion; Commit=$env:GITHUB_SHA","CoreSource=edfa653a1e2eee9232b08209a52caf6188aa581b","AlphaOnly=true","PublicReleaseApproved=false","Pair 4.5.16 is TEST ONLY, not a release.","Revit startup and hot activation not tested.") | Set-Content "$out/BUILD_REPORT.txt" -Encoding ascii
