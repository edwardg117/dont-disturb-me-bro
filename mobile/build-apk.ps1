# Test and build the phone app, then copy the release APK to publish/DndSign.apk.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File mobile/build-apk.ps1
#
# The release build is signed with the Flutter template's debug key.

$ErrorActionPreference = 'Stop'

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$appDir = Join-Path $repo 'mobile'
$publishDir = Join-Path $repo 'publish'

$flutter = Get-Command flutter -ErrorAction SilentlyContinue
if ($flutter) {
    $flutter = $flutter.Source
} elseif (Test-Path 'C:\src\flutter\bin\flutter.bat') {
    $flutter = 'C:\src\flutter\bin\flutter.bat'
} else {
    [Console]::Error.WriteLine('Flutter not found: it is not on PATH and C:\src\flutter\bin\flutter.bat does not exist.')
    exit 1
}

Push-Location $appDir
try {
    & $flutter pub get
    if ($LASTEXITCODE -ne 0) { [Console]::Error.WriteLine('flutter pub get failed'); exit 1 }

    & $flutter test
    if ($LASTEXITCODE -ne 0) { [Console]::Error.WriteLine('flutter test failed; no APK built'); exit 1 }

    & $flutter build apk --release
    if ($LASTEXITCODE -ne 0) { [Console]::Error.WriteLine('flutter build apk failed'); exit 1 }
} finally {
    Pop-Location
}

$built = Join-Path $appDir 'build\app\outputs\flutter-apk\app-release.apk'
if (-not (Test-Path $built)) {
    [Console]::Error.WriteLine("Build reported success but $built is missing.")
    exit 1
}

New-Item -ItemType Directory -Force -Path $publishDir | Out-Null
$dest = Join-Path $publishDir 'DndSign.apk'
Copy-Item -Force $built $dest

$mb = [math]::Round((Get-Item $dest).Length / 1MB, 1)
Write-Host "APK: $dest ($mb MB)"
