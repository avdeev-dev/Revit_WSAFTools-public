param([Parameter(Mandatory=$true)][ValidateSet('2024','2025','2026','2027')][string]$Year)
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '../../..')
$p=Get-Content tools/update2/release/product.json -Raw | ConvertFrom-Json
$config=Get-Content tools/update2/live-alpha/config.json -Raw | ConvertFrom-Json
$v=(Get-Content VERSION.txt -Raw).Trim()
if($v -ne $config.next -or $env:GITHUB_REPOSITORY -cne $p.repository){throw 'Wrong target'}
if((Get-Content src/Loader/VERSION.txt -Raw).Trim() -ne $p.loaderVersion){throw 'Loader version changed'}
$run=gh api "repos/$($p.repository)/actions/runs/$($p.run)"
if($LASTEXITCODE -ne 0){throw 'Baseline CI unavailable'}
$r=$run | ConvertFrom-Json
if($r.head_sha -cne $p.commit -or $r.status -ne 'completed' -or $r.conclusion -ne 'success'){throw 'Baseline run mismatch'}
gh run download $p.run --repo $p.repository --name "$($p.artifact)$Year" --dir live-alpha-input
if($LASTEXITCODE -ne 0){throw 'Baseline artifact unavailable'}
dotnet build $config.coreProject -c Release "-p:RevitVersion=$Year" "-p:PluginVersion=$v" "-p:LoaderVersion=$($p.loaderVersion)" '-p:DeployToRevit=false' "-p:WFASUpdate2Metadata48=$($Year -eq '2024')" --no-incremental
if($LASTEXITCODE -ne 0){throw 'Core build failed'}
$core="$($config.coreOutput)/$Year/$($p.core).dll"
python tools/update2/live-alpha/pack.py --year $Year --core $core
if($LASTEXITCODE -ne 0){throw 'Exact baseline package verification or production failed'}
dotnet run --project tools/update2/live-alpha/Verify/Verify.csproj -c Release -- live-alpha-baseline live-alpha-output "$($p.product)" $Year "$($p.version)" $v "bootstrap/$($p.bootstrap).dll" "version/$($p.loader).dll" "version/$($p.core).dll" "$($p.addin)" $env:GITHUB_SHA
if($LASTEXITCODE -ne 0){throw 'Hot metadata and rollback checks failed'}
"Candidate only; no Revit execution or release publication. Source=$env:GITHUB_SHA; Baseline=$($p.commit); Revit=$Year; Version=$v" | Set-Content live-alpha-output/REPORT.txt -Encoding ascii
