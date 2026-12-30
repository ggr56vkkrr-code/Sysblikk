; Installer. Bygges av installer/bygg.sh, som henter navn og versjon fra prosjektfilen.
; Installerer bare for brukeren som kjører den, og trenger derfor ikke administrator.
Unicode true
ManifestDPIAware true
SetCompressor /SOLID lzma

; NAME vises for brukeren. APP er filnavnet uten .exe. SETTINGS er mappen i %APPDATA% (se Settings.cs).
!macro Require def
  !ifndef ${def}
    !error "Mangler -D${def}. Kjør installer/bygg.sh."
  !endif
!macroend
!insertmacro Require NAME
!insertmacro Require APP
!insertmacro Require SETTINGS
!insertmacro Require VERSION
!insertmacro Require EXE
!insertmacro Require ICON
!insertmacro Require OUTFILE

!include MUI2.nsh
!include x64.nsh
!include FileFunc.nsh
!include LogicLib.nsh

!define UNINST "Software\Microsoft\Windows\CurrentVersion\Uninstall\Puls-hardwaremonitor" ; fast id: skal ikke endres selv om navnet endres

Name "${NAME}"
OutFile "${OUTFILE}"
RequestExecutionLevel user
InstallDir "$LOCALAPPDATA\Programs\${APP}"
InstallDirRegKey HKCU "${UNINST}" "InstallLocation"
BrandingText "${NAME} ${VERSION}"

VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "${NAME}"
VIAddVersionKey "FileDescription" "Installer for ${NAME}"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" ""

!define MUI_ICON "${ICON}"
!define MUI_UNICON "${ICON}"
!define MUI_ABORTWARNING
!define MUI_COMPONENTSPAGE_NODESC
!define MUI_FINISHPAGE_RUN "$INSTDIR\${APP}.exe"

!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_COMPONENTS
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "Norwegian"

; Windows låser exe-filen mens programmet kjører. Vi ber brukeren lukke det, i stedet for å drepe det:
; programmet lagrer innstillingene når vinduet lukkes.
!macro WaitUntilClosed un
Function ${un}WaitUntilClosed
  retry:
    IfFileExists "$INSTDIR\${APP}.exe" 0 free
    ClearErrors
    FileOpen $0 "$INSTDIR\${APP}.exe" a
    IfErrors locked
    FileClose $0
    Goto free
  locked:
    MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "${NAME} kjører. Lukk programmet, og velg Prøv igjen." /SD IDCANCEL IDRETRY retry
    SetErrorLevel 2
    Quit
  free:
FunctionEnd
!macroend
!insertmacro WaitUntilClosed ""
!insertmacro WaitUntilClosed "un."

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_OK|MB_ICONSTOP "${NAME} krever 64-biters Windows." /SD IDOK
    SetErrorLevel 3
    Quit
  ${EndIf}
FunctionEnd

Section "${NAME}" SecMain
  SectionIn RO
  Call WaitUntilClosed
  SetOutPath "$INSTDIR"
  File "/oname=${APP}.exe" "${EXE}"
  WriteUninstaller "$INSTDIR\Avinstaller.exe"
  CreateShortcut "$SMPROGRAMS\${NAME}.lnk" "$INSTDIR\${APP}.exe"

  WriteRegStr HKCU "${UNINST}" "DisplayName" "${NAME}"
  WriteRegStr HKCU "${UNINST}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINST}" "DisplayIcon" "$INSTDIR\${APP}.exe"
  WriteRegStr HKCU "${UNINST}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINST}" "UninstallString" '"$INSTDIR\Avinstaller.exe"'
  WriteRegStr HKCU "${UNINST}" "QuietUninstallString" '"$INSTDIR\Avinstaller.exe" /S'
  WriteRegDWORD HKCU "${UNINST}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINST}" "NoRepair" 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  IntFmt $0 "0x%08X" $0
  WriteRegDWORD HKCU "${UNINST}" "EstimatedSize" "$0"
SectionEnd

Section "Snarvei på skrivebordet" SecDesktop
  CreateShortcut "$DESKTOP\${NAME}.lnk" "$INSTDIR\${APP}.exe"
SectionEnd

Section "un.${NAME}" UnMain
  SectionIn RO
  Call un.WaitUntilClosed
  Delete "$INSTDIR\${APP}.exe"
  Delete "$INSTDIR\Avinstaller.exe"
  RMDir "$INSTDIR" ; bare hvis mappen er tom, så egne filer aldri slettes
  Delete "$SMPROGRAMS\${NAME}.lnk"
  Delete "$DESKTOP\${NAME}.lnk"
  DeleteRegKey HKCU "${UNINST}"
SectionEnd

Section /o "un.Slett også innstillingene mine" UnSettings
  Delete "$APPDATA\${SETTINGS}\settings.json"
  Delete "$APPDATA\${SETTINGS}\settings.json.tmp"
  RMDir "$APPDATA\${SETTINGS}"
SectionEnd
