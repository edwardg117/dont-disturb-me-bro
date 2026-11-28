# Builds the tray app as one self-contained exe in publish/ at the repo root.
# Run from anywhere:
#   powershell -NoProfile -ExecutionPolicy Bypass -File windows/publish.ps1
#   powershell -NoProfile -ExecutionPolicy Bypass -File windows/publish.ps1 -ClientId <guid> -TenantId <guid>
#
# -ClientId / -TenantId (give both or neither) are the Entra app registration's Application (client) ID and
# Directory (tenant) ID. They are written only into publish/appsettings.json, never into the tracked
# windows/DndTray/appsettings.json. Without them, IDs already in publish/appsettings.json are kept.
param(
    [string]$ClientId,
    [string]$TenantId
)

$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot
$project = Join-Path $PSScriptRoot 'DndTray'
$out = Join-Path $repo 'publish'
$settingsFile = Join-Path $out 'appsettings.json'
$exe = Join-Path $out 'DndTray.exe'
$rerun = 'powershell -NoProfile -ExecutionPolicy Bypass -File windows/publish.ps1 -ClientId <client-id> -TenantId <tenant-id>'
$guidPattern = '^[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}$'

function Test-Guid([string]$value) {
    return $null -ne $value -and $value.Trim() -match $guidPattern
}

# --- Decide which IDs this publish gets, before anything is deleted. ---
$hasClient = $PSBoundParameters.ContainsKey('ClientId')
$hasTenant = $PSBoundParameters.ContainsKey('TenantId')
if ($hasClient -ne $hasTenant) {
    Write-Host 'ERROR: give both -ClientId and -TenantId, or neither.' -ForegroundColor Red
    exit 1
}

$ids = $null       # @{ ClientId; TenantId } to write, or $null for empty
$idSource = ''
if ($hasClient) {
    $bad = @()
    if (-not (Test-Guid $ClientId)) { $bad += '-ClientId' }
    if (-not (Test-Guid $TenantId)) { $bad += '-TenantId' }
    if ($bad.Count -gt 0) {
        Write-Host ("ERROR: {0} does not look like a GUID (expected xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx). Nothing was published." -f ($bad -join ' and ')) -ForegroundColor Red
        exit 1
    }
    $ids = @{ ClientId = $ClientId.Trim(); TenantId = $TenantId.Trim() }
    $idSource = 'from -ClientId/-TenantId'
}
elseif (Test-Path $settingsFile) {
    try {
        $previous = Get-Content -Raw $settingsFile | ConvertFrom-Json
        $prevClient = [string]$previous.ClientId
        $prevTenant = [string]$previous.TenantId
        if ((Test-Guid $prevClient) -and (Test-Guid $prevTenant)) {
            $ids = @{ ClientId = $prevClient.Trim(); TenantId = $prevTenant.Trim() }
            $idSource = 'preserved from the previous publish/appsettings.json'
        }
        elseif ($prevClient.Trim() -or $prevTenant.Trim()) {
            Write-Host 'WARNING: the previous publish/appsettings.json had incomplete or malformed IDs; they are not kept.' -ForegroundColor Yellow
        }
    }
    catch {
        Write-Host 'WARNING: the previous publish/appsettings.json could not be read; its IDs are not kept.' -ForegroundColor Yellow
    }
}

# --- Publish. ---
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

# --- Write the IDs into the published copy only (GUIDs need no JSON escaping). ---
if ($null -ne $ids) {
    $json = "{`r`n  `"ClientId`": `"$($ids.ClientId)`",`r`n  `"TenantId`": `"$($ids.TenantId)`"`r`n}`r`n"
    [System.IO.File]::WriteAllText($settingsFile, $json, (New-Object System.Text.UTF8Encoding($false)))
    $check = Get-Content -Raw $settingsFile | ConvertFrom-Json
    if ($check.ClientId -ne $ids.ClientId -or $check.TenantId -ne $ids.TenantId) {
        throw 'publish/appsettings.json did not read back correctly'
    }
}

# --- Summary (never prints the ID values). ---
$final = Get-Content -Raw $settingsFile | ConvertFrom-Json
$idsSet = (Test-Guid ([string]$final.ClientId)) -and (Test-Guid ([string]$final.TenantId))
$sizeMb = [math]::Round((Get-Item $exe).Length / 1MB, 1)

Write-Host ''
Write-Host "Exe:  $exe"
Write-Host "Size: $sizeMb MB"
if ($idsSet) {
    Write-Host "Teams IDs: set ($idSource)" -ForegroundColor Green
}
else {
    Write-Host 'Teams IDs: empty'
    Write-Host ''
    Write-Host '*************************************************************************' -ForegroundColor Yellow
    Write-Host ' WARNING: ClientId and TenantId are EMPTY in publish/appsettings.json.' -ForegroundColor Yellow
    Write-Host ' The app will work without Teams and its menu will show "Teams: not set up".' -ForegroundColor Yellow
    Write-Host ' To fix, run from the repo root:' -ForegroundColor Yellow
    Write-Host "   $rerun" -ForegroundColor Yellow
    Write-Host '*************************************************************************' -ForegroundColor Yellow
}
