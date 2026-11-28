# Builds the tray app as one self-contained exe in publish/ at the repo root.
# Run from anywhere: powershell -NoProfile -ExecutionPolicy Bypass -File windows/publish.ps1
$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot
$project = Join-Path $PSScriptRoot 'DndTray'
$out = Join-Path $repo 'publish'

if (Test-Path $out) {
    Remove-Item -Recurse -Force $out
}

dotnet publish $project -c Release -r win-x64 --self-contained `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None -p:DebugSymbols=false -o $out
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

foreach ($name in 'DndTray.exe', 'appsettings.json') {
    if (-not (Test-Path (Join-Path $out $name))) {
        throw "publish output is missing $name"
    }
}

Get-ChildItem $out | Format-Table Name, Length -AutoSize
