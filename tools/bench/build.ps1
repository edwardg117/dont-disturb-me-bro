# Compile (and optionally upload) a sketch with the right FQBN and libraries.
#
#   powershell -ExecutionPolicy Bypass -File tools/bench/build.ps1 -Sketch hub-c6 -Board c6
#   powershell -ExecutionPolicy Bypass -File tools/bench/build.ps1 -Sketch probe/pin-probe -Board c5 -Port COM7 -Upload

param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('hub-c6', 'sign-c5', 'probe/pin-probe')]
    [string]$Sketch,

    [Parameter(Mandatory = $true)]
    [ValidateSet('c6', 'c5')]
    [string]$Board,

    [string]$Port,

    [switch]$Upload
)

$ErrorActionPreference = 'Stop'

# USB CDC on boot must be enabled so Serial is the USB port. The menu value
# that means "Enabled" varies per board in the esp32 core (on the XIAO C3 it is
# "default"), so check boards.txt; in core 3.3.12 it is CDCOnBoot=cdc for both
# the XIAO C6 and C5.
#
# The hub (C6) runs ESP-NOW and Bluetooth LE together, which no longer fits the
# default 1.2 MB app partition, so it uses "No OTA (2MB APP/2MB SPIFFS)". It
# never updates over the air, and NVS (Bluetooth bonds) stays where it was.
$fqbn = @{
    'c6' = 'esp32:esp32:XIAO_ESP32C6:CDCOnBoot=cdc,PartitionScheme=no_ota'
    'c5' = 'esp32:esp32:XIAO_ESP32C5:CDCOnBoot=cdc'
}[$Board]

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$sketchDir = Join-Path $repo "firmware\$Sketch"
$buildDir = Join-Path $repo "build\$($Sketch -replace '/', '-')-$Board"
$sharedLib = Join-Path $repo 'firmware\shared\DndShared'

$cli = Get-Command arduino-cli -ErrorAction SilentlyContinue
$cli = if ($cli) { $cli.Source } else { 'C:\Program Files\Arduino CLI\arduino-cli.exe' }

if ($Upload -and -not $Port) {
    throw '-Upload needs -Port (see: arduino-cli board list)'
}

$compileArgs = @('compile', '--fqbn', $fqbn, '--build-path', $buildDir)
if (Test-Path $sharedLib) {
    $compileArgs += @('--library', $sharedLib)
}
$compileArgs += $sketchDir

& $cli @compileArgs
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if ($Upload) {
    & $cli upload -p $Port --fqbn $fqbn --input-dir $buildDir $sketchDir
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
