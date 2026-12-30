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
Sjekk (Test-Path $pawnio) 'PawnIO blir igjen, andre programmer kan bruke den'
