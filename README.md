# Puls

Enkel hardware-monitor for Windows: prosessor, skjermkort, minne, disk og nettverk.

- Bygg: `dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true`
- `Puls.exe --demo` viser oppdiktede tall. Tema velges i appen under «Tilpass».
- Prosessortemperatur krever driveren PawnIO (pawnio.eu) og at Puls kjører som administrator.
- Innstillinger lagres i `%APPDATA%\Puls\settings.json`. Slett filen for å starte på nytt.
- Puls åpner der vinduet sto sist. Er den skjermen koblet fra, åpner det midt på hovedskjermen.
- Topplinja vises når musen er øverst i vinduet. Kan slås av under «Tilpass».
- Kort flyttes og strekkes med musen. Oppsettet er et rutenett på 24 x 24 som følger vinduet.
- Er PawnIO installert, ber Puls om administrator ved oppstart. Kan slås av under «Tilpass».
- Klokkefart og strømbruk for prosessoren krever det samme som temperaturen.
- Sensorer leses med LibreHardwareMonitorLib. GUI er laget med Avalonia.
