; Instalador do Roofix para Revit 2027
; Compilar com: installer/build.sh  (gera dist/Roofix-<versão>-Setup.exe)

Unicode true
!include "MUI2.nsh"
!include "LogicLib.nsh"

!ifndef VERSION
  !define VERSION "1.0.0"
!endif
!ifndef BIN
  !define BIN "..\src\Roofix.Revit\bin\Release\net10.0-windows"
!endif
!ifndef OUTDIR
  !define OUTDIR "..\dist"
!endif

!define PRODUCT "Roofix"
!define REVIT "2027"
!define UNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\Roofix-Revit${REVIT}"

Name "${PRODUCT} ${VERSION} para Revit ${REVIT}"
OutFile "${OUTDIR}\Roofix-${VERSION}-Setup.exe"
RequestExecutionLevel admin
SetCompressor /SOLID lzma
ShowInstDetails show
ShowUninstDetails show
BrandingText "Roofix ${VERSION}"

VIProductVersion "${VERSION}.0"
VIAddVersionKey /LANG=1046 "ProductName" "Roofix"
VIAddVersionKey /LANG=1046 "FileDescription" "Instalador do Roofix para Revit ${REVIT}"
VIAddVersionKey /LANG=1046 "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=1046 "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=1046 "LegalCopyright" "Roofix"

!define MUI_ICON "roofix.ico"
!define MUI_UNICON "roofix.ico"
!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TITLE "Instalação do Roofix ${VERSION}"
!define MUI_WELCOMEPAGE_TEXT "O Roofix gera coberturas completas no Revit ${REVIT}: estrutura de madeira, aço e LSF, telhamento, calhas e rufos, lajes, platibandas, aberturas, segurança (NR-35), equipamentos, fotovoltaico, SPDA, telhados verdes, quantitativos e validação.$\r$\n$\r$\nFeche o Revit antes de continuar."
!define MUI_FINISHPAGE_TITLE "Roofix instalado"
!define MUI_FINISHPAGE_TEXT "Abra o Revit ${REVIT}: a guia Roofix aparece na fita.$\r$\n$\r$\nNa primeira abertura, o Revit pode perguntar se deve carregar o suplemento: escolha 'Sempre carregar'."

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "PortugueseBR"

Var ADDINS

Function .onInit
  SetShellVarContext all
  StrCpy $ADDINS "$APPDATA\Autodesk\Revit\Addins\${REVIT}"
  ${IfNot} ${FileExists} "$APPDATA\Autodesk\Revit\Addins\${REVIT}\*.*"
    MessageBox MB_YESNO|MB_ICONQUESTION "A pasta de suplementos do Revit ${REVIT} não foi encontrada.$\r$\n($ADDINS)$\r$\n$\r$\nO Revit ${REVIT} está instalado? Deseja instalar mesmo assim?" IDYES +2
    Abort
  ${EndIf}
FunctionEnd

Section "Roofix" SecMain
  SetShellVarContext all
  CreateDirectory "$ADDINS"
  SetOutPath "$ADDINS"
  ; remove versão anterior (arquivos do suplemento; dados do usuário ficam)
  Delete "$ADDINS\Roofix\*.dll"
  Delete "$ADDINS\Roofix\*.pdb"
  File "..\deploy\Roofix.addin"
  SetOutPath "$ADDINS\Roofix"
  File "${BIN}\Roofix.dll"
  File "${BIN}\Roofix.Core.dll"
  File /nonfatal "${BIN}\Roofix.pdb"
  File /nonfatal "${BIN}\Roofix.Core.pdb"
  File "roofix.ico"
  WriteUninstaller "$ADDINS\Roofix\Desinstalar Roofix.exe"

  WriteRegStr HKLM "${UNINSTKEY}" "DisplayName" "Roofix ${VERSION} para Revit ${REVIT}"
  WriteRegStr HKLM "${UNINSTKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKLM "${UNINSTKEY}" "Publisher" "Roofix"
  WriteRegStr HKLM "${UNINSTKEY}" "DisplayIcon" "$ADDINS\Roofix\roofix.ico"
  WriteRegStr HKLM "${UNINSTKEY}" "InstallLocation" "$ADDINS\Roofix"
  WriteRegStr HKLM "${UNINSTKEY}" "UninstallString" '"$ADDINS\Roofix\Desinstalar Roofix.exe"'
  WriteRegDWORD HKLM "${UNINSTKEY}" "NoModify" 1
  WriteRegDWORD HKLM "${UNINSTKEY}" "NoRepair" 1
SectionEnd

Function un.onInit
  SetShellVarContext all
  StrCpy $ADDINS "$APPDATA\Autodesk\Revit\Addins\${REVIT}"
FunctionEnd

Section "Uninstall"
  SetShellVarContext all
  Delete "$ADDINS\Roofix.addin"
  Delete "$ADDINS\Roofix\Roofix.dll"
  Delete "$ADDINS\Roofix\Roofix.Core.dll"
  Delete "$ADDINS\Roofix\Roofix.pdb"
  Delete "$ADDINS\Roofix\Roofix.Core.pdb"
  Delete "$ADDINS\Roofix\roofix.ico"
  Delete "$ADDINS\Roofix\Desinstalar Roofix.exe"
  RMDir "$ADDINS\Roofix"
  DeleteRegKey HKLM "${UNINSTKEY}"
  ; catálogo, modelos salvos e registro do usuário ficam em %AppData%\Roofix
SectionEnd
