; Whisparr Windows installer (NSIS)
;
; Mirrors whisparr.iss (Inno Setup) so an installer can also be built on Linux/macOS:
;   makensis -DVERSION=2.3.0.2 -DRUNTIME=win-x64 -DSOURCE=<path to packaged Whisparr folder> -DOUTFILE=<exe> whisparr.nsi
;
; Install layout matches the Inno installer: %ProgramData%\Whisparr\bin, data stays in %ProgramData%\Whisparr.

Unicode true
SetCompressor /SOLID lzma
RequestExecutionLevel admin
ManifestDPIAware true

!ifndef VERSION
  !define VERSION "2.0.0.0"
!endif
!ifndef RUNTIME
  !define RUNTIME "win-x64"
!endif
!ifndef SOURCE
  !define SOURCE "..\..\..\_output\${RUNTIME}\net10.0\Whisparr"
!endif
!ifndef OUTFILE
  !define OUTFILE "..\..\..\_artifacts\Whisparr.${VERSION}.${RUNTIME}-installer.exe"
!endif
!ifndef ICON
  !define ICON "..\..\..\src\NzbDrone.Host\Whisparr.ico"
!endif

!define APPNAME "Whisparr"
!define PUBLISHER "Team Whisparr"
!define APPURL "https://whisparr.com/"
!define UNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\{56C1065D-3523-4025-B76D-6F73F67F7F69}_is1"

Name "${APPNAME}"
OutFile "${OUTFILE}"
InstallDir "$COMMONPROGRAMDATA\Whisparr"
BrandingText "${APPNAME} ${VERSION}"
ShowInstDetails show

VIProductVersion "${VERSION}"
VIAddVersionKey "ProductName" "${APPNAME}"
VIAddVersionKey "CompanyName" "${PUBLISHER}"
VIAddVersionKey "FileDescription" "${APPNAME} installer"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "GNU GPL v3"

!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "nsDialogs.nsh"
!include "x64.nsh"

!define MUI_ICON "${ICON}"
!define MUI_UNICON "${ICON}"
!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "$(OpenWhisparr)"
!define MUI_FINISHPAGE_RUN_FUNCTION LaunchWhisparr

Var StartMode          ; 0 = Windows service, 1 = startup shortcut, 2 = none
Var DesktopIcon
Var RadioService
Var RadioStartup
Var RadioNone
Var CheckDesktop

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_LICENSE "${SOURCE}\LICENSE"
Page custom OptionsPage OptionsPageLeave
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "Dutch"

LangString OptionsTitle ${LANG_ENGLISH} "Start options"
LangString OptionsTitle ${LANG_DUTCH} "Opstartopties"
LangString OptionsSubtitle ${LANG_ENGLISH} "Choose how Whisparr should start."
LangString OptionsSubtitle ${LANG_DUTCH} "Kies hoe Whisparr moet starten."
LangString StartService ${LANG_ENGLISH} "Install Windows Service (starts with the computer as LocalService; change the user to reach network shares)"
LangString StartService ${LANG_DUTCH} "Windows-service installeren (start met de computer als LocalService; wijzig de gebruiker voor netwerkshares)"
LangString StartShortcut ${LANG_ENGLISH} "Create shortcut in Startup folder (starts when you log into Windows)"
LangString StartShortcut ${LANG_DUTCH} "Snelkoppeling in de map Opstarten (start wanneer je inlogt op Windows)"
LangString StartNone ${LANG_ENGLISH} "Do not start automatically"
LangString StartNone ${LANG_DUTCH} "Niet automatisch starten"
LangString DesktopIconText ${LANG_ENGLISH} "Create a desktop icon"
LangString DesktopIconText ${LANG_DUTCH} "Snelkoppeling op het bureaublad maken"
LangString OpenWhisparr ${LANG_ENGLISH} "Open Whisparr"
LangString OpenWhisparr ${LANG_DUTCH} "Whisparr openen"
LangString RemovingService ${LANG_ENGLISH} "Removing previous Windows Service..."
LangString RemovingService ${LANG_DUTCH} "Vorige Windows-service verwijderen..."
LangString InstallingService ${LANG_ENGLISH} "Installing Windows Service..."
LangString InstallingService ${LANG_DUTCH} "Windows-service installeren..."
LangString EnablingRemote ${LANG_ENGLISH} "Enabling access from other devices..."
LangString EnablingRemote ${LANG_DUTCH} "Toegang vanaf andere apparaten inschakelen..."
LangString Requires64 ${LANG_ENGLISH} "This installer is for 64-bit Windows."
LangString Requires64 ${LANG_DUTCH} "Deze installer is voor 64-bit Windows."

Function .onInit
  !if "${RUNTIME}" == "win-x64"
    ${IfNot} ${RunningX64}
      MessageBox MB_ICONSTOP "$(Requires64)"
      Abort
    ${EndIf}
  !endif
  SetShellVarContext all
  StrCpy $StartMode 0
  StrCpy $DesktopIcon ${BST_CHECKED}
  !insertmacro MUI_LANGDLL_DISPLAY
FunctionEnd

Function OptionsPage
  !insertmacro MUI_HEADER_TEXT "$(OptionsTitle)" "$(OptionsSubtitle)"
  nsDialogs::Create 1018
  Pop $0

  ${NSD_CreateRadioButton} 0 0 100% 24u "$(StartService)"
  Pop $RadioService
  ${NSD_AddStyle} $RadioService ${WS_GROUP}
  ${NSD_CreateRadioButton} 0 28u 100% 12u "$(StartShortcut)"
  Pop $RadioStartup
  ${NSD_CreateRadioButton} 0 44u 100% 12u "$(StartNone)"
  Pop $RadioNone
  ${NSD_CreateCheckBox} 0 70u 100% 12u "$(DesktopIconText)"
  Pop $CheckDesktop
  ${NSD_AddStyle} $CheckDesktop ${WS_GROUP}

  ${If} $StartMode == 1
    ${NSD_Check} $RadioStartup
  ${ElseIf} $StartMode == 2
    ${NSD_Check} $RadioNone
  ${Else}
    ${NSD_Check} $RadioService
  ${EndIf}
  ${NSD_SetState} $CheckDesktop $DesktopIcon

  nsDialogs::Show
FunctionEnd

Function OptionsPageLeave
  ${NSD_GetState} $RadioStartup $0
  ${NSD_GetState} $RadioNone $1
  ${If} $0 == ${BST_CHECKED}
    StrCpy $StartMode 1
  ${ElseIf} $1 == ${BST_CHECKED}
    StrCpy $StartMode 2
  ${Else}
    StrCpy $StartMode 0
  ${EndIf}
  ${NSD_GetState} $CheckDesktop $DesktopIcon
FunctionEnd

Function LaunchWhisparr
  ; With the service the tray app only opens the web UI, otherwise it starts Whisparr.
  Exec '"$INSTDIR\bin\Whisparr.exe"'
FunctionEnd

Section "Whisparr" SecMain
  SectionIn RO
  SetShellVarContext all

  ; Stop and remove a previous service so its files can be replaced.
  ${If} ${FileExists} "$INSTDIR\bin\Whisparr.Console.exe"
    DetailPrint "$(RemovingService)"
    nsExec::ExecToLog '"$INSTDIR\bin\Whisparr.Console.exe" /u /exitimmediately'
    Pop $0
  ${EndIf}

  ; Same as Inno's [InstallDelete]: the bin folder is replaced, data in $INSTDIR is kept.
  RMDir /r "$INSTDIR\bin"

  CreateDirectory "$INSTDIR"
  ; Users may modify the data folder (Inno: Permissions: users-modify)
  nsExec::ExecToLog 'icacls "$INSTDIR" /grant *S-1-5-32-545:(OI)(CI)M /T /Q'
  Pop $0

  SetOutPath "$INSTDIR\bin"
  File /r /x "Whisparr.Update" "${SOURCE}\*.*"

  WriteUninstaller "$INSTDIR\bin\uninstall.exe"

  ; Shortcuts
  CreateShortCut "$SMPROGRAMS\Whisparr.lnk" "$INSTDIR\bin\Whisparr.exe" "/icon" "$INSTDIR\bin\Whisparr.exe" 0
  ${If} $DesktopIcon == ${BST_CHECKED}
    CreateShortCut "$DESKTOP\Whisparr.lnk" "$INSTDIR\bin\Whisparr.exe" "/icon" "$INSTDIR\bin\Whisparr.exe" 0
  ${EndIf}

  ${If} $StartMode == 0
    DetailPrint "$(InstallingService)"
    nsExec::ExecToLog '"$INSTDIR\bin\Whisparr.Console.exe" /i /exitimmediately'
    Pop $0
  ${Else}
    DetailPrint "$(EnablingRemote)"
    nsExec::ExecToLog '"$INSTDIR\bin\Whisparr.Console.exe" /registerurl /exitimmediately'
    Pop $0
    ${If} $StartMode == 1
      SetShellVarContext current
      CreateShortCut "$SMSTARTUP\Whisparr.lnk" "$INSTDIR\bin\Whisparr.exe" "" "$INSTDIR\bin\Whisparr.exe" 0
      SetShellVarContext all
    ${EndIf}
  ${EndIf}

  ; Add/Remove Programs (same key as the Inno installer, so either one sees the other)
  WriteRegStr HKLM "${UNINSTKEY}" "DisplayName" "${APPNAME}"
  WriteRegStr HKLM "${UNINSTKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKLM "${UNINSTKEY}" "Publisher" "${PUBLISHER}"
  WriteRegStr HKLM "${UNINSTKEY}" "URLInfoAbout" "${APPURL}"
  WriteRegStr HKLM "${UNINSTKEY}" "DisplayIcon" "$INSTDIR\bin\Whisparr.exe"
  WriteRegStr HKLM "${UNINSTKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${UNINSTKEY}" "UninstallString" '"$INSTDIR\bin\uninstall.exe"'
  WriteRegStr HKLM "${UNINSTKEY}" "QuietUninstallString" '"$INSTDIR\bin\uninstall.exe" /S'
  WriteRegDWORD HKLM "${UNINSTKEY}" "NoModify" 1
  WriteRegDWORD HKLM "${UNINSTKEY}" "NoRepair" 1
SectionEnd

Function un.onInit
  SetShellVarContext all
  !insertmacro MUI_UNGETLANGUAGE
FunctionEnd

Section "Uninstall"
  SetShellVarContext all

  nsExec::ExecToLog '"$INSTDIR\Whisparr.Console.exe" /u'
  Pop $0

  Delete "$SMPROGRAMS\Whisparr.lnk"
  Delete "$DESKTOP\Whisparr.lnk"
  SetShellVarContext current
  Delete "$SMSTARTUP\Whisparr.lnk"
  SetShellVarContext all

  ; Only the program files; the database, config and backups in the parent folder are kept.
  SetOutPath "$TEMP"
  RMDir /r "$INSTDIR"

  DeleteRegKey HKLM "${UNINSTKEY}"
SectionEnd
