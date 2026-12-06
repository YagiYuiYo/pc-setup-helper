# Input methods: keep English (Australia) + Sogou Pinyin; remove Microsoft Pinyin and Spanish.
# Ctrl+Shift switches between English and Sogou (language hotkey); Alt+Shift freed.
# Writes input-methods-result.txt; backup in input-methods-backup.json; run with -Undo to restore.
param([switch]$Undo)
$out = Join-Path $PSScriptRoot 'input-methods-result.txt'
$bak = Join-Path $PSScriptRoot 'input-methods-backup.json'
Add-Type -TypeDefinition @'
using System; using System.Runtime.InteropServices;
public static class Lt { [DllImport("user32.dll")] public static extern bool SystemParametersInfo(uint a, uint u, IntPtr p, uint f); }
'@
function TipName($tip) {
  if ($tip -match '^[0-9A-F]{4}:\{([0-9A-F-]+)\}\{([0-9A-F-]+)\}$') {
    $k = "HKLM:\SOFTWARE\Microsoft\CTF\TIP\{$($Matches[1])}\LanguageProfile\0x00000804\{$($Matches[2])}"
    $d = (Get-ItemProperty $k -ErrorAction SilentlyContinue).Description
    if (-not $d) { $d = (Get-ItemProperty "HKLM:\SOFTWARE\Microsoft\CTF\TIP\{$($Matches[1])}" -ErrorAction SilentlyContinue).Description }
    return "$d"
  }
  return 'keyboard layout'
}
function Show($label) {
  "--- $label ---"
  $ll = Get-WinUserLanguageList; foreach ($l in $ll) { foreach ($t in $l.InputMethodTips) { "{0,-12} {1}  [{2}]" -f $l.LanguageTag, (TipName $t), $t } ; if ($l.InputMethodTips.Count -eq 0) { "{0,-12} (no input method listed)" -f $l.LanguageTag } }
  $tg = Get-ItemProperty 'HKCU:\Keyboard Layout\Toggle'
  "Hotkeys: Language=$($tg.'Language Hotkey') Layout=$($tg.'Layout Hotkey')   (1=Left Alt+Shift, 2=Ctrl+Shift, 3=none)"
}
& {
if ($Undo) {
  $b = Get-Content $bak -Raw | ConvertFrom-Json
  $list = New-WinUserLanguageList $b.langs[0].tag; $list[0].InputMethodTips.Clear(); $b.langs[0].tips | % { $list[0].InputMethodTips.Add($_) }
  for ($i = 1; $i -lt $b.langs.Count; $i++) { $list.Add($b.langs[$i].tag); $list[$i].InputMethodTips.Clear(); $b.langs[$i].tips | % { $list[$i].InputMethodTips.Add($_) } }
  Set-WinUserLanguageList $list -Force
  Set-ItemProperty 'HKCU:\Keyboard Layout\Toggle' -Name 'Hotkey' -Value $b.hotkey
  Set-ItemProperty 'HKCU:\Keyboard Layout\Toggle' -Name 'Language Hotkey' -Value $b.lang
  Set-ItemProperty 'HKCU:\Keyboard Layout\Toggle' -Name 'Layout Hotkey' -Value $b.layout
  [Lt]::SystemParametersInfo(0x5B, 0, [IntPtr]::Zero, 0) | Out-Null
  Show 'RESTORED'; return
}
Show 'BEFORE'
$list = Get-WinUserLanguageList
$tg = Get-ItemProperty 'HKCU:\Keyboard Layout\Toggle'
if (-not (Test-Path $bak)) {
  @{ langs = @($list | % { @{ tag = $_.LanguageTag; tips = @($_.InputMethodTips) } }); hotkey = $tg.Hotkey; lang = $tg.'Language Hotkey'; layout = $tg.'Layout Hotkey' } |
    ConvertTo-Json -Depth 5 | Out-File $bak -Encoding utf8
}
$zh = $list | ? { $_.LanguageTag -like 'zh-Hans*' }
$ms = @($zh.InputMethodTips | ? { $_ -match '81D4E9C9-1D3B-41BC-9E6C-4B40BF79E35E' })   # Microsoft Pinyin
$sg = @($zh.InputMethodTips | ? { $_ -match 'E7EA138E-69F8-11D7-A6EA-00065B844310' })   # Sogou Pinyin
"Microsoft Pinyin entries found: $($ms.Count)   Sogou entries found: $($sg.Count)"
if ($sg.Count -lt 1) { "ABORT: Sogou not identified in the Chinese language - nothing changed."; return }
foreach ($t in $ms) { [void]$zh.InputMethodTips.Remove($t) }
$en = $list | ? { $_.LanguageTag -eq 'en-AU' }
if ($en -and $en.InputMethodTips.Count -eq 0) { $en.InputMethodTips.Add('0C09:00000409') }   # US keyboard under English (Australia)
foreach ($l in @($list | ? { $_.LanguageTag -like 'es-*' })) { [void]$list.Remove($l) }
Set-WinUserLanguageList $list -Force
Set-ItemProperty 'HKCU:\Keyboard Layout\Toggle' -Name 'Hotkey' -Value '2'
Set-ItemProperty 'HKCU:\Keyboard Layout\Toggle' -Name 'Language Hotkey' -Value '2'
Set-ItemProperty 'HKCU:\Keyboard Layout\Toggle' -Name 'Layout Hotkey' -Value '3'
[Lt]::SystemParametersInfo(0x5B, 0, [IntPtr]::Zero, 0) | Out-Null     # SPI_SETLANGTOGGLE: reload hotkeys now
Show 'AFTER'
} *>&1 | Out-File -FilePath $out -Encoding utf8 -Width 300
