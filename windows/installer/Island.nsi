; Island-Setup.exe: installs Island for the current user, without administrator rights.
; Built by ../build.sh, which passes VERSION and SIZE_KB. /S installs or uninstalls without questions.
Unicode true
!include MUI2.nsh
!include x64.nsh
!include WinVer.nsh
!include LogicLib.nsh
!include Sections.nsh

!define UNINSTALL "Software\Microsoft\Windows\CurrentVersion\Uninstall\Island"
!define RUN "Software\Microsoft\Windows\CurrentVersion\Run"

Name "Island"
OutFile "..\dist\Island-Setup.exe"
InstallDir "$LOCALAPPDATA\Programs\Island"
RequestExecutionLevel user
SetCompress off                 ; Island.exe is compressed already
ShowInstDetails nevershow
ShowUninstDetails nevershow
BrandingText "Island ${VERSION}"
VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "Island"
VIAddVersionKey "FileDescription" "Island Setup"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "GPL"

!define MUI_ICON "..\src\Island\app.ico"
!define MUI_UNICON "..\src\Island\app.ico"
!define MUI_WELCOMEPAGE_TEXT "This installs Island ${VERSION} for you on this PC. An older version is replaced; your settings stay."
!define MUI_COMPONENTSPAGE_NODESC
!define MUI_FINISHPAGE_RUN "$INSTDIR\Island.exe"
!define MUI_FINISHPAGE_RUN_TEXT "Open Island"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

; Ends a running Island, also one that was started from another folder.
!macro CloseApp un
Function ${un}CloseApp
  System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Local\Island-running") p .r0'
  ${If} $0 P<> 0
    System::Call 'kernel32::CloseHandle(p r0)'
    MessageBox MB_OKCANCEL|MB_ICONINFORMATION "Island is running and will be closed now." /SD IDOK IDOK +2
    Abort
    nsExec::Exec '"$SYSDIR\taskkill.exe" /F /IM Island.exe'
    Pop $0
    Sleep 1500
  ${EndIf}
FunctionEnd
!macroend
!insertmacro CloseApp ""
!insertmacro CloseApp "un."

Section "Island" Main
  SectionIn RO
  Call CloseApp
  SetOutPath "$INSTDIR"
  File "..\dist\Island.exe"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateShortcut "$SMPROGRAMS\Island.lnk" "$INSTDIR\Island.exe"
  WriteRegStr HKCU "${UNINSTALL}" "DisplayName" "Island"
  WriteRegStr HKCU "${UNINSTALL}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINSTALL}" "DisplayIcon" "$INSTDIR\Island.exe"
  WriteRegStr HKCU "${UNINSTALL}" "Publisher" "Island"
  WriteRegStr HKCU "${UNINSTALL}" "URLInfoAbout" "https://github.com/Htnameh50959/CustomIsland-for-laptop"
  WriteRegStr HKCU "${UNINSTALL}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTALL}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${UNINSTALL}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKCU "${UNINSTALL}" "EstimatedSize" ${SIZE_KB}
  WriteRegDWORD HKCU "${UNINSTALL}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTALL}" "NoRepair" 1
SectionEnd

Section /o "Shortcut on the desktop" Desktop
SectionEnd
Section "Start with Windows" Startup
SectionEnd

Section "-options"
  ${If} ${SectionIsSelected} ${Desktop}
    CreateShortcut "$DESKTOP\Island.lnk" "$INSTDIR\Island.exe"
  ${Else}
    Delete "$DESKTOP\Island.lnk"
  ${EndIf}
  ${If} ${SectionIsSelected} ${Startup}
    WriteRegStr HKCU "${RUN}" "Island" '"$INSTDIR\Island.exe" --tray'      ; as the app's own switch writes it
  ${Else}
    DeleteRegValue HKCU "${RUN}" "Island"
  ${EndIf}
SectionEnd

Function .onInit
  ${IfNot} ${RunningX64}
  ${OrIfNot} ${AtLeastBuild} 19041
    MessageBox MB_OK|MB_ICONSTOP "Island needs 64-bit Windows 11, or Windows 10 version 2004 or newer." /SD IDOK
    Abort
  ${EndIf}
  ; an update keeps what was chosen before
  ReadRegStr $0 HKCU "${UNINSTALL}" "InstallLocation"
  ${If} $0 != ""
    ReadRegStr $0 HKCU "${RUN}" "Island"
    ${If} $0 == ""
      !insertmacro UnselectSection ${Startup}
    ${EndIf}
    ${If} ${FileExists} "$DESKTOP\Island.lnk"
      !insertmacro SelectSection ${Desktop}
    ${EndIf}
  ${EndIf}
FunctionEnd

Section "Uninstall"
  Call un.CloseApp
  Delete "$INSTDIR\Island.exe"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  Delete "$SMPROGRAMS\Island.lnk"
  Delete "$DESKTOP\Island.lnk"
  DeleteRegValue HKCU "${RUN}" "Island"
  DeleteRegKey HKCU "${UNINSTALL}"
  MessageBox MB_YESNO|MB_ICONQUESTION|MB_DEFBUTTON2 "Also delete Island's settings?" /SD IDNO IDNO keep
    RMDir /r "$LOCALAPPDATA\Island"
  keep:
SectionEnd
