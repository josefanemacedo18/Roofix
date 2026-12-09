; Instalador do Roofix para Revit 2025, 2026 e 2027
; Compilar com: installer/build.sh  (gera dist/Roofix-<versão>-Setup.exe)

Unicode true
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "Sections.nsh"

!ifndef VERSION
  !define VERSION "1.0.1"
!endif
!ifndef BIN
  !define BIN "..\src\Roofix.Revit\bin\Release"
!endif
!ifndef OUTDIR
  !define OUTDIR "..\dist"
!endif

!define UNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\Roofix"

Name "Roofix ${VERSION}"
OutFile "${OUTDIR}\Roofix-${VERSION}-Setup.exe"
RequestExecutionLevel admin
SetCompressor /SOLID lzma
ShowInstDetails show
ShowUninstDetails show
BrandingText "Roofix ${VERSION}"

VIProductVersion "${VERSION}.0"
VIAddVersionKey /LANG=1046 "ProductName" "Roofix"
VIAddVersionKey /LANG=1046 "FileDescription" "Instalador do Roofix para Revit"
VIAddVersionKey /LANG=1046 "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=1046 "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=1046 "LegalCopyright" "Roofix"

!define MUI_ICON "roofix.ico"
!define MUI_UNICON "roofix.ico"
!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TITLE "Instalação do Roofix ${VERSION}"
!define MUI_WELCOMEPAGE_TEXT "O Roofix complementa o telhado nativo do Revit: telhas do catálogo brasileiro em 3D ou textura, cumeeiras, madeiramento e ferragem como famílias (com seção ideal), calhas paramétricas e condutores, corte de detalhamento, lajes, telhado verde, quantitativos e plano de corte.$\r$\n$\r$\nCompatível com Revit 2025, 2026 e 2027.$\r$\n$\r$\nFeche o Revit antes de continuar."
!define MUI_COMPONENTSPAGE_TEXT_TOP "As versões do Revit encontradas neste computador já estão marcadas."
!define MUI_FINISHPAGE_TITLE "Roofix instalado"
!define MUI_FINISHPAGE_TEXT "Instalado em %AppData%\Autodesk\Revit\Addins.$\r$\n$\r$\nAbra o Revit: a guia Roofix aparece na fita.$\r$\n$\r$\nNa primeira abertura, o Revit pergunta se deve carregar o suplemento (não assinado): escolha 'Sempre carregar'."

!insertmacro MUI_PAGE_WELCOME
!define MUI_PAGE_CUSTOMFUNCTION_LEAVE ComponentsLeave
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "PortugueseBR"

!macro InstallFor YEAR
  ; remove cópias antigas (1.0.0/1.0.1) da pasta de todos os usuários: evitam duplicidade e o Revit 2027 não lê essa pasta
  SetShellVarContext all
  Delete "$APPDATA\Autodesk\Revit\Addins\${YEAR}\Roofix.addin"
  Delete "$APPDATA\Autodesk\Revit\Addins\${YEAR}\Roofix\*.*"
  RMDir "$APPDATA\Autodesk\Revit\Addins\${YEAR}\Roofix"
  SetShellVarContext current
  CreateDirectory "$APPDATA\Autodesk\Revit\Addins\${YEAR}"
  Delete "$APPDATA\Autodesk\Revit\Addins\${YEAR}\Roofix\*.dll"
  Delete "$APPDATA\Autodesk\Revit\Addins\${YEAR}\Roofix\*.pdb"
  ; restos da versão 1.0.0
  Delete "$APPDATA\Autodesk\Revit\Addins\${YEAR}\Roofix\Desinstalar Roofix.exe"
  Delete "$APPDATA\Autodesk\Revit\Addins\${YEAR}\Roofix\roofix.ico"
  DeleteRegKey HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\Roofix-Revit${YEAR}"
  SetOutPath "$APPDATA\Autodesk\Revit\Addins\${YEAR}"
  File "..\deploy\Roofix.addin"
  SetOutPath "$APPDATA\Autodesk\Revit\Addins\${YEAR}\Roofix"
  File "${BIN}\${YEAR}\Roofix.dll"
  File "${BIN}\${YEAR}\Roofix.Core.dll"
  File /nonfatal "${BIN}\${YEAR}\Roofix.pdb"
  File /nonfatal "${BIN}\${YEAR}\Roofix.Core.pdb"
  DetailPrint "Instalado para o Revit ${YEAR}: $APPDATA\Autodesk\Revit\Addins\${YEAR}"
!macroend

!macro Detect YEAR SEC
  ${If} ${FileExists} "$PROGRAMFILES64\Autodesk\Revit ${YEAR}\Revit.exe"
  ${OrIf} ${FileExists} "$PROGRAMFILES64\Autodesk\Revit\Addins\${YEAR}\*.*"
  ${OrIf} ${FileExists} "$APPDATA\Autodesk\Revit\Addins\${YEAR}\*.*"
    !insertmacro SelectSection ${SEC}
    IntOp $0 $0 + 1
  ${Else}
    !insertmacro UnselectSection ${SEC}
  ${EndIf}
!macroend

Section "Revit 2025" Sec2025
  !insertmacro InstallFor 2025
SectionEnd
Section "Revit 2026" Sec2026
  !insertmacro InstallFor 2026
SectionEnd
Section "Revit 2027" Sec2027
  !insertmacro InstallFor 2027
SectionEnd

Section "-comum"
  SetShellVarContext current
  CreateDirectory "$APPDATA\Roofix\instalador"
  SetOutPath "$APPDATA\Roofix\instalador"
  File "roofix.ico"
  WriteUninstaller "$APPDATA\Roofix\instalador\Desinstalar Roofix.exe"
  WriteRegStr HKLM "${UNINSTKEY}" "DisplayName" "Roofix ${VERSION} para Revit"
  WriteRegStr HKLM "${UNINSTKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKLM "${UNINSTKEY}" "Publisher" "Roofix"
  WriteRegStr HKLM "${UNINSTKEY}" "DisplayIcon" "$APPDATA\Roofix\instalador\roofix.ico"
  WriteRegStr HKLM "${UNINSTKEY}" "UninstallString" '"$APPDATA\Roofix\instalador\Desinstalar Roofix.exe"'
  WriteRegDWORD HKLM "${UNINSTKEY}" "NoModify" 1
  WriteRegDWORD HKLM "${UNINSTKEY}" "NoRepair" 1
SectionEnd

!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${Sec2025} "Instala o Roofix no Revit 2025."
  !insertmacro MUI_DESCRIPTION_TEXT ${Sec2026} "Instala o Roofix no Revit 2026."
  !insertmacro MUI_DESCRIPTION_TEXT ${Sec2027} "Instala o Roofix no Revit 2027."
!insertmacro MUI_FUNCTION_DESCRIPTION_END

Function .onInit
  SetShellVarContext current
  StrCpy $0 0
  !insertmacro Detect 2025 ${Sec2025}
  !insertmacro Detect 2026 ${Sec2026}
  !insertmacro Detect 2027 ${Sec2027}
  ${If} $0 == 0
    MessageBox MB_OK|MB_ICONEXCLAMATION "Nenhum Revit 2025, 2026 ou 2027 foi encontrado na pasta padrão.$\r$\nNa próxima tela, marque a versão do Revit que você usa."
  ${EndIf}
FunctionEnd

Function ComponentsLeave
  ${IfNot} ${SectionIsSelected} ${Sec2025}
  ${AndIfNot} ${SectionIsSelected} ${Sec2026}
  ${AndIfNot} ${SectionIsSelected} ${Sec2027}
    MessageBox MB_OK|MB_ICONEXCLAMATION "Marque ao menos uma versão do Revit."
    Abort
  ${EndIf}
FunctionEnd

!macro UninstallFor YEAR
  Delete "$APPDATA\Autodesk\Revit\Addins\${YEAR}\Roofix.addin"
  Delete "$APPDATA\Autodesk\Revit\Addins\${YEAR}\Roofix\Roofix.dll"
  Delete "$APPDATA\Autodesk\Revit\Addins\${YEAR}\Roofix\Roofix.Core.dll"
  Delete "$APPDATA\Autodesk\Revit\Addins\${YEAR}\Roofix\Roofix.pdb"
  Delete "$APPDATA\Autodesk\Revit\Addins\${YEAR}\Roofix\Roofix.Core.pdb"
  Delete "$APPDATA\Autodesk\Revit\Addins\${YEAR}\Roofix\roofix.ico"
  Delete "$APPDATA\Autodesk\Revit\Addins\${YEAR}\Roofix\Desinstalar Roofix.exe"
  RMDir "$APPDATA\Autodesk\Revit\Addins\${YEAR}\Roofix"
!macroend

Section "Uninstall"
  SetShellVarContext all
  !insertmacro UninstallFor 2025
  !insertmacro UninstallFor 2026
  !insertmacro UninstallFor 2027
  SetShellVarContext current
  !insertmacro UninstallFor 2025
  !insertmacro UninstallFor 2026
  !insertmacro UninstallFor 2027
  Delete "$APPDATA\Roofix\instalador\roofix.ico"
  Delete "$APPDATA\Roofix\instalador\Desinstalar Roofix.exe"
  RMDir "$APPDATA\Roofix\instalador"
  DeleteRegKey HKLM "${UNINSTKEY}"
  DeleteRegKey HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\Roofix-Revit2027"
  ; catálogo, modelos salvos e registro do usuário ficam em %AppData%\Roofix (perfil do usuário)
SectionEnd
