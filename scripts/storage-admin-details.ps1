# PC Setup Helper - Storage: collects facts that need administrator rights. READ ONLY: changes nothing.
# Started by the app with one UAC prompt. Writes JSON to the path given in -Out.
#   Prefetch file names and dates (last run of programs), disk reliability counters,
#   shadow-copy storage (vssadmin), component store analysis (DISM), reserved storage state (DISM).
#Requires -RunAsAdministrator
param([Parameter(Mandatory = $true)][string]$Out)

$ErrorActionPreference = 'SilentlyContinue'
$result = [ordered]@{
    CollectedAt     = (Get-Date).ToString('o')
    Prefetch        = @()
    Reliability     = @()
    ShadowStorage   = ''
    ComponentStore  = ''
    ReservedStorage = ''
}

$pf = Join-Path $env:SystemRoot 'Prefetch'
$result.Prefetch = @(Get-ChildItem -LiteralPath $pf -Filter '*.pf' -Force | ForEach-Object {
    [ordered]@{ Name = $_.Name; LastWrite = $_.LastWriteTime.ToString('o') }
})

$result.Reliability = @(Get-PhysicalDisk | ForEach-Object {
    $d = $_
    $r = $d | Get-StorageReliabilityCounter
    [ordered]@{
        DeviceId        = [string]$d.DeviceId
        Wear            = $r.Wear
        Temperature     = $r.Temperature
        PowerOnHours    = $r.PowerOnHours
        ReadErrorsTotal = $r.ReadErrorsTotal
    }
})

$result.ShadowStorage   = (& vssadmin.exe list shadowstorage 2>&1 | Out-String)
$result.ReservedStorage = (& dism.exe /Online /Get-ReservedStorageState /English 2>&1 | Out-String)
$result.ComponentStore  = (& dism.exe /Online /Cleanup-Image /AnalyzeComponentStore /English 2>&1 | Out-String)

$json = $result | ConvertTo-Json -Depth 4
$dir = Split-Path -Parent $Out
if ($dir -and -not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir | Out-Null }
[IO.File]::WriteAllText($Out, $json, (New-Object Text.UTF8Encoding($false)))
