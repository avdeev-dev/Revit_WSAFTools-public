param([Parameter(Mandatory=$true)][ValidateSet('2024','2025','2026','2027')][string]$Year)
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '../../..')
$p=Get-Content tools/update2/panehost/baseline.json -Raw | ConvertFrom-Json
$v=(Get-Content VERSION.txt -Raw).Trim()
if($v -ne '4.7.3' -or (Get-Content src/Loader/VERSION.txt -Raw).Trim() -ne $v -or $env:GITHUB_REPOSITORY -cne $p.repository){throw 'Wrong target'}
$raw=gh api "repos/$($p.repository)/actions/runs/$($p.run)"
if($LASTEXITCODE -ne 0){throw 'Baseline CI unavailable'}
$r=$raw | ConvertFrom-Json
if($r.head_sha -cne $p.commit -or $r.head_branch -cne $p.branch -or $r.status -ne 'completed' -or $r.conclusion -ne 'success'){throw 'Baseline run mismatch'}
gh run download $p.run --repo $p.repository --name "$($p.artifact)$Year" --dir tasks-baseline-input
if($LASTEXITCODE -ne 0){throw 'Baseline artifact unavailable'}
gh run download $p.hotRun --repo $p.repository --name "$($p.hotArtifact)$Year" --dir tasks-472-input
if($LASTEXITCODE -ne 0){throw 'Previous hot-pair artifact unavailable'}
if($Year -eq '2024'){
  dotnet build tools/update2/Metadata48/Metadata48.csproj -c Release --no-incremental
  if($LASTEXITCODE -ne 0){throw 'Metadata build failed'}
}
foreach($project in @('src/Core/VKiPT.Utilities.Core.csproj','src/Loader/VKiPT.Utilities.csproj')){
  dotnet build $project -c Release "-p:RevitVersion=$Year" "-p:PluginVersion=$v" "-p:LoaderVersion=$v" '-p:DeployToRevit=false' "-p:WFASUpdate2Metadata48=$($Year -eq '2024')" --no-incremental
  if($LASTEXITCODE -ne 0){throw "Build failed: $project"}
}
$core="src/Core/bin/Release/$Year/VKiPT.Utilities.Core.dll"
$loader="src/Loader/bin/Release/$Year/VKiPT.Utilities.dll"
foreach($entry in @(@{Path=$core;Name='VKiPT.Utilities.Core'},@{Path=$loader;Name='VKiPT.Utilities'})){
  $a=[Reflection.AssemblyName]::GetAssemblyName((Resolve-Path $entry.Path).Path)
  if($a.Name -cne $entry.Name -or $a.Version.ToString() -ne "$v.0"){throw 'Assembly identity mismatch'}
}
python tools/update2/panehost/pack.py --year $Year --core $core --loader $loader
if($LASTEXITCODE -ne 0){throw 'Package verification failed'}
dotnet run --project tools/update2/panehost/Verify/Verify.csproj -c Release -- tasks-baseline tasks-package $Year $v $env:GITHUB_SHA | Tee-Object -FilePath tasks-output/PACKAGE_SMOKE.txt
if($LASTEXITCODE -ne 0){throw 'Next-start and folder smoke failed'}
python tools/update2/panehost/prepare-smoke.py --year $Year --base-dir tasks-baseline --previous-dir tasks-472-input --full-dir "tasks-output/LOCAL_UPDATE/WFAS_Tools/Alpha/Revit$Year/$v" --current-core $core --out tasks-smoke-input --stage-root tasks-smoke-stages --commit $env:GITHUB_SHA --base-version $p.version --hot-version $p.hotVersion --candidate-version $v
if($LASTEXITCODE -ne 0){throw 'Hot package fixture preparation failed'}
$smokeTf=switch($Year){'2024'{'net48'} '2027'{'net10.0'} default{'net8.0'}}
dotnet run --project tools/update2/Smoke/Smoke.csproj -c Release -f $smokeTf -- tasks-smoke-input $Year $p.version $v $p.hotVersion $v | Tee-Object -FilePath tasks-output/UPDATE2_SMOKE.txt
if($LASTEXITCODE -ne 0){throw 'Hot update, NextStart and rollback smoke failed'}

$uiTf=switch($Year){'2024'{'net48'} '2027'{'net10.0-windows'} default{'net8.0-windows'}}
dotnet build tools/update2/UiSmoke/UiSmoke.csproj -c Release -f $uiTf
if($LASTEXITCODE -ne 0){throw 'WPF smoke build failed'}
$ui="tools/update2/UiSmoke/bin/Release/$uiTf"
if($uiTf -eq 'net48'){& "$ui/UiSmoke.exe" | Tee-Object -FilePath "tasks-output/UI_SMOKE.txt"}
else{dotnet "$ui/UiSmoke.dll" | Tee-Object -FilePath "tasks-output/UI_SMOKE.txt"}
if($LASTEXITCODE -ne 0){throw 'WPF smoke failed'}
"Candidate only; package smoke covered sequential same-loader hot updates, changed-loader NextStart update, rollback and Stable channel identity. No live Revit or Command Strip positioning test. Bootstrap unchanged. Source=$env:GITHUB_SHA; Revit=$Year; Version=$v" | Set-Content tasks-output/REPORT.txt -Encoding ascii
