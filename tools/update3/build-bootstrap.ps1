param([Parameter(Mandatory=$true)][ValidateSet('2024','2025','2026','2027')][string]$RevitVersion)
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '../..')
$project='src/Bootstrap/Update3/VKiPT.Utilities.Bootstrap.Update3.csproj'
& dotnet build $project -c Release "-p:RevitVersion=$RevitVersion" '-p:DeployToRevit=false' --no-incremental
if($LASTEXITCODE -ne 0){throw "Update3 Bootstrap build failed for Revit $RevitVersion"}
$dll="src/Bootstrap/Update3/bin/Release/$RevitVersion/VKiPT.Utilities.Bootstrap.Update3.dll"
if(!(Test-Path $dll -PathType Leaf)){throw "Update3 Bootstrap output missing: $dll"}
$name=[Reflection.AssemblyName]::GetAssemblyName((Resolve-Path $dll).Path)
if($name.Name -cne 'VKiPT.Utilities.Bootstrap.Update3' -or $name.Version.ToString() -ne '3.0.0.0'){throw "Unexpected Update3 Bootstrap identity: $name"}
[xml]$addin=Get-Content 'tools/update3/VKiPT_Utilities.addin'
$entry=$addin.RevitAddIns.AddIn
if($entry.Assembly -cne 'VKiPT_Utilities\VKiPT.Utilities.Bootstrap.Update3.dll' -or $entry.FullClassName -cne 'VKiPT.Utilities.Bootstrap.Update3.UnifiedBootstrapApp'){throw 'Update3 Revit manifest does not point to the pilot Bootstrap'}
$out="tasks-output/UPDATE3_BOOTSTRAP/Revit$RevitVersion"
New-Item -ItemType Directory -Force $out | Out-Null
Copy-Item $dll $out
Copy-Item 'tools/update3/VKiPT_Utilities.addin' $out
"Bootstrap=3.0.0; Revit=$RevitVersion; Source=$env:GITHUB_SHA; Runtime/host acceptance not performed." | Set-Content "$out/BUILD_REPORT.txt" -Encoding ascii
