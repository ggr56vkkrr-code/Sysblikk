#!/usr/bin/env bash
# Bygger programmet og installeren til dist/. Krever .NET 10 SDK og NSIS (Ubuntu: sudo apt install nsis).
# Navn og versjon kommer fra prosjektfilen: <Product> (ellers <AssemblyName>) og <Version>.
set -euo pipefail
cd "$(dirname "$0")/.."

proj=$(ls ./*.csproj)
# Ekstra argumenter sendes til dotnet, for eksempel -p:Version=0.0.1. DIST er mappen resultatet legges i.
dist=${DIST:-dist}
prop() { dotnet msbuild "$proj" -getProperty:"$1" "${args[@]}"; }
args=("$@")
name=$(prop Product) app=$(prop AssemblyName) version=$(prop Version)
icon=$PWD/$(prop ApplicationIcon)
# Mappen for innstillinger står i Settings.cs, så avinstalleren sletter alltid den riktige.
settings=$(sed -nE 's/.*SpecialFolder\.ApplicationData\), "([^"]+)", "settings\.json".*/\1/p' Settings.cs)
[ -n "$settings" ] || { echo "Fant ikke mappen for innstillinger i Settings.cs" >&2; exit 1; }

mkdir -p dist "$dist"
# Den offisielle installeren for PawnIO, uendret. Den sier selv: "This installer can be redistributed unmodified."
# Ny versjon: bytt adresse og sjekksum.
pawnio=$PWD/dist/PawnIO_setup-2.2.0.exe
pawnio_sha=1f519a22e47187f70a1379a48ca604981c4fcf694f4e65b734aaa74a9fba3032
[ -f "$pawnio" ] || curl -fsSL --retry 3 -o "$pawnio" https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe
echo "$pawnio_sha  $pawnio" | sha256sum -c - || { rm -f "$pawnio"; exit 1; }
dotnet publish "$proj" -c Release -r win-x64 --self-contained -o "$dist/app" "${args[@]}" \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
makensis -V2 -WX -DNAME="$name" -DAPP="$app" -DSETTINGS="$settings" -DVERSION="$version" \
  -DEXE="$PWD/$dist/app/$app.exe" -DICON="$icon" -DPAWNIO="$pawnio" -DOUTFILE="$PWD/$dist/$app-Setup.exe" installer/installer.nsi
echo "Ferdig: $dist/$app-Setup.exe ($name $version)"
