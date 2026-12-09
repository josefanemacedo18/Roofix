#!/usr/bin/env bash
# Compila o Roofix para Revit 2025, 2026 e 2027, roda os testes e gera dist/Roofix-<versão>-Setup.exe
set -euo pipefail
cd "$(dirname "$0")/.."
VERSION=$(grep -oP '(?<=<Version>)[^<]+' src/Roofix.Revit/Roofix.Revit.csproj)
for v in 2025 2026 2027; do
  dotnet build src/Roofix.Revit -c Release -p:RevitVersion=$v -nologo -v q
done
dotnet test tests/Roofix.Core.Tests -c Release -nologo -v q
mkdir -p dist release
cd installer
makensis -V2 -DVERSION="$VERSION" -DBIN="../src/Roofix.Revit/bin/Release" -DOUTDIR="../dist" Roofix.nsi
cd ../dist
rm -f ../release/*.zip
zip -q -9 "../release/Roofix-$VERSION-Instalador.zip" "Roofix-$VERSION-Setup.exe"
echo "Instalador: dist/Roofix-$VERSION-Setup.exe e release/Roofix-$VERSION-Instalador.zip"
