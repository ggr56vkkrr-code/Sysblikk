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
$r = UtenAdmin 'schtasks /Query /TN "Sysblikk OpenRGB"'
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

# «Rydd opp»: etterlignede tjenester og SignalRGB med samme navn som de ekte.
$falsk = "$env:PUBLIC\falsk"; New-Item -ItemType Directory $falsk -Force | Out-Null
$kode = 'using System.ServiceProcess; class P : ServiceBase { static void Main(string[] a) { if (a.Length > 0) System.Threading.Thread.Sleep(600000); else Run(new P()); } }'
Set-Content "$falsk\p.cs" $kode
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /r:System.ServiceProcess.dll "/out:$falsk\LightingService.exe" "$falsk\p.cs"
Copy-Item "$falsk\LightingService.exe" "$falsk\SignalRgbService.exe"; Copy-Item "$falsk\LightingService.exe" "$falsk\SignalRgb.exe"
sc.exe create LightingService binPath= "$falsk\LightingService.exe" start= auto | Out-Null
sc.exe create SignalRgbService binPath= "$falsk\SignalRgbService.exe" start= delayed-auto | Out-Null
Start-Service LightingService, SignalRgbService
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$godkjent = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run'
if (-not (Test-Path $run)) { New-Item $run -Force | Out-Null }
Set-ItemProperty $run 'SignalRgb' "$falsk\SignalRgb.exe --silent"
Start-Process "$falsk\SignalRgb.exe" x
# OpenRGB startet uten administrator, slik mange gjør det selv.
Get-Process OpenRGB | Stop-Process -Force; Start-Sleep 1
runas /trustlevel:0x20000 "`"$openrgb`" --server --startminimized" | Out-Null
Sjekk (Svarer) 'OpenRGB kjører uten administrator'
$for = (Get-Process OpenRGB).Id
function Rapport { Start-Process $exe "--rgb-rapport `"$rapport`"" -Wait; $r = Get-Content $rapport -Raw; Write-Host $r; $r }
$tekst = Rapport
Sjekk ($tekst -match 'lukke SignalRGB' -and $tekst -match 'hindre at SignalRGB' -and $tekst -match 'lystjenesten til Armoury Crate') 'RGB-sjekken ser det som forstyrrer'
Sjekk ($tekst -match 'PawnIO: ja\.' -and $tekst -match 'Har lett \d+ ganger') 'rapporten viser at driveren kjører, og hva OpenRGB skriver'
Sjekk ($tekst -match 'som administrator: nei') 'RGB-sjekken ser at OpenRGB mangler administrator'
$p = Start-Process $exe "--rgb-rydd på $jeg" -Wait -PassThru
function Starter($t) { sc.exe qc $t | Select-String START_TYPE }
Write-Host "svar $($p.ExitCode)"; Write-Host (Starter LightingService) (Starter SignalRgbService)
Sjekk ($p.ExitCode -eq 0 -and (Get-Service LightingService).Status -eq 'Stopped' -and (Get-Service SignalRgbService).Status -eq 'Stopped') 'tjenestene er stoppet'
Sjekk ("$(Starter LightingService)" -match 'DISABLED' -and "$(Starter SignalRgbService)" -match 'DEMAND') 'tjenestene starter ikke av seg selv'
Sjekk (-not (Get-Process SignalRgb -ErrorAction Ignore) -and (Get-ItemProperty $godkjent).SignalRgb[0] -eq 3) 'SignalRGB er lukket og starter ikke med Windows'
Sjekk ((Svarer) -and (Get-Process OpenRGB).Id -ne $for) 'OpenRGB er startet på nytt'
$tekst = Rapport
Sjekk ($tekst -match 'som administrator: ja' -and $tekst -notmatch 'Sysblikk kan ordne det' -and $tekst -match 'Sysblikk har slått av') 'ingenting forstyrrer lenger, og det kan angres'
$p = Start-Process $exe "--rgb-rydd angre $jeg" -Wait -PassThru
Sjekk ($p.ExitCode -eq 0 -and (Get-Service LightingService).Status -eq 'Running' -and (Get-Service SignalRgbService).Status -eq 'Running') 'angre starter tjenestene igjen'
Sjekk ("$(Starter LightingService)" -match 'AUTO_START' -and "$(Starter SignalRgbService)" -match 'DELAYED' -and -not (Get-ItemProperty $godkjent).PSObject.Properties['SignalRgb']) 'alt starter som før'
Sjekk ((Rapport) -notmatch 'Sysblikk har slått av') 'ingenting å angre lenger'
$p = Start-Process $exe "--rgb-rydd på $jeg" -Wait -PassThru # avinstalleringen skal angre dette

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
Write-Host (Get-ItemProperty $pawnio | Out-String)
cmd /c (Get-ItemProperty $pawnio).QuietUninstallString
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
Sjekk ((Get-Service LightingService).Status -eq 'Running' -and -not (Test-Path 'HKLM:\SOFTWARE\Sysblikk\Lys')) 'avinstalleringen slår på igjen lysstyringen i andre programmer'
Sjekk (-not (Test-Path "$env:LOCALAPPDATA\Puls\icue")) 'filen fra Corsair er slettet'
Sjekk ((Test-Path "$mappe\egen-fil.txt") -and (Test-Path "$env:APPDATA\Puls\settings.json")) 'egne filer og innstillinger blir igjen'
Sjekk (-not (Get-ScheduledTask $oppgave -ErrorAction Ignore)) 'oppgaven som starter OpenRGB er slettet'
Sjekk (Test-Path $openrgb) 'OpenRGB blir igjen, andre programmer kan bruke det'
Sjekk (Test-Path $pawnio) 'PawnIO blir igjen, andre programmer kan bruke den'
