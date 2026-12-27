; Built by Publish-Installer.ps1 from the self-contained ZIP.
Unicode true
RequestExecutionLevel user
ManifestSupportedOS all
SetCompressor zlib
AllowSkipFiles off
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "WinVer.nsh"
!include "x64.nsh"
!include "WordFunc.nsh"
!define ARP "Software\Microsoft\Windows\CurrentVersion\Uninstall\PeriDock"
!define RUN "Software\Microsoft\Windows\CurrentVersion\Run"
!define HOME "$LOCALAPPDATA\Programs\PeriDock"
Name "PeriDock ${VERSION}"
OutFile "${OUTPUT}"
InstallDir "${HOME}"
VIProductVersion "${BUILD}"
VIAddVersionKey "ProductName" "PeriDock"
VIAddVersionKey "FileDescription" "PeriDock 安装程序"
VIAddVersionKey "FileVersion" "${BUILD}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "Comments" "PeriDock ZIP SHA256 ${ZIPHASH}"
VIAddVersionKey "LegalCopyright" "PeriDock contributors"
BrandingText "PeriDock   •   Windows x64"
!define MUI_ICON "PeriDock.ico"
!define MUI_UNICON "PeriDock.ico"
!define MUI_WELCOMEPAGE_TITLE "安装 PeriDock"
!define MUI_WELCOMEPAGE_TEXT "版本 ${VERSION}  ·  Windows x64$\r$\n$\r$\n仅为当前用户安装，已包含运行时。安装前请退出托盘程序和探测工具。$\r$\n$\r$\n安装位置$\r$\n$INSTDIR$\r$\n$\r$\n升级会保留本机设置、电量历史和原有的登录启动选项。安装完成后，请从开始菜单打开 PeriDock。"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TITLE "已安装 PeriDock"
!define MUI_FINISHPAGE_TEXT "从开始菜单打开 PeriDock。$\r$\n$\r$\n单击托盘图标查看外设，右键打开设置或退出。离线使用手册位于设置页右上角。"
!insertmacro MUI_PAGE_FINISH
!define MUI_UNCONFIRMPAGE_TEXT_TOP "将移除 PeriDock 程序及其开始菜单入口。个人设置、日志和电量历史保留在本机。"
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "SimpChinese"

Var Tree
Var PreviousBuild
Var PreviousVersion

!macro RefuseLink Path
    System::Call 'kernel32::GetFileAttributesW(w "${Path}") i.r8'
    ${If} $8 != -1
        IntOp $8 $8 & 0x400
        ${If} $8 != 0
            MessageBox MB_ICONSTOP "检测到目录链接。请先检查程序目录，操作已停止。" /SD IDOK
            Abort
        ${EndIf}
    ${EndIf}
!macroend

; Share the desktop's single-instance mutex until the wizard process exits.
!macro Initialize
    SetShellVarContext current
    ${IfNot} ${AtLeastWin10}
    ${OrIfNot} ${IsNativeAMD64}
        MessageBox MB_ICONSTOP "此安装包需要 Windows 10 或 Windows 11 的原生 x64 系统。" /SD IDOK
        Abort
    ${EndIf}
    SetRegView 64
    System::Call 'kernel32::CreateMutexW(p 0, i 0, w "Local\PeriDock.Desktop.v1") p.r0 ?e'
    Pop $1
    ${If} $0 == 0
    ${OrIf} $1 == 183
        MessageBox MB_ICONSTOP "请先右键托盘图标退出 PeriDock，并关闭其他安装窗口后重试。" /SD IDOK
        Abort
    ${EndIf}
    StrCpy $INSTDIR "${HOME}"
    !insertmacro RefuseLink "$LOCALAPPDATA\Programs"
    !insertmacro RefuseLink "$INSTDIR"
    !insertmacro RefuseLink "$INSTDIR\app"
    ReadRegStr $PreviousBuild HKCU "${ARP}" "Build"
    ReadRegStr $PreviousVersion HKCU "${ARP}" "DisplayVersion"
!macroend

!macro RemoveOwnedFiles Path
    StrCpy $Tree "${Path}"
    !insertmacro RefuseLink "$Tree"
    ClearErrors
    !include "RemovePayload.nsh"
!macroend

!macro RemoveEmptyTree
    !include "RemoveFolders.nsh"
    Delete "$Tree\Uninstall.exe"
    RMDir "$Tree"
!macroend

Function .onInit
    !insertmacro Initialize
    ${If} $PreviousBuild != ""
        ${VersionCompare} "$PreviousBuild" "${BUILD}" $2
        ${If} $2 == 1
            MessageBox MB_ICONSTOP "已安装更高版本。请使用相同或更新的安装包。" /SD IDOK
            Abort
        ${EndIf}
        ReadRegStr $2 HKCU "${ARP}" "InstallLocation"
        StrCmp $2 "$INSTDIR\app" 0 conflict
        IfFileExists "$INSTDIR\app\Uninstall.exe" 0 conflict
    ${Else}
        ReadRegStr $2 HKCU "${ARP}" "DisplayName"
        StrCmp $2 "" 0 conflict
        IfFileExists "$INSTDIR\app" conflict
        IfFileExists "$SMPROGRAMS\PeriDock.lnk" conflict
    ${EndIf}
    IfFileExists "$INSTDIR\incoming" conflict
    IfFileExists "$INSTDIR\previous" conflict
    Return
    conflict:
        MessageBox MB_ICONSTOP "程序目录、开始菜单或上次安装记录存在冲突。请先检查 $INSTDIR 并备份遗留文件。" /SD IDOK
        Abort
FunctionEnd

!macro RegisterProduct BuildNumber Display
    WriteRegStr HKCU "${ARP}" "DisplayName" "PeriDock"
    WriteRegStr HKCU "${ARP}" "DisplayVersion" "${Display}"
    WriteRegStr HKCU "${ARP}" "Build" "${BuildNumber}"
    WriteRegStr HKCU "${ARP}" "InstallLocation" "$INSTDIR\app"
    WriteRegStr HKCU "${ARP}" "DisplayIcon" "$INSTDIR\app\PeriDock.exe"
    WriteRegStr HKCU "${ARP}" "UninstallString" '"$INSTDIR\app\Uninstall.exe"'
    WriteRegStr HKCU "${ARP}" "URLInfoAbout" "https://github.com/SoFanzZ/PeriDock"
    WriteRegDWORD HKCU "${ARP}" "NoModify" 1
    WriteRegDWORD HKCU "${ARP}" "NoRepair" 1
!macroend

Section "PeriDock"
    ; Extract before touching the old version. Do not mix two .NET runtime directories.
    ClearErrors
    CreateDirectory "$INSTDIR"
    IfErrors failed
    !insertmacro RefuseLink "$INSTDIR"
    System::Call 'kernel32::CreateDirectoryW(w "$INSTDIR\incoming", p 0) i.r0'
    StrCmp $0 0 failed
    SetOutPath "$INSTDIR\incoming"
    IfErrors failed
    File /r "payload\PeriDock\*"
    WriteUninstaller "$INSTDIR\incoming\Uninstall.exe"
    SetOutPath "$INSTDIR"
    IfErrors cleanup
    ${If} $PreviousBuild != ""
        Rename "$INSTDIR\app" "$INSTDIR\previous"
        IfErrors cleanup
    ${EndIf}
    Rename "$INSTDIR\incoming" "$INSTDIR\app"
    IfErrors restore
    !insertmacro RegisterProduct "${BUILD}" "${VERSION}"
    SetOutPath "$INSTDIR\app"
    CreateShortcut "$SMPROGRAMS\PeriDock.lnk" "$INSTDIR\app\PeriDock.exe"
    SetOutPath "$INSTDIR"
    IfErrors rollback
    ${If} $PreviousBuild != ""
        StrCpy $Tree "$INSTDIR\previous"
        !insertmacro RefuseLink "$Tree"
        !insertmacro RefuseLink "$Tree\runtime"
        ${If} ${FileExists} "$Tree\PeriDock.dll"
        ${AndIfNot} ${FileExists} "$Tree\runtime\PeriDock.dll"
            ; Only the old flat layout owns files such as README.md at the root.
            !insertmacro RefuseLink "$Tree\notices"
            !insertmacro RefuseLink "$Tree\zh-Hans"
            !include "RemoveLegacy.nsh"
            ${If} $PreviousVersion != "1.0.0"
                !include "RemoveLegacy12.nsh"
            ${EndIf}
            RMDir "$Tree\notices"
            RMDir "$Tree\zh-Hans"
            Delete "$Tree\Uninstall.exe"
            RMDir "$Tree"
        ${Else}
            !insertmacro RemoveOwnedFiles "$INSTDIR\previous"
            !insertmacro RemoveEmptyTree
        ${EndIf}
        IfFileExists "$INSTDIR\previous" 0 done
        MessageBox MB_ICONINFORMATION "旧目录中仍有额外或占用中的文件，已保留在 $INSTDIR\previous。下次升级前请检查并移出该目录。" /SD IDOK
    ${EndIf}
    Goto done

    rollback:
        Rename "$INSTDIR\app" "$INSTDIR\incoming"
        IfErrors failed
        ${If} $PreviousBuild == ""
            DeleteRegKey HKCU "${ARP}"
            Delete "$SMPROGRAMS\PeriDock.lnk"
        ${Else}
            !insertmacro RegisterProduct "$PreviousBuild" "$PreviousVersion"
        ${EndIf}
    restore:
        ${If} $PreviousBuild != ""
            Rename "$INSTDIR\previous" "$INSTDIR\app"
            IfErrors failed
        ${EndIf}
    cleanup:
        !insertmacro RemoveOwnedFiles "$INSTDIR\incoming"
        !insertmacro RemoveEmptyTree
    failed:
        MessageBox MB_ICONSTOP "安装未完成。请检查目录权限、可用空间和文件占用。若存在 previous 目录，请保留并检查旧版程序。" /SD IDOK
        Abort
    done:
SectionEnd

Function un.onInit
    !insertmacro Initialize
    ReadRegStr $2 HKCU "${ARP}" "InstallLocation"
    ${If} $PreviousBuild != "${BUILD}"
    ${OrIf} $2 != "$INSTDIR\app"
        MessageBox MB_ICONSTOP "安装记录与此卸载程序不匹配。请从 Windows 的应用列表卸载当前版本。" /SD IDOK
        Abort
    ${EndIf}
FunctionEnd

Section "Uninstall"
    SetOutPath "$TEMP"
    !insertmacro RemoveOwnedFiles "$INSTDIR\app"
    IfErrors busy
    !insertmacro RemoveEmptyTree
    IfFileExists "$INSTDIR\app\Uninstall.exe" busy
    ReadRegStr $2 HKCU "${RUN}" "PeriDock"
    ${If} $2 == '"$INSTDIR\app\PeriDock.exe" --background'
        DeleteRegValue HKCU "${RUN}" "PeriDock"
    ${EndIf}
    Delete "$SMPROGRAMS\PeriDock.lnk"
    DeleteRegKey HKCU "${ARP}"
    RMDir "$INSTDIR"
    IfFileExists "$INSTDIR\app" 0 done
    MessageBox MB_ICONINFORMATION "程序已移除。额外或占用中的文件仍保留在 $INSTDIR\app，请在重新安装前检查。" /SD IDOK
    Goto done
    busy:
        MessageBox MB_ICONSTOP "仍有文件被占用。请关闭相关程序后重试。" /SD IDOK
        Abort
    done:
SectionEnd
