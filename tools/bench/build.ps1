# Compile (and optionally upload) a sketch with the right FQBN and libraries.
#
#   tools/bench/build.ps1 -Sketch hub-c3 -Board c3
#   tools/bench/build.ps1 -Sketch probe/pin-probe -Board c5 -Port COM7 -Upload

param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('hub-c3', 'sign-c5', 'probe/pin-probe')]
    [string]$Sketch,

    [Parameter(Mandatory = $true)]
    [ValidateSet('c3', 'c5')]
    [string]$Board,

    [string]$Port,

    [switch]$Upload
)

$ErrorActionPreference = 'Stop'

# USB CDC on boot must be enabled so Serial is the USB port. The option value
# that means "Enabled" differs per board in esp32 core 3.3.12 boards.txt:
# on the C3 it is CDCOnBoot=default, on the C5 it is CDCOnBoot=cdc.
$fqbn = @{
    'c3' = 'esp32:esp32:XIAO_ESP32C3:CDCOnBoot=default'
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
