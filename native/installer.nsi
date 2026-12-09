Unicode true
Name "Baran Download Manager"
OutFile "${OUTPUT}"
InstallDir "$LOCALAPPDATA\Programs\Baran Download Manager Native"
RequestExecutionLevel user
SetCompressor /SOLID lzma
!include "MUI2.nsh"
!include "FileFunc.nsh"
!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TEXT "Baran uses the shared Microsoft WebView2 Runtime and .NET Framework on Windows. It does not bundle Electron or a second Chromium runtime. If WebView2 is missing, install the Evergreen Runtime from Microsoft's official website. Optional media tools are separate downloads."
!define MUI_FINISHPAGE_RUN "$INSTDIR\Baran Download Manager.exe"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_LICENSE "..\LICENSE"
!define MUI_PAGE_CUSTOMFUNCTION_PRE UpdateDirectoryPage
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"
Function UpdateDirectoryPage
  ${GetParameters} $R0
  ClearErrors
  ${GetOptions} $R0 "/BARANUPDATE" $R1
  IfErrors normalDirectory
  Abort
  normalDirectory:
FunctionEnd
Function .onInit
  ReadEnvStr $1 "USERNAME"
  checkRunning:
  System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Local\BaranNative-$1") p.r0'
  StrCmp $0 0 ready
  System::Call 'kernel32::CloseHandle(p r0)'
  MessageBox MB_RETRYCANCEL|MB_ICONINFORMATION "Baran is running. Finish or pause active downloads, choose Quit from the Baran tray menu, then click Retry. Setup will not stop your transfers." IDRETRY checkRunning
  Abort
  ready:
FunctionEnd
Section "Baran Download Manager"
  SetOutPath "$INSTDIR"
  File /r "${APP_SOURCE}\*"
  ExecWait '"$INSTDIR\Baran Download Manager.exe" --repair-browser-hosts' $0
  StrCmp $0 0 +2
  MessageBox MB_OK|MB_ICONINFORMATION "Browser connection could not be refreshed. Open Baran Settings > Browser integration and choose Repair connection."
  ; Migrate this installation's old auto-start command without enabling it for users who disabled it.
  ReadRegStr $0 HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "Baran Download Manager"
  StrCmp $0 '"$INSTDIR\Baran Download Manager.exe"' 0 +2
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "Baran Download Manager" '"$INSTDIR\Baran Download Manager.exe" --background'
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateDirectory "$SMPROGRAMS\Baran Download Manager"
  CreateShortcut "$SMPROGRAMS\Baran Download Manager\Baran Download Manager.lnk" "$INSTDIR\Baran Download Manager.exe"
  CreateShortcut "$DESKTOP\Baran Download Manager.lnk" "$INSTDIR\Baran Download Manager.exe"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\BaranDownloadManagerNative" "DisplayName" "Baran Download Manager"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\BaranDownloadManagerNative" "DisplayVersion" "${APP_VERSION}"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\BaranDownloadManagerNative" "Publisher" "Mehdi Porbaba"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\BaranDownloadManagerNative" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\BaranDownloadManagerNative" "InstallLocation" "$INSTDIR"
SectionEnd
Section "Uninstall"
  ExecWait '"$INSTDIR\Baran Download Manager.exe" --remove-wake-task'
  ReadRegStr $0 HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "Baran Download Manager"
  StrCmp $0 '"$INSTDIR\Baran Download Manager.exe"' removeAutostart
  StrCmp $0 '"$INSTDIR\Baran Download Manager.exe" --background' 0 skipAutostart
  removeAutostart:
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "Baran Download Manager"
  skipAutostart:
  Delete "$DESKTOP\Baran Download Manager.lnk"
  Delete "$SMPROGRAMS\Baran Download Manager\Baran Download Manager.lnk"
  RMDir "$SMPROGRAMS\Baran Download Manager"
  DeleteRegKey HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\BaranDownloadManagerNative"
  ; Only packaged application files are removed. Roaming\Baran user data stays.
  Delete "$INSTDIR\*.exe"
  Delete "$INSTDIR\*.dll"
  Delete "$INSTDIR\*.ico"
  Delete "$INSTDIR\bridge.js"
  Delete "$INSTDIR\mobile.html"
  Delete "$INSTDIR\runtime-components.json"
  RMDir /r "$INSTDIR\ui"
  RMDir /r "$INSTDIR\bin"
  RMDir /r "$INSTDIR\native-host"
  RMDir /r "$INSTDIR\extensions"
  RMDir /r "$INSTDIR\licenses"
  RMDir "$INSTDIR"
SectionEnd
