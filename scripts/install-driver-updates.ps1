# PC Setup Helper - installs the Windows Update driver updates the user approved in the app.
# Runs elevated (the app starts it with "Run as administrator"). Log: logs\driver-install.log
param([string]$Ids = "")
$log = Join-Path (Split-Path $PSScriptRoot -Parent) "logs\driver-install.log"
function Say($t) { Add-Content -Path $log -Value ("{0}  {1}" -f (Get-Date -Format s), $t) -Encoding UTF8 }
try {
    $want = $Ids -split "," | Where-Object { $_ }
    $session  = New-Object -ComObject Microsoft.Update.Session
    $searcher = $session.CreateUpdateSearcher()
    $found    = $searcher.Search("IsInstalled=0 and Type='Driver'").Updates
    $todo     = New-Object -ComObject Microsoft.Update.UpdateColl
    foreach ($u in $found) { if ($want -contains $u.Identity.UpdateID) { [void]$todo.Add($u); Say ("selected: " + $u.Title) } }
    if ($todo.Count -eq 0) { Say "nothing to install (updates already installed or withdrawn)"; exit 0 }
    $dl = $session.CreateUpdateDownloader(); $dl.Updates = $todo; $r = $dl.Download()
    Say ("download result code " + $r.ResultCode)
    $inst = $session.CreateUpdateInstaller(); $inst.Updates = $todo; $r = $inst.Install()
    Say ("install result code " + $r.ResultCode + "; restart needed: " + $r.RebootRequired)
} catch { Say ("ERROR " + $_.Exception.Message); exit 1 }
