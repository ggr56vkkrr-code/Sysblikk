# Prøver automatisk oppdatering på Windows: en gammel utgave (0.0.1) henter den nye fra en lokal tjener.
$ErrorActionPreference = 'Stop'
function Sjekk($ok, $hva) { if (-not $ok) { throw "FEIL: $hva" }; Write-Host "OK: $hva" }
function Vent($sek, [scriptblock]$til) { for ($i = 0; $i -lt $sek; $i++) { if (& $til) { return $true }; Start-Sleep 1 }; return [bool](& $til) }

$ny = Get-Item dist/*-Setup.exe
$gammel = (Get-Item dist-gammel/*-Setup.exe).FullName
$app = $ny.Name -replace '-Setup\.exe$', ''
$exe = "$env:LOCALAPPDATA\Programs\$app\$app.exe"
$skrivebord = "$([Environment]::GetFolderPath('Desktop'))\$app.lnk"
$hentet = "$env:LOCALAPPDATA\Puls\oppdatering"
$nyVersjon = $ny.VersionInfo.ProductVersion.Trim()
$sha = (Get-FileHash $ny -Algorithm SHA256).Hash.ToLower()
function Versjon { if (Test-Path $exe) { (Get-Item $exe).VersionInfo.ProductVersion.Split('+')[0] } }
function Kjorende { @(Get-Process $app -ErrorAction SilentlyContinue) }

$rot = (New-Item -ItemType Directory "$env:RUNNER_TEMP\tjener").FullName
Copy-Item $ny $rot
function Tilby($kontrollsum) {
  @{ tag_name = "v$nyVersjon"; html_url = 'http://localhost:8765/'
     assets = @(@{ name = $ny.Name; digest = "sha256:$kontrollsum"; browser_download_url = "http://localhost:8765/$($ny.Name)" })
  } | ConvertTo-Json -Depth 5 | Set-Content "$rot\latest.json"
}
function Installer-Gammel {
  $p = Start-Process $gammel '/S' -Wait -PassThru
  Sjekk ($p.ExitCode -eq 0 -and (Versjon) -eq '0.0.1') 'gammel versjon er installert'
}
function Start-App {
  $p = Start-Process $exe -PassThru
  Sjekk (Vent 30 { $p.Refresh(); $p.MainWindowHandle -ne 0 }) 'vinduet åpnes'
  $p
}

$tjener = Start-Process python "-m http.server 8765 --bind localhost --directory `"$rot`"" -PassThru -WindowStyle Hidden
try {
  Write-Host '--- Feil kontrollsum'
  Installer-Gammel
  Tilby ('0' * 64)
  $p = Start-App
  Sjekk (Vent 30 { Test-Path $hentet }) 'nedlastingen starter'
  Start-Sleep 10
  Sjekk (-not (Get-ChildItem $hentet)) 'en fil med feil kontrollsum blir kastet'
  $null = $p.CloseMainWindow(); $null = $p.WaitForExit(15000)
  Start-Sleep 5
  Sjekk ((Versjon) -eq '0.0.1') 'og blir ikke installert'

  Write-Host '--- Oppdatering når programmet lukkes'
  Tilby $sha
  Remove-Item $skrivebord
  $p = Start-App
  Sjekk (Vent 40 { Test-Path "$hentet\$nyVersjon-$sha.exe" }) 'ny versjon er hentet'
  Start-Sleep 3
  Sjekk ((Versjon) -eq '0.0.1') 'ingenting byttes mens programmet kjører'
  $null = $p.CloseMainWindow(); $null = $p.WaitForExit(15000)
  Sjekk (Vent 60 { (Versjon) -eq $nyVersjon }) "oppdatert til $nyVersjon"
  Start-Sleep 5
  Sjekk ((Kjorende).Count -eq 0) 'programmet åpner seg ikke igjen etter lukking'
  Sjekk (-not (Test-Path $skrivebord)) 'slettet snarvei kommer ikke tilbake'

  Write-Host '--- Knappen «Oppdater»'
  Installer-Gammel
  $p = Start-App
  Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
  $navn = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, 'Oppdater')
  $script:knapp = $null
  Sjekk (Vent 30 { $script:knapp = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle).FindFirst('Descendants', $navn); $null -ne $script:knapp }) 'knappen vises'
  $script:knapp.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
  Sjekk (Vent 60 { (Versjon) -eq $nyVersjon }) "oppdatert til $nyVersjon"
  Sjekk (Vent 40 { @(Kjorende | Where-Object MainWindowHandle -ne 0).Count -eq 1 }) 'programmet åpnes igjen'
  Kjorende | ForEach-Object { $null = $_.CloseMainWindow() }
  Sjekk (Vent 20 { (Kjorende).Count -eq 0 }) 'programmet lukkes'

  # Kjøremaskinen er administrator, og da brukes ventende filer med vilje ikke ved start. Derfor en vanlig bruker her.
  Write-Host '--- PC-en slås av før programmet lukkes: vanlig bruker, oppdateres ved neste start'
  $bruker = 'sysblikktest'
  $passord = ConvertTo-SecureString "Pw1!$([guid]::NewGuid())" -AsPlainText -Force
  $null = New-LocalUser $bruker -Password $passord
  Add-LocalGroupMember -SID 'S-1-5-32-545' -Member $bruker -ErrorAction SilentlyContinue
  $felles = "$env:PUBLIC\gammel-Setup.exe"
  Copy-Item $gammel $felles
  function Start-Som($fil, $arg) {
    $i = [Diagnostics.ProcessStartInfo]::new($fil, $arg)
    $i.UserName = $bruker; $i.Password = $passord; $i.Domain = $env:COMPUTERNAME
    $i.LoadUserProfile = $true; $i.UseShellExecute = $false; $i.WorkingDirectory = 'C:\'
    [Diagnostics.Process]::Start($i)
  }
  $p = Start-Som $felles '/S'; $p.WaitForExit()
  $profil = (Get-CimInstance Win32_UserProfile | Where-Object SID -eq (Get-LocalUser $bruker).SID.Value).LocalPath
  $exe = "$profil\AppData\Local\Programs\$app\$app.exe"
  $hentet = "$profil\AppData\Local\Puls\oppdatering"
  Sjekk ($p.ExitCode -eq 0 -and (Versjon) -eq '0.0.1') 'gammel versjon er installert'
  $p = Start-Som $exe ''
  Sjekk (Vent 60 { Test-Path "$hentet\$nyVersjon-$sha.exe" }) 'ny versjon er hentet'
  Kjorende | Stop-Process -Force
  Sjekk ((Vent 15 { (Kjorende).Count -eq 0 }) -and (Versjon) -eq '0.0.1') 'avbrutt uten å bli installert'
  $p = Start-Som $exe ''
  Sjekk (Vent 60 { (Versjon) -eq $nyVersjon }) "oppdatert til $nyVersjon ved neste start"
  Sjekk (Vent 40 { @(Kjorende | Where-Object MainWindowHandle -ne 0).Count -eq 1 }) 'programmet åpnes i ny versjon'
  Kjorende | Stop-Process -Force

  Sjekk (-not (Test-Path 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO')) 'oppdateringene rører ikke PawnIO'
  # Rydd opp, så neste test starter på en ren maskin.
  Start-Process "$env:LOCALAPPDATA\Programs\$app\Avinstaller.exe" '/S' -Wait
  Sjekk (Vent 20 { -not (Test-Path "$env:LOCALAPPDATA\Programs\$app\$app.exe") }) 'avinstallert'
  Sjekk (Vent 10 { -not (Test-Path "$env:LOCALAPPDATA\Puls\oppdatering") }) 'nedlastede oppdateringer er slettet'
  Remove-Item -Recurse "$env:APPDATA\Puls"
} finally { Stop-Process $tjener -ErrorAction SilentlyContinue }
