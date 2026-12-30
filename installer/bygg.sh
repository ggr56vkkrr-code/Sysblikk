#!/usr/bin/env bash
# Bygger programmet og installeren til dist/. Krever .NET 10 SDK og NSIS (Ubuntu: sudo apt install nsis).
# Navn og versjon kommer fra prosjektfilen: <Product> (ellers <AssemblyName>) og <Version>.
set -euo pipefail
cd "$(dirname "$0")/.."

proj=$(ls ./*.csproj)
prop() { dotnet msbuild "$proj" -getProperty:"$1"; }
name=$(prop Product) app=$(prop AssemblyName) version=$(prop Version)
icon=$PWD/$(prop ApplicationIcon)
# Mappen for innstillinger står i Settings.cs, så avinstalleren sletter alltid den riktige.
settings=$(sed -nE 's/.*SpecialFolder\.ApplicationData\), "([^"]+)", "settings\.json".*/\1/p' Settings.cs)
[ -n "$settings" ] || { echo "Fant ikke mappen for innstillinger i Settings.cs" >&2; exit 1; }

mkdir -p dist
dotnet publish "$proj" -c Release -r win-x64 --self-contained -o dist/app \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
makensis -V2 -WX -DNAME="$name" -DAPP="$app" -DSETTINGS="$settings" -DVERSION="$version" \
  -DEXE="$PWD/dist/app/$app.exe" -DICON="$icon" -DOUTFILE="$PWD/dist/$app-Setup.exe" installer/installer.nsi
echo "Ferdig: dist/$app-Setup.exe ($name $version)"
