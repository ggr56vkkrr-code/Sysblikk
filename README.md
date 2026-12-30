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
- «RGB-lys» nederst i vinduet setter farge på lysene, felles eller for hver enhet og kontakt, og viser hva som er funnet på PC-en:
  - Corsair styres gjennom iCUE sin tilkobling for andre programmer (iCUE SDK). Lisensen tillater ikke at vi deler ut dll-en, så brukeren henter den fra Corsair i panelet. Adresse og kontrollsummer står i `RgbIcue.cs`. Viftekontrollere deles opp i vifter og lyslister når iCUE oppgir dem.
  - Resten styres gjennom [OpenRGB](https://openrgb.org), som må kjøre med «SDK Server» på. Etter et ja fra brukeren henter Sysblikk det (med PawnIO og Visual C++ hvis de mangler), installerer det og legger en oppgave i Oppgaveplanlegging som starter det ved pålogging. En OpenRGB som finnes fra før, røres ikke. Adresser og kontrollsummer står i `RgbSetup.cs`.
  - Kontakter for vifter og lyslister må få vite antall lys. Det settes i panelet, og lagres av OpenRGB.
  - Kjører iCUE, hoppes Corsair-utstyr over i OpenRGB. Kjører SignalRGB, settes ingen farger.
  - «Rydd opp» vises når noe forstyrrer: den lukker SignalRGB, slår av oppstarten og tjenesten til det, slår av lystjenesten til Armoury Crate (`LightingService`), lar iCUE være alene om Corsair, og starter OpenRGB som administrator. «Slå på igjen» angrer, og det gjør avinstalleringen også. Se `RgbCleanup.cs` og `RgbOpenSettings.cs`.
  - `Sysblikk.exe --rgb-rapport fil.txt` skriver funnene til en fil uten å åpne vinduet eller endre lys.
- Sensorer leses med LibreHardwareMonitorLib, OpenRGB med OpenRGB.NET. GUI er laget med Avalonia.

## Installer og nedlastingsside

- `installer/bygg.sh` bygger programmet og `dist/Sysblikk-Setup.exe`. Navn og versjon hentes fra `Puls.csproj`.
- Ny versjon: øk `<Version>` i `Puls.csproj`, legg endringen på `main`, og kjør Actions > Publiser > Run workflow. Alle som har 1.4.0 eller nyere, får den da automatisk.
- Nedlastingssiden redigeres i `nettside/`. `docs/` lages av `nettside/bygg.sh` og vises av GitHub Pages, så den skal ikke redigeres for hånd.
