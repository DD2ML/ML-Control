; ML-Control – Installationsprogramm (NSIS, Modern UI 2)
; Bauen: makensis -DVERSION=0.2.1 installer/ML-Control.nsi

Unicode true
!include "MUI2.nsh"
!include "LogicLib.nsh"

!ifndef VERSION
  !define VERSION "0.4.1"
!endif
!define APPNAME "ML-Control"
!define COMPANY "DD2ML"
!define UNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\ML-Control"

Name "${APPNAME} ${VERSION}"
OutFile "..\dist\ML-Control_Setup_${VERSION}.exe"
InstallDir "$PROGRAMFILES\ML-Control"
InstallDirRegKey HKLM "Software\ML-Control" "InstallDir"
RequestExecutionLevel admin
SetCompressor /SOLID lzma
BrandingText "${APPNAME} ${VERSION}"

VIProductVersion "${VERSION}.0"
VIAddVersionKey /LANG=1033 "ProductName" "${APPNAME}"
VIAddVersionKey /LANG=1033 "FileDescription" "${APPNAME} Setup"
VIAddVersionKey /LANG=1033 "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=1033 "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=1033 "CompanyName" "${COMPANY}"
VIAddVersionKey /LANG=1033 "LegalCopyright" "${COMPANY}"

!define MUI_ICON "..\res\app.ico"
!define MUI_UNICON "..\res\app.ico"
!define MUI_ABORTWARNING
!define MUI_LANGDLL_ALLLANGUAGES
!define MUI_FINISHPAGE_RUN "$INSTDIR\ML-Control.exe"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

; Englisch zuerst = Standard
!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "German"

LangString SecApp ${LANG_ENGLISH} "ML-Control (required)"
LangString SecApp ${LANG_GERMAN} "ML-Control (erforderlich)"
LangString SecDesk ${LANG_ENGLISH} "Desktop shortcut"
LangString SecDesk ${LANG_GERMAN} "Verknüpfung auf dem Desktop"
LangString SecFw ${LANG_ENGLISH} "Windows firewall rule (private networks)"
LangString SecFw ${LANG_GERMAN} "Windows-Firewall-Freigabe (private Netzwerke)"
LangString DescApp ${LANG_ENGLISH} "Program files, Start menu entry and uninstaller."
LangString DescApp ${LANG_GERMAN} "Programmdateien, Startmenü-Eintrag und Deinstallation."
LangString DescDesk ${LANG_ENGLISH} "Creates a shortcut on the desktop."
LangString DescDesk ${LANG_GERMAN} "Legt eine Verknüpfung auf dem Desktop an."
LangString DescFw ${LANG_ENGLISH} "Allows incoming connections for Flex emulation, GhostLink and web server on private networks only."
LangString DescFw ${LANG_GERMAN} "Erlaubt eingehende Verbindungen für Flex-Emulation, GhostLink und Webserver – nur in privaten Netzwerken."
LangString NoNet ${LANG_ENGLISH} "ML-Control needs the .NET Framework 4.5 or newer (included in Windows 10/11).$\r$\n$\r$\nIt was not found on this computer. Continue anyway?"
LangString NoNet ${LANG_GERMAN} "ML-Control benötigt das .NET Framework 4.5 oder neuer (in Windows 10/11 enthalten).$\r$\n$\r$\nEs wurde auf diesem Computer nicht gefunden. Trotzdem fortfahren?"
LangString Running ${LANG_ENGLISH} "ML-Control is running. Please close it and click Retry."
LangString Running ${LANG_GERMAN} "ML-Control läuft noch. Bitte beenden und dann „Wiederholen“ klicken."
LangString UninstLink ${LANG_ENGLISH} "Uninstall ML-Control"
LangString UninstLink ${LANG_GERMAN} "ML-Control deinstallieren"
LangString ReadmeLink ${LANG_ENGLISH} "Read me"
LangString ReadmeLink ${LANG_GERMAN} "Liesmich"

Function .onInit
  !insertmacro MUI_LANGDLL_DISPLAY
  ; .NET Framework 4.5+ (Release >= 378389)
  ReadRegDWORD $0 HKLM "SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" "Release"
  ${If} $0 < 378389
    MessageBox MB_YESNO|MB_ICONEXCLAMATION "$(NoNet)" IDYES +2
    Abort
  ${EndIf}
FunctionEnd

Function un.onInit
  !insertmacro MUI_UNGETLANGUAGE
FunctionEnd

!macro CheckRunning
  retry:
  nsExec::ExecToStack 'cmd /c tasklist /FI "IMAGENAME eq ML-Control.exe" /NH | find /I "ML-Control.exe"'
  Pop $0
  Pop $1
  ${If} $0 == 0
    MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "$(Running)" IDRETRY retry
    Abort
  ${EndIf}
!macroend

Section "!$(SecApp)" SEC_APP
  SectionIn RO
  !insertmacro CheckRunning
  SetOutPath "$INSTDIR"
  File "..\bin\ML-Control.exe"
  File "..\README.md"
  File "..\README.de.md"
  File "..\res\DSEG-LICENSE.txt"
  File "/oname=LICENSE.txt" "..\LICENSE"
  File "..\THIRD-PARTY-NOTICES.md"
  SetOutPath "$INSTDIR\licenses"
  File "..\licenses\LICENSE-opus-decoder.txt"
  File "/oname=LICENSE-Concentus.txt" "..\lib\Concentus\LICENSE.txt"
  SetOutPath "$INSTDIR"

  WriteRegStr HKLM "Software\ML-Control" "InstallDir" "$INSTDIR"
  WriteUninstaller "$INSTDIR\Uninstall.exe"

  CreateDirectory "$SMPROGRAMS\ML-Control"
  CreateShortcut "$SMPROGRAMS\ML-Control\ML-Control.lnk" "$INSTDIR\ML-Control.exe"
  ${If} $LANGUAGE == ${LANG_GERMAN}
    CreateShortcut "$SMPROGRAMS\ML-Control\$(ReadmeLink).lnk" "$INSTDIR\README.de.md"
  ${Else}
    CreateShortcut "$SMPROGRAMS\ML-Control\$(ReadmeLink).lnk" "$INSTDIR\README.md"
  ${EndIf}
  CreateShortcut "$SMPROGRAMS\ML-Control\$(UninstLink).lnk" "$INSTDIR\Uninstall.exe"

  ; Eintrag unter „Apps“
  WriteRegStr HKLM "${UNINSTKEY}" "DisplayName" "${APPNAME}"
  WriteRegStr HKLM "${UNINSTKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKLM "${UNINSTKEY}" "Publisher" "${COMPANY}"
  WriteRegStr HKLM "${UNINSTKEY}" "DisplayIcon" "$INSTDIR\ML-Control.exe"
  WriteRegStr HKLM "${UNINSTKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${UNINSTKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKLM "${UNINSTKEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKLM "${UNINSTKEY}" "NoModify" 1
  WriteRegDWORD HKLM "${UNINSTKEY}" "NoRepair" 1
  WriteRegDWORD HKLM "${UNINSTKEY}" "EstimatedSize" 1200
SectionEnd

Section "$(SecDesk)" SEC_DESK
  CreateShortcut "$DESKTOP\ML-Control.lnk" "$INSTDIR\ML-Control.exe"
SectionEnd

Section "$(SecFw)" SEC_FW
  ; vorhandene Regel ersetzen, dann Programm für private Netzwerke freigeben (TCP und UDP)
  nsExec::Exec 'netsh advfirewall firewall delete rule name="ML-Control"'
  nsExec::Exec 'netsh advfirewall firewall add rule name="ML-Control" dir=in action=allow program="$INSTDIR\ML-Control.exe" enable=yes profile=private'
SectionEnd

!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${SEC_APP} "$(DescApp)"
  !insertmacro MUI_DESCRIPTION_TEXT ${SEC_DESK} "$(DescDesk)"
  !insertmacro MUI_DESCRIPTION_TEXT ${SEC_FW} "$(DescFw)"
!insertmacro MUI_FUNCTION_DESCRIPTION_END

Section "Uninstall"
  !insertmacro CheckRunning
  nsExec::Exec 'netsh advfirewall firewall delete rule name="ML-Control"'
  Delete "$DESKTOP\ML-Control.lnk"
  RMDir /r "$SMPROGRAMS\ML-Control"
  Delete "$INSTDIR\ML-Control.exe"
  Delete "$INSTDIR\README.md"
  Delete "$INSTDIR\README.de.md"
  Delete "$INSTDIR\DSEG-LICENSE.txt"
  Delete "$INSTDIR\LICENSE.txt"
  Delete "$INSTDIR\THIRD-PARTY-NOTICES.md"
  Delete "$INSTDIR\licenses\LICENSE-opus-decoder.txt"
  Delete "$INSTDIR\licenses\LICENSE-Concentus.txt"
  RMDir "$INSTDIR\licenses"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  DeleteRegKey HKLM "${UNINSTKEY}"
  DeleteRegKey HKLM "Software\ML-Control"
  ; Einstellungen in %AppData%\ML-Control bleiben erhalten
SectionEnd
