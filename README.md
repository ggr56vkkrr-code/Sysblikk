# Sysblikk

Enkel hardware-monitor for Windows: prosessor, skjermkort, minne, disk og nettverk.

- Bygg: `dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true`
- `Sysblikk.exe --demo` viser oppdiktede tall. Tema velges i appen under «Tilpass».
- Prosessortemperatur krever driveren PawnIO (pawnio.eu) og at Sysblikk kjører som administrator.
- Innstillinger lagres i `%APPDATA%\Puls\settings.json` (mappa har beholdt det gamle navnet). Slett filen for å starte på nytt.
- Sysblikk åpner der vinduet sto sist. Er den skjermen koblet fra, åpner det midt på hovedskjermen.
- Topplinja vises når musen er øverst i vinduet. Kan slås av under «Tilpass».
- Kort flyttes og strekkes med musen. Oppsettet er et rutenett på 24 x 24 som følger vinduet.
- Innholdet i hvert kort har egne oppsett for lave, vanlige og høye bokser. De står i `MainWindow.Cards.cs`.
- Tekststørrelsen settes per boks under «Tilpass», eller med Ctrl og musehjulet over boksen.
- Er PawnIO installert, ber Sysblikk om administrator ved oppstart. Kan slås av under «Tilpass».
- Klokkefart og strømbruk for prosessoren krever det samme som temperaturen.
- Sysblikk ser etter ny versjon på GitHub ved start og hver sjette time, laster den ned og installerer den når programmet lukkes. «Oppdater» nederst i vinduet gjør det med en gang. Kan slås av under «Tilpass». Gjelder installert utgave; en løs exe-fil viser bare lenke til nedlastingen.
- Sensorer leses med LibreHardwareMonitorLib. GUI er laget med Avalonia.

## Installer og nedlastingsside

- `installer/bygg.sh` bygger programmet og `dist/Sysblikk-Setup.exe`. Navn og versjon hentes fra `Puls.csproj`.
- Ny versjon: øk `<Version>` i `Puls.csproj`, legg endringen på `main`, og kjør Actions > Publiser > Run workflow. Alle som har 1.4.0 eller nyere, får den da automatisk.
- Nedlastingssiden redigeres i `nettside/`. `docs/` lages av `nettside/bygg.sh` og vises av GitHub Pages, så den skal ikke redigeres for hånd.
