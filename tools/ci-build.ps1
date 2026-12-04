param(
    [Parameter(Mandatory=$true)]
    [ValidateSet('2024','2025','2026','2027')]
    [string]$RevitVersion,
    [string]$WorkerRuntime = '',
    [switch]$RequireApprovedWorker,
    [switch]$SimpleHotUpdate
)
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$version = (Get-Content VERSION.txt -Raw).Trim()
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "Invalid version: $version" }
$loaderVersion = (Get-Content 'src/Loader/VERSION.txt' -Raw).Trim()
if ($loaderVersion -notmatch '^\d+\.\d+\.\d+$' -or [version]$loaderVersion -lt [version]'4.5.12' -or [version]$loaderVersion -gt [version]$version) { throw 'Invalid pinned loader version' }
$root = (Get-Location).Path
$out = Join-Path $root "ci-output\Revit$RevitVersion"
$stage = Join-Path $out ('package-' + [Guid]::NewGuid().ToString('N'))
$plugin = Join-Path $stage 'VKiPT_Utilities'
New-Item -ItemType Directory -Force $plugin | Out-Null
$report = Join-Path $out 'BUILD_REPORT.txt'
"Version=$version; Revit=$RevitVersion; Commit=$env:GITHUB_SHA" | Set-Content $report
foreach ($project in @('src/Core/VKiPT.Utilities.Core.csproj','src/Loader/VKiPT.Utilities.csproj')) {
    & dotnet build $project -c Release "-p:RevitVersion=$RevitVersion" '-p:DeployToRevit=false' 2>&1 | Tee-Object -FilePath $report -Append
    if ($LASTEXITCODE -ne 0) { throw "Build failed: $project" }
}
foreach ($part in @(@{Path='src/Core';Name='VKiPT.Utilities.Core.dll';Expected=$version},@{Path='src/Loader';Name='VKiPT.Utilities.dll';Expected=$loaderVersion})) {
    $bin = Join-Path $root "$($part.Path)\bin\Release\$RevitVersion"
    $dll = Join-Path $bin $part.Name
    if (!(Test-Path $dll -PathType Leaf)) { throw "Missing assembly: $dll" }
    $assemblyVersion = [System.Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString()
    if ($assemblyVersion -ne "$($part.Expected).0") { throw "Assembly version mismatch: $dll ($assemblyVersion)" }
    Copy-Item $dll $plugin
    if ($part.Path -eq 'src/Core') {
        $pdb = Join-Path $bin 'VKiPT.Utilities.Core.pdb'
        if (Test-Path $pdb -PathType Leaf) { Copy-Item $pdb $plugin }
    }
}
# Check a second build in the same environment with only the product version changed.
$loaderPath = Join-Path $root "src\Loader\bin\Release\$RevitVersion\VKiPT.Utilities.dll"
$loaderHash = (Get-FileHash $loaderPath -Algorithm SHA256).Hash
& dotnet build 'src/Loader/VKiPT.Utilities.csproj' -c Release "-p:RevitVersion=$RevitVersion" '-p:DeployToRevit=false' '-p:PluginVersion=99.99.99' --no-incremental 2>&1 | Tee-Object -FilePath $report -Append
if ($LASTEXITCODE -ne 0 -or (Get-FileHash $loaderPath -Algorithm SHA256).Hash -ne $loaderHash) { throw "Pinned loader changed in core-version-only rebuild" }
Copy-Item 'VKiPT_Utilities.addin','VKiPT_Utilities_B.addin' $stage
Copy-Item 'tools/install.bat' (Join-Path $stage 'INSTALL.bat')
Copy-Item 'tools/uninstall.bat' (Join-Path $stage 'UNINSTALL.bat')
Copy-Item 'tools/rollback.bat' (Join-Path $stage 'ROLLBACK.bat')
Set-Content (Join-Path $stage 'revit_version.txt') $RevitVersion -Encoding ascii

$workerState = 'not-applicable'
if ($SimpleHotUpdate) {
    $workerState = 'simple-external-approval'
    $unexpectedWorker = Get-ChildItem $stage -File -Recurse | Where-Object { $_.Name -like 'MetadataWorker*' }
    if ($unexpectedWorker) { throw 'Simple Hot Update package must not contain MetadataWorker files' }
} else {
    # The common producer reads the exact reviewed pins compiled into this product.
    $workerArgs = @('tools/package_worker.py','attach',$stage,'src/Shared/MetadataWorkerPackage.cs','--product','WFAS_Tools','--year',$RevitVersion)
    if ($WorkerRuntime) { $workerArgs += @('--runtime',$WorkerRuntime) }
    if ($RequireApprovedWorker) { $workerArgs += '--require-approved' }
    $workerState = & python @workerArgs
    if ($LASTEXITCODE -ne 0) { throw 'Worker package validation failed' }
    if ($workerState -notin @('legacy-review-only','approved-closure','not-applicable')) { throw 'Unknown worker package state' }
}

$rows = Get-ChildItem $stage -File -Recurse | Sort-Object FullName | ForEach-Object {
    $rel = [IO.Path]::GetRelativePath($stage,$_.FullName)
    "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash)|$rel"
}
$rows | Set-Content (Join-Path $stage 'SHA256SUMS.txt') -Encoding ascii
$zip = Join-Path $out ('VKiPT_Utilities_v{0}_Revit{1}.zip' -f $version,$RevitVersion)
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -Force
Remove-Item -LiteralPath $stage -Recurse -Force
"$((Get-FileHash $zip -Algorithm SHA256).Hash)  $(Split-Path $zip -Leaf)" | Set-Content (Join-Path $out 'SHA256.txt') -Encoding ascii
@("Version=$version; Revit=$RevitVersion; Commit=$env:GITHUB_SHA","Version=$version","LoaderVersion=$loaderVersion","LoaderSHA256=$loaderHash","Revit=$RevitVersion","Commit=$env:GITHUB_SHA","WorkerState=$workerState","PublicReleaseApproved=false","Compilation and package creation completed. Runtime/installation testing not performed.") | Set-Content $report -Encoding ascii
