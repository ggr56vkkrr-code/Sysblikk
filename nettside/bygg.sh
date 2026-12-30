#!/usr/bin/env bash
# Lager den ferdige siden i dist/nettside: nettside/bygg.sh <installerfil> <repo-url>
# Navn og versjon kommer fra prosjektfilen, størrelse og sjekksum fra selve installeren.
set -euo pipefail
fil=$(realpath "$1") repo=${2%/}
cd "$(dirname "$0")/.."
proj=$(ls ./*.csproj)
prop() { dotnet msbuild "$proj" -getProperty:"$1"; }

rm -rf dist/nettside; mkdir -p dist/nettside
cp nettside/*.webp nettside/inter* dist/nettside/
cp Assets/puls.png dist/nettside/ikon.png
f=$(basename "$fil")
sed -e "s|{{NAVN}}|$(prop Product)|g" -e "s|{{VERSJON}}|$(prop Version)|g" -e "s|{{FIL}}|$f|g" \
  -e "s|{{STORRELSE}}|$(( ($(stat -c %s "$fil") + 500000) / 1000000 ))|g" \
  -e "s|{{SHA256}}|$(sha256sum "$fil" | cut -c1-64 | tr a-f A-F)|g" \
  -e "s|{{LASTNED}}|$repo/releases/latest/download/$f|g" -e "s|{{REPO}}|$repo|g" \
  nettside/index.html > dist/nettside/index.html
! grep -n '{{' dist/nettside/index.html
