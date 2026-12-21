[CmdletBinding()]
param([switch]$SkipSmoke)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot
$dir=Join-Path "$repo\artifacts" ("ManagerPC-win-x64-"+(Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Path $dir | Out-Null
foreach($part in @('Service','Admin','Agent')){
    dotnet publish "$repo\src\ManagerPC.$part" -c Release -r win-x64 --self-contained true -o "$dir\$part" -p:DebugType=None -p:DebugSymbols=false
    if($LASTEXITCODE){throw "Publish failed for $part"}
}
Copy-Item -LiteralPath $PSScriptRoot -Destination "$dir\tools" -Recurse
Copy-Item -LiteralPath "$repo\config" -Destination "$dir\config" -Recurse
Copy-Item -LiteralPath "$repo\docs\installation.md" -Destination "$dir\README.md"
Copy-Item -LiteralPath "$repo\preview.cmd" -Destination "$dir\preview.cmd"
Copy-Item -LiteralPath "$repo\check-pc.cmd" -Destination "$dir\check-pc.cmd"
foreach($action in @('install','update','recover','uninstall')){
    Copy-Item -LiteralPath "$repo\$action.cmd" -Destination $dir
}
Copy-Item -LiteralPath "$repo\docs\acceptance" -Destination "$dir\acceptance" -Recurse
if(!$SkipSmoke){& "$PSScriptRoot\smoke-package.ps1" -Folder $dir}
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($dir,"$dir.zip")
Get-FileHash "$dir.zip" -Algorithm SHA256
