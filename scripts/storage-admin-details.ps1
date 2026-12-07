# PC Setup Helper - Storage: collects facts that need administrator rights. READ ONLY: changes nothing.
# Started by the app with one UAC prompt. Writes JSON to the path given in -Out.
#   Prefetch file names and dates (last run of programs), disk reliability counters,
#   shadow-copy storage (vssadmin), component store analysis (DISM), reserved storage state (DISM),
#   sizes of the folders listed in -Paths (cleanup-rule folders a normal user cannot read),
#   the folders in Program Files\WindowsApps with their sizes, and every registered or provisioned app package.
# Folder sizes are summed without following junctions or symbolic links.
#Requires -RunAsAdministrator
param([Parameter(Mandatory = $true)][string]$Out, [string]$Paths = '')

$ErrorActionPreference = 'SilentlyContinue'
$result = [ordered]@{
    CollectedAt     = (Get-Date).ToString('o')
    Prefetch        = @()
    Reliability     = @()
    ShadowStorage   = ''
    ComponentStore  = ''
    ReservedStorage = ''
    FolderSizes     = @()
    WindowsApps     = @()
    Registered      = @()
}

function Measure-Tree([string]$root) {
    $total = [long]0
    $stack = New-Object 'System.Collections.Generic.Stack[string]'
    $stack.Push($root)
    while ($stack.Count -gt 0) {
        $dir = $stack.Pop()
        try { $items = (New-Object IO.DirectoryInfo $dir).GetFileSystemInfos() } catch { continue }
        foreach ($i in $items) {
            if ($i -is [IO.DirectoryInfo]) {
                if (($i.Attributes -band [IO.FileAttributes]::ReparsePoint) -eq 0) { $stack.Push($i.FullName) }
            } else { $total += $i.Length }
        }
    }
    return $total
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

if ($Paths -and (Test-Path -LiteralPath $Paths)) {
    $result.FolderSizes = @(Get-Content -LiteralPath $Paths -Encoding UTF8 | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | ForEach-Object {
        [ordered]@{ Path = $_; Bytes = (Measure-Tree $_) }
    })
}

$pf = $env:ProgramW6432
if (-not $pf) { $pf = $env:ProgramFiles }
$wa = Join-Path $pf 'WindowsApps'
$result.WindowsApps = @(Get-ChildItem -LiteralPath $wa -Directory -Force | Where-Object { ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -eq 0 } | ForEach-Object {
    [ordered]@{ Name = $_.Name; Bytes = (Measure-Tree $_.FullName) }
})

# Registered for any user, plus provisioned for new users. If this list cannot be read it stays empty and the app
# suggests nothing in WindowsApps.
$reg = @()
try { $reg += @(Get-AppxPackage -AllUsers -PackageTypeFilter Main, Framework, Resource, Bundle, Optional -ErrorAction Stop | ForEach-Object { $_.PackageFullName }) } catch { $reg = @() }
if ($reg.Count -gt 0) {
    try { $reg += @(Get-AppxProvisionedPackage -Online -ErrorAction Stop | ForEach-Object { $_.PackageName }) } catch { $reg = @() }
}
$result.Registered = @($reg | Where-Object { $_ } | Sort-Object -Unique)

$json = $result | ConvertTo-Json -Depth 4
$dir = Split-Path -Parent $Out
if ($dir -and -not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir | Out-Null }
[IO.File]::WriteAllText($Out, $json, (New-Object Text.UTF8Encoding($false)))
