Unicode true
RequestExecutionLevel user
ManifestDPIAware true
SetCompressor /SOLID lzma
SetCompressorDictSize 32
SetDatablockOptimize on
CRCCheck force
AutoCloseWindow false
SilentInstall silent
SilentUnInstall normal
Name "D2X"
Caption "安装 D2X"
UninstallCaption "卸载 D2X"
OutFile "${OUTPUT}"
ShowInstDetails nevershow
ShowUninstDetails nevershow
VIProductVersion "${NUMERIC}"
VIAddVersionKey "ProductName" "D2X"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "FileDescription" "D2X 安装程序"
VIAddVersionKey "FileVersion" "${NUMERIC}"
VIAddVersionKey "LegalCopyright" "D2X contributors"

!include MUI2.nsh
!include LogicLib.nsh
!include x64.nsh
!include FileFunc.nsh
!include "${MANIFEST}"
!define KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\D2X"
!define BASE "$LOCALAPPDATA\Programs\D2X"
!define PROTECTED_BASE "$PROGRAMFILES64\D2X"
!define MUI_ICON "..\assets\icons\controller.ico"
!define MUI_UNICON "..\assets\icons\controller.ico"
!define MUI_PAGE_HEADER_TEXT "正在安装 D2X"
!define MUI_PAGE_HEADER_SUBTEXT "正在为当前用户安装。可在首次启动时选择所需的驱动。"
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "启动 D2X"
!define MUI_FINISHPAGE_RUN_FUNCTION LaunchWelcome
!insertmacro MUI_PAGE_FINISH
!define MUI_UNCONFIRMPAGE_TEXT_TOP "将移除 D2X 和开始菜单快捷方式。游戏方案、外观设置与日志会保留。"
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "SimpChinese"

Var RemoveRoot
Var Stage
Var Shortcut
Var Verify
Var Lock
Var OldVersion
Var OldSize
Var Result
Var Flavor
Var Welcome

Function LaunchWelcome
  ; Fresh interactive installs only. The helper checks for previously migrated profiles.
  ClearErrors
  ExecWait '"$PLUGINSDIR\SetupHost.exe" launch 0 ${VERSION} --oobe' $0
  IfErrors launchError
  StrCmp $0 0 launchOK
  launchError:
    MessageBox MB_ICONEXCLAMATION "D2X 已安装，请从开始菜单启动。"
  launchOK:
FunctionEnd

!macro LockApp
  retryLock:
    System::Call 'kernel32::CreateMutexW(p 0, i 0, w "Local\D2X.Desktop") p.r0 ?e'
    Pop $1
    StrCpy $Lock $0
    ${If} $0 == 0
    ${OrIf} $1 == 183
      System::Call 'kernel32::CloseHandle(p r0)'
      MessageBox MB_RETRYCANCEL|MB_ICONINFORMATION "D2X 正在运行。请从系统托盘退出，再点「重试」。" /SD IDCANCEL IDRETRY retryLock
      SetErrorLevel 32
      Abort
    ${EndIf}
!macroend

Function .onInit
  SetShellVarContext current
  SetRegView 64
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "D2X 需要 64 位 Windows。" /SD IDOK
    SetErrorLevel 1
    Abort
  ${EndIf}
  StrCpy $INSTDIR "${BASE}"
  StrCpy $Shortcut "$SMPROGRAMS\D2X.lnk"
  ${GetParameters} $0
  ; Isolated payload validation. Never use system shortcuts, user registry or the real app.
  ${If} $0 == "/S /VERIFY"
    StrCpy $Verify 1
    StrCpy $INSTDIR "$EXEDIR\D2X-check"
    StrCpy $Shortcut "$INSTDIR\D2X.lnk"
    IfFileExists "$INSTDIR" 0 +3
      SetErrorLevel 80
      Abort
    Return
  ${EndIf}
  ; Explicit opt-in only. The ordinary package and /VERIFY never request machine installation.
  ${If} $0 == "/PROTECTED"
  ${OrIf} $0 == "/S /PROTECTED"
    UserInfo::GetAccountType
    Pop $1
    ${If} $1 != "Admin"
      ClearErrors
      ExecShellWait "runas" "$EXEPATH" '/S /PROTECTED' SW_SHOWNORMAL $2
      IfErrors levelError
      SetErrorLevel $2
      Quit
    ${EndIf}
    StrCpy $Flavor "protected"
    StrCpy $INSTDIR "${PROTECTED_BASE}"
  ${EndIf}
  ; Do not silently migrate between scopes or leave a second auto-start entry.
  ReadRegStr $1 HKCU "${KEY}" "InstallLocation"
  ${If} $1 != ""
  ${AndIf} $1 != $INSTDIR
    MessageBox MB_ICONSTOP "请先退出并卸载原安装版，再切换安装位置。个人配置会保留。" /SD IDOK
    SetErrorLevel 1638
    Abort
  ${EndIf}
  ; Reject an active 0.x instance before touching drivers or replacing files.
  System::Call 'kernel32::CreateMutexW(p 0, i 0, w "Local\ControllerHelper.Desktop") p.r0 ?e'
  Pop $1
  ${If} $0 != 0
    System::Call 'kernel32::CloseHandle(p r0)'
  ${EndIf}
  ${If} $0 == 0
  ${OrIf} $1 == 183
    ; D2X itself also holds the compatibility lock. Allow its normal update handshake.
    System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Local\D2X.Desktop") p.r2'
    ${If} $2 != 0
      System::Call 'kernel32::CloseHandle(p r2)'
      Goto compatible
    ${EndIf}
    MessageBox MB_ICONINFORMATION "请先从托盘退出旧版软件，再安装 D2X。" /SD IDOK
    SetErrorLevel 32
    Abort
  ${EndIf}
  compatible:
  InitPluginsDir
  SetOutPath "$PLUGINSDIR"
  File "${HOSTDIR}\SetupHost.exe"
  ClearErrors
  ExecWait '"$PLUGINSDIR\SetupHost.exe" level $Flavor' $0
  IfErrors levelError
  StrCmp $0 0 levelOK
  StrCmp $0 740 0 levelError
  ${GetParameters} $1
  StrCmp $1 "/S /UPDATE" levelError
  ; Only the active elevated instance needs a matching integrity level.
  ClearErrors
  ExecShellWait "runas" "$EXEPATH" '/S /UPDATE' SW_SHOWNORMAL $2
  IfErrors levelError
  StrCmp $2 0 0 reportChild
  ReadRegStr $3 HKCU "${KEY}" "DisplayVersion"
  StrCmp $3 "${VERSION}" reportChild
    StrCpy $2 32
  reportChild:
  SetErrorLevel $2
  Quit
  levelError:
    SetErrorLevel 740
    Quit
  levelOK:
  System::Call 'kernel32::CreateMutexW(p 0, i 0, w "Local\D2X.Setup") p.r0 ?e'
  Pop $1
  ${If} $0 == 0
  ${OrIf} $1 == 183
    SetErrorLevel 1618
    Abort
  ${EndIf}
  ReadRegStr $OldVersion HKCU "${KEY}" "DisplayVersion"
  ReadRegDWORD $OldSize HKCU "${KEY}" "EstimatedSize"
  ${GetParameters} $0
  ${If} $0 == ""
  ${AndIf} $OldVersion == ""
  ${AndIfNot} ${FileExists} "$INSTDIR\D2X.exe"
    StrCpy $Welcome 1
    SetSilent normal
  ${EndIf}
  ClearErrors
  IfFileExists "$INSTDIR\*.*" 0 ready
  IfFileExists "$INSTDIR\Uninstall.exe" 0 foreign
  ${If} $Flavor == "protected"
    IfFileExists "$INSTDIR\protected.install" 0 foreign
  ${EndIf}
  ReadRegStr $0 HKCU "${KEY}" "InstallLocation"
  StrCmp $0 $INSTDIR ready
  foreign:
    MessageBox MB_ICONSTOP "安装目录已被其他文件占用，请先检查 $INSTDIR。" /SD IDOK
    SetErrorLevel 80
    Abort
  ready:
FunctionEnd

Section "D2X"
  ; Stage beside the destination so updates can use same-volume directory renames.
  InitPluginsDir
  ClearErrors
  GetFullPathName $0 "$INSTDIR\.."
  CreateDirectory "$0"
  GetTempFileName $Stage "$0"
  IfErrors failed
  Delete "$Stage"
  CreateDirectory "$Stage"
  IfErrors failed
  SetOutPath "$Stage"
  SetOverwrite on
  File /r "${PAYLOAD}\*.*"
  IfErrors failed
  ${If} $Flavor == "protected"
    FileOpen $1 "$Stage\protected.install" w
    IfErrors failed
    FileWrite $1 "D2X"
    FileClose $1
    IfErrors failed
  ${EndIf}
  WriteUninstaller "$Stage\Uninstall.exe"
  IfErrors failed
  SetOutPath "$PLUGINSDIR"
  ${If} $Verify == 1
    File "${HOSTDIR}\SetupHost.exe"
  ${EndIf}
  ; Validate the same bytes the wizard will offer, including during /VERIFY.
  CopyFiles /SILENT "$Stage\drivers\ViGEmBus.exe" "$PLUGINSDIR"
  CopyFiles /SILENT "$Stage\drivers\HidHide.exe" "$PLUGINSDIR"
  IfErrors failed
  ${If} $Verify == 1
    ExecWait '"$PLUGINSDIR\SetupHost.exe" verify' $0
    IfErrors failed
    ${If} $0 > 3
      Goto failed
    ${EndIf}
  ${Else}
    ExecWait '"$PLUGINSDIR\SetupHost.exe" prepare ${VERSION} $Flavor' $Result
    IfErrors failed
    ${If} $Result != 0
    ${AndIf} $Result != 10
    ${AndIf} $Result != 11
      Goto failed
    ${EndIf}
    System::Call 'kernel32::CreateMutexW(p 0, i 0, w "Local\D2X.Desktop") p.r0 ?e'
    Pop $1
    StrCpy $Lock $0
    ${If} $0 == 0
    ${OrIf} $1 == 183
      Goto failed
    ${EndIf}
  ${EndIf}
  StrCpy $RemoveRoot "$Stage.previous"
  IfFileExists "$INSTDIR\*.*" 0 moveNew
    Rename "$INSTDIR" "$RemoveRoot"
    IfErrors failed
  moveNew:
    Rename "$Stage" "$INSTDIR"
    IfErrors restore
    SetOutPath "$INSTDIR"
    CreateShortcut "$Shortcut" "$INSTDIR\D2X.exe" "" "$INSTDIR\controller.ico" 0
    IfErrors registrationFailed
    ${If} $Verify == 1
      Goto done
    ${EndIf}
    WriteRegStr HKCU "${KEY}" "DisplayName" "D2X"
    WriteRegStr HKCU "${KEY}" "DisplayVersion" "${VERSION}"
    WriteRegStr HKCU "${KEY}" "Publisher" "D2X"
    WriteRegStr HKCU "${KEY}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKCU "${KEY}" "DisplayIcon" "$INSTDIR\D2X.exe,0"
    WriteRegStr HKCU "${KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
    WriteRegDWORD HKCU "${KEY}" "NoModify" 1
    WriteRegDWORD HKCU "${KEY}" "NoRepair" 1
    WriteRegDWORD HKCU "${KEY}" "EstimatedSize" ${SIZEKB}
    IfErrors registrationFailed
    SetOutPath "$PLUGINSDIR"
    StrCpy $0 $Lock
    System::Call 'kernel32::CloseHandle(p r0)'
    StrCpy $Lock 0
    ClearErrors
    ; Do not leak the administrator token of setup into a normal first launch.
    ${If} $Welcome == 1
      ExecWait '"$PLUGINSDIR\SetupHost.exe" check ${VERSION}' $0
    ${ElseIf} $Flavor == "protected"
      ExecWait '"$PLUGINSDIR\SetupHost.exe" check ${VERSION} protected' $0
    ${Else}
      ExecWait '"$PLUGINSDIR\SetupHost.exe" launch $Result ${VERSION}' $0
    ${EndIf}
    IfErrors registrationFailed
    StrCmp $0 0 launched
    StrCmp $0 1460 startupUnknown
    Goto registrationFailed
  launched:
    ; Refresh only this app's Shell items after the new version starts successfully.
    System::Call 'shell32::SHChangeNotify(i 0x2000, i 0x0005, w "$INSTDIR\controller.ico", p 0)'
    System::Call 'shell32::SHChangeNotify(i 0x2000, i 0x0005, w "$INSTDIR\D2X.exe", p 0)'
    System::Call 'shell32::SHChangeNotify(i 0x2000, i 0x0005, w "$Shortcut", p 0)'
    IfFileExists "$RemoveRoot\Uninstall.exe" 0 done
    !insertmacro RemovePayload
    ; Previous self-contained Windows App SDK builds shipped these optional files.
    Delete "$RemoveRoot\onnxruntime.dll"
    Delete "$RemoveRoot\DirectML.dll"
    Delete "$RemoveRoot\protected.install"
    Delete "$RemoveRoot\Uninstall.exe"
    RMDir "$RemoveRoot"
    Goto done
  startupUnknown:
    SetErrorLevel 1460
    Abort
  registrationFailed:
    SetOutPath "$PLUGINSDIR"
    IfFileExists "$RemoveRoot\Uninstall.exe" 0 failed
    ClearErrors
    Rename "$INSTDIR" "$Stage"
    IfErrors failed
  restore:
    IfFileExists "$RemoveRoot\Uninstall.exe" 0 failed
    ClearErrors
    Rename "$RemoveRoot" "$INSTDIR"
    IfErrors failed
    WriteRegStr HKCU "${KEY}" "DisplayVersion" "$OldVersion"
    WriteRegDWORD HKCU "${KEY}" "EstimatedSize" $OldSize
  failed:
    SetOutPath "$TEMP"
    StrCpy $0 $Lock
    StrCmp $0 "" +2
      System::Call 'kernel32::CloseHandle(p r0)'
    ${If} $Verify != 1
      ExecWait '"$PLUGINSDIR\SetupHost.exe" error $Result'
      ${If} $Result == 10
      ${OrIf} $Result == 11
        StrCmp $Flavor "protected" +3
        IfFileExists "$INSTDIR\D2X.exe" 0 +2
          Exec '"$INSTDIR\D2X.exe" --tray'
      ${EndIf}
    ${EndIf}
    StrCmp $Stage "" stop
    StrCpy $RemoveRoot "$Stage"
    !insertmacro RemovePayload
    Delete "$Stage\protected.install"
    Delete "$Stage\Uninstall.exe"
    RMDir "$Stage"
  stop:
    SetErrorLevel 1
    Quit
  done:
SectionEnd

Function un.onInit
  SetShellVarContext current
  SetRegView 64
  ${If} $INSTDIR == "${PROTECTED_BASE}"
    UserInfo::GetAccountType
    Pop $0
    ${If} $0 != "Admin"
      ClearErrors
      ExecShellWait "runas" "$INSTDIR\Uninstall.exe" "" SW_SHOWNORMAL $1
      IfErrors 0 +2
        StrCpy $1 740
      SetErrorLevel $1
      Quit
    ${EndIf}
    StrCpy $Flavor "protected"
  ${ElseIf} $INSTDIR != "${BASE}"
    SetErrorLevel 1
    Abort
  ${EndIf}
  !insertmacro LockApp
FunctionEnd

Section "Uninstall"
  SetOutPath "$TEMP"
  ${If} $Flavor == "protected"
    ClearErrors
    ExecWait '"$INSTDIR\D2X.exe" --remove-admin-task' $0
    IfErrors cleanupFailed
    StrCmp $0 0 cleanupOK
    cleanupFailed:
      MessageBox MB_ICONSTOP "无法清理 D2X 计划任务，未卸载。请先检查任务计划程序。" /SD IDOK
      SetErrorLevel 1
      Abort
    cleanupOK:
    Delete "$INSTDIR\protected.install"
  ${EndIf}
  StrCpy $RemoveRoot "$INSTDIR"
  !insertmacro RemovePayload
  Delete "$SMPROGRAMS\D2X.lnk"
  ReadRegStr $0 HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "D2X"
  StrCmp $0 '"$INSTDIR\D2X.exe" --login' 0 +2
    DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "D2X"
  DeleteRegKey HKCU "${KEY}"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
SectionEnd
