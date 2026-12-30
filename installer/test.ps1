# Prøver installeren på Windows: installere, starte, oppdatere mens programmet kjører, avinstallere.
$ErrorActionPreference = 'Stop'
function Sjekk($ok, $hva) { if (-not $ok) { throw "FEIL: $hva" }; Write-Host "OK: $hva" }

$setup = (Get-Item dist/*-Setup.exe).FullName
$app = (Get-Item $setup).Name -replace '-Setup\.exe$', ''
$mappe = "$env:LOCALAPPDATA\Programs\$app"
$exe = "$mappe\$app.exe"
$start = "$([Environment]::GetFolderPath('Programs'))\$app.lnk"
$skrivebord = "$([Environment]::GetFolderPath('Desktop'))\$app.lnk"
$nokkel = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Puls-hardwaremonitor'

$pawnio = 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO'
Sjekk (-not (Test-Path $pawnio)) 'PawnIO finnes ikke fra før'

$p = Start-Process $setup '/S' -Wait -PassThru
Sjekk ($p.ExitCode -eq 0) 'installeren fullfører'
Sjekk (-not (Test-Path $pawnio)) 'stille installering rører ikke PawnIO'
Sjekk (Test-Path $exe) 'programmet er på plass'
Sjekk ((Test-Path $start) -and (Test-Path $skrivebord)) 'snarveier i Start-menyen og på skrivebordet'
$reg = Get-ItemProperty $nokkel
Sjekk ($reg.DisplayName -eq $app -and $reg.DisplayVersion -eq (Get-Item $exe).VersionInfo.ProductVersion.Split('+')[0]) "står i Windows som $($reg.DisplayName) $($reg.DisplayVersion)"

# RGB-sjekken: leser utstyret på maskinen, henter filen fra Corsair og prøver å koble til (iCUE finnes ikke her).
$rapport = "$env:RUNNER_TEMP\rgb.txt"
$p = Start-Process $exe "--rgb-rapport `"$rapport`" --hent-icue" -Wait -PassThru
$tekst = if (Test-Path $rapport) { Get-Content $rapport -Raw } else { '' }
Write-Host $tekst
Sjekk ($p.ExitCode -eq 0 -and $tekst -match '- Hovedkort: ') 'RGB-sjekken finner hovedkortet'
Sjekk ($tekst -match 'krever gratisprogrammet OpenRGB') 'RGB-sjekken ser at OpenRGB mangler'
Sjekk ($tekst -match 'Tilkobling til iCUE: Waiting') 'filen fra Corsair hentes, lastes og svarer'

# «Installer OpenRGB» i RGB-panelet: samme kommando som programmet starter når brukeren har sagt ja.
$openrgb = "$env:ProgramFiles\OpenRGB\OpenRGB.exe"
$oppgave = 'Sysblikk OpenRGB'
$jeg = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
Sjekk (-not (Test-Path $openrgb)) 'OpenRGB finnes ikke fra før'
$p = Start-Process $exe "--openrgb-oppsett på $jeg" -Wait -PassThru
Sjekk ($p.ExitCode -eq 0 -and (Test-Path $openrgb)) "OpenRGB installeres (svar $($p.ExitCode)): $((Get-Item $openrgb -ErrorAction Ignore).VersionInfo.ProductVersion)"
Sjekk (-not (Get-Service OpenRGB -ErrorAction Ignore)) 'den eksperimentelle tjenesten i OpenRGB er ikke med'
Sjekk (Test-Path $pawnio) 'PawnIO følger med når den mangler'
$t = Get-ScheduledTask $oppgave
Write-Host (Export-ScheduledTask $oppgave)
Sjekk ($t.Principal.RunLevel -eq 'Highest' -and $t.Triggers[0].CimClass.CimClassName -eq 'MSFT_TaskLogonTrigger' -and $t.Actions[0].Execute -eq $openrgb) 'OpenRGB starter ved pålogging, som administrator'
function Svarer { for ($i = 0; $i -lt 60; $i++) { try { ([Net.Sockets.TcpClient]::new('127.0.0.1', 6742)).Dispose(); return $true } catch { Start-Sleep 1 } }; $false }
Sjekk (Svarer) 'OpenRGB er startet og svarer'
Start-Process $exe "--rgb-rapport `"$rapport`"" -Wait
$tekst = Get-Content $rapport -Raw
Write-Host $tekst
Sjekk ($tekst -notmatch 'krever gratisprogrammet OpenRGB|ikke startet|svarer ikke') 'RGB-sjekken får kontakt med OpenRGB'
$tid = (Get-Item $openrgb).LastWriteTimeUtc
$p = Start-Process $exe "--openrgb-oppsett på $jeg" -Wait -PassThru
Sjekk ($p.ExitCode -eq 0 -and (Get-Item $openrgb).LastWriteTimeUtc -eq $tid -and @(Get-Process OpenRGB).Count -eq 1) 'OpenRGB som finnes fra før, røres ikke'

# Uten administrator skal brukeren kunne starte og slette oppgaven, men ikke endre den.
function UtenAdmin($kommando) {
  $ut = "$env:PUBLIC\uten-admin.txt"; Remove-Item $ut -ErrorAction Ignore
  Set-Content "$env:PUBLIC\uten-admin.cmd" "@echo off`r`n$kommando > `"$ut`" 2>&1`r`necho kode %errorlevel% >> `"$ut`""
  runas /trustlevel:0x20000 "cmd /c $env:PUBLIC\uten-admin.cmd" | Out-Null
  for ($i = 0; $i -lt 20; $i++) { Start-Sleep 1; $r = Get-Content $ut -Raw -ErrorAction Ignore; if ($r -match 'kode') { break } }
  Write-Host "uten admin: $kommando`n$r"; $r
}
$r = UtenAdmin 'net session'
Sjekk ($r -match 'kode [1-9]') 'prøven kjører uten administrator'
$r = UtenAdmin 'reg query "HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\TaskCache\Tree\Sysblikk OpenRGB"'
Sjekk ($r -match 'kode 0') 'oppgaven er synlig uten administrator'
$r = UtenAdmin 'schtasks /Change /TN "Sysblikk OpenRGB" /DISABLE'
Sjekk ($r -match 'kode [1-9]') 'oppgaven kan ikke endres uten administrator'
Get-Process OpenRGB | Stop-Process -Force; Start-Sleep 2
$r = UtenAdmin 'schtasks /Run /TN "Sysblikk OpenRGB"'
Sjekk ($r -match 'kode 0' -and (Svarer)) 'OpenRGB kan startes uten administrator'
$r = UtenAdmin 'schtasks /Delete /TN "Sysblikk OpenRGB" /F'
Sjekk ($r -match 'kode 0' -and -not (Get-ScheduledTask $oppgave -ErrorAction Ignore)) 'oppstarten kan slås av uten administrator'
$p = Start-Process $exe "--openrgb-oppsett på $jeg" -Wait -PassThru
Sjekk ($p.ExitCode -eq 0 -and (Get-ScheduledTask $oppgave)) 'oppstarten kan slås på igjen'
$p = Start-Process $exe "--openrgb-oppsett av $jeg" -Wait -PassThru
Sjekk ($p.ExitCode -eq 0 -and -not (Get-ScheduledTask $oppgave -ErrorAction Ignore)) 'oppstarten kan slås av som administrator'
$p = Start-Process $exe "--openrgb-oppsett på $jeg" -Wait -PassThru

$kjorer = Start-Process $exe -PassThru
for ($i = 0; $i -lt 30 -and $kjorer.MainWindowHandle -eq 0; $i++) { Start-Sleep 1; $kjorer.Refresh() }
Sjekk (-not $kjorer.HasExited -and $kjorer.MainWindowHandle -ne 0) "vinduet åpnes: $($kjorer.MainWindowTitle)"
Start-Sleep 5
$p = Start-Process $setup '/S' -Wait -PassThru
Sjekk ($p.ExitCode -eq 2) 'installeren stopper når programmet kjører'
$null = $kjorer.CloseMainWindow()
Sjekk ($kjorer.WaitForExit(15000)) 'programmet lukkes'
Sjekk (Test-Path "$env:APPDATA\Puls\settings.json") 'innstillingene lagres'

$p = Start-Process $setup '/S' -Wait -PassThru
Sjekk ($p.ExitCode -eq 0) 'oppdatering oppå gammel versjon'

# OpenRGB tok med PawnIO. Fjern den, så installeren også får prøvd seg.
Get-Process OpenRGB -ErrorAction Ignore | Stop-Process -Force; Start-Sleep 1
Start-Process (Join-Path (Get-ItemProperty $pawnio).InstallLocation 'PawnIO_setup.exe') '-uninstall -silent' -Wait -ErrorAction Continue
if (Test-Path $pawnio) { Write-Host (Get-ItemProperty $pawnio | Out-String) }
Sjekk (-not (Test-Path $pawnio)) 'PawnIO er fjernet før neste prøve'
$p = Start-Process $setup '/S /PAWNIO' -Wait -PassThru
Sjekk ($p.ExitCode -eq 0 -and (Test-Path $pawnio)) "PawnIO installeres: $((Get-ItemProperty $pawnio -ErrorAction Ignore).DisplayVersion)"
Sjekk ([bool](Get-CimInstance Win32_SystemDriver -Filter "Name='PawnIO'")) 'driveren er registrert i Windows'
$fil = Join-Path (Get-ItemProperty $pawnio).InstallLocation 'PawnIOLib.dll'
$tid = (Get-Item $fil).LastWriteTimeUtc
$p = Start-Process $setup '/S /PAWNIO' -Wait -PassThru
Sjekk ($p.ExitCode -eq 0 -and (Get-Item $fil).LastWriteTimeUtc -eq $tid) 'PawnIO som finnes fra før, røres ikke'

Set-Content "$mappe\egen-fil.txt" 'x'
Start-Process "$mappe\Avinstaller.exe" '/S' -Wait
for ($i = 0; $i -lt 20 -and (Test-Path $nokkel); $i++) { Start-Sleep 1 } # avinstalleren kjører videre fra en kopi
Start-Sleep 1
Sjekk (-not ((Test-Path $exe) -or (Test-Path $nokkel) -or (Test-Path $start) -or (Test-Path $skrivebord))) 'avinstalleringen fjerner alt'
Sjekk (-not (Test-Path "$env:LOCALAPPDATA\Puls\icue")) 'filen fra Corsair er slettet'
Sjekk ((Test-Path "$mappe\egen-fil.txt") -and (Test-Path "$env:APPDATA\Puls\settings.json")) 'egne filer og innstillinger blir igjen'
Sjekk (-not (Get-ScheduledTask $oppgave -ErrorAction Ignore)) 'oppgaven som starter OpenRGB er slettet'
Sjekk (Test-Path $openrgb) 'OpenRGB blir igjen, andre programmer kan bruke det'
Sjekk (Test-Path $pawnio) 'PawnIO blir igjen, andre programmer kan bruke den'
