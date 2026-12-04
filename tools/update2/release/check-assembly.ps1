param([Parameter(Mandatory=$true)][string]$Path,[Parameter(Mandatory=$true)][string]$Name,[Parameter(Mandatory=$true)][string]$Version)
$ErrorActionPreference='Stop'
$a=[Reflection.AssemblyName]::GetAssemblyName((Resolve-Path -LiteralPath $Path).Path)
if($a.Name -cne $Name -or $a.Version.ToString() -ne $Version){throw "Assembly identity mismatch: $Path"}
