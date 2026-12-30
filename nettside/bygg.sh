#!/usr/bin/env bash
# Lager den ferdige siden i docs: nettside/bygg.sh <installerfil> <repo-url>
# Navn og versjon kommer fra prosjektfilen, størrelse og sjekksum fra selve installeren.
set -euo pipefail
fil=$(realpath "$1") repo=${2%/}
cd "$(dirname "$0")/.."
proj=$(ls ./*.csproj)
prop() { dotnet msbuild "$proj" -getProperty:"$1"; }

rm -rf docs; mkdir docs; touch docs/.nojekyll
cp nettside/*.webp nettside/*.jpg nettside/inter* docs/
cp Assets/puls.png docs/ikon.png
f=$(basename "$fil")
side="https://$(basename "$(dirname "$repo")" | tr A-Z a-z).github.io/$(basename "$repo")"
sed -e "s|{{NAVN}}|$(prop Product)|g" -e "s|{{VERSJON}}|$(prop Version)|g" -e "s|{{FIL}}|$f|g" \
  -e "s|{{STORRELSE}}|$(( ($(stat -c %s "$fil") + 500000) / 1000000 ))|g" \
  -e "s|{{SHA256}}|$(sha256sum "$fil" | cut -c1-64 | tr a-f A-F)|g" \
  -e "s|{{LASTNED}}|$repo/releases/latest/download/$f|g" -e "s|{{REPO}}|$repo|g" -e "s|{{SIDE}}|$side|g" \
  nettside/index.html > docs/index.html
! grep -n '{{' docs/index.html
