# Installerer, opgraderer og afinstallerer pakken på bygge-maskinen.
$ErrorActionPreference = 'Stop'
$new = (Resolve-Path SmartClipboard.msi).Path; $old = (Resolve-Path gammel.msi).Path
function Msi([string]$what, [string[]]$more) {
    $p = Start-Process msiexec -ArgumentList (@($what) + $more + @('/qn', '/norestart', '/l*v', 'msi.log')) -PassThru -Wait
    if ($p.ExitCode -ne 0) { Get-Content msi.log | Select-String 'error|Return value 3' | Select-Object -Last 20; throw "msiexec $what gav kode $($p.ExitCode)" }
}
function Installed { Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*', 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue | Where-Object DisplayName -eq 'Smart Clipboard' }
function Check($ok, $text) { if (-not $ok) { throw "FEJL: $text" }; "ok: $text" }

$mine = "$env:LOCALAPPDATA\Programs\Smart Clipboard\SmartClipboard.exe"
$all = "$env:ProgramFiles\Smart Clipboard\SmartClipboard.exe"
$link = "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Smart Clipboard.lnk"
$data = "$env:LOCALAPPDATA\SmartClipboard"

Msi '/i' $old
Check (Test-Path $mine) 'installeret for brugeren'
Check (-not (Test-Path $all)) 'intet i Program Files'
Check (Test-Path $link) 'genvej i startmenuen'
Check ((Installed).DisplayVersion -eq '0.0.1') 'vises under installerede programmer'

# Opgradér, mens programmet kører, og efter at det har opdateret sig selv.
$p = Start-Process $mine -ArgumentList '--tray' -PassThru; Start-Sleep 8
Check (-not $p.HasExited) 'starter efter installation'
Msi '/i' $new
Check (Test-Path $mine) 'filen er der efter opgradering'
Check (@(Installed).Count -eq 1 -and (Installed).DisplayVersion -ne '0.0.1') 'den gamle version er fjernet'
Get-Process SmartClipboard -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2
$p = Start-Process $mine -ArgumentList '--tray' -PassThru; Start-Sleep 8
Check (-not $p.HasExited) 'starter efter opgradering'
Stop-Process $p; Start-Sleep 2

Msi '/x' $new
Check (-not (Test-Path (Split-Path $mine))) 'programmet er væk efter afinstallation'
Check (-not (Test-Path $link)) 'genvejen er væk'
Check (Test-Path $data) 'brugerens data bliver'

Msi '/i' @($new, 'ALLUSERS=1', 'MSIINSTALLPERUSER=""')
Check (Test-Path $all) 'kan lægges i Program Files'
Check (-not (Test-Path $mine)) 'og så ikke hos brugeren'
Msi '/x' @($new, 'ALLUSERS=1', 'MSIINSTALLPERUSER=""')
Check (-not (Test-Path $all)) 'og fjernes igen'
