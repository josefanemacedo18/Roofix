#!/usr/bin/env bash
# Compila o Roofix (Release), roda os testes e gera dist/Roofix-<versão>-Setup.exe
set -euo pipefail
cd "$(dirname "$0")/.."
VERSION=$(grep -oP '(?<=<Version>)[^<]+' src/Roofix.Revit/Roofix.Revit.csproj)
dotnet build Roofix.slnx -c Release -nologo -v q
dotnet test tests/Roofix.Core.Tests -c Release -nologo -v q
mkdir -p dist
cd installer
makensis -V2 -DVERSION="$VERSION" \
  -DBIN="../src/Roofix.Revit/bin/Release/net10.0-windows" \
  -DOUTDIR="../dist" Roofix.nsi
echo "Instalador: dist/Roofix-$VERSION-Setup.exe"
