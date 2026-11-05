Unicode true
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"
!include "x64.nsh"
!include "WinVer.nsh"
!ifndef SOURCE_ROOT
!error "SOURCE_ROOT is required"
!endif
!ifndef APP_FILES
!error "APP_FILES is required"
!endif
!ifndef OUTPUT_FILE
!error "OUTPUT_FILE is required"
!endif
!define PRODUCT_ID "SlicerCleaner-9E217E18-3557-493B-AEC5-E7896B8ACD28"
!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\SlicerCleaner"
Name "Slicer Cleaner 2.6.2 RC1"
OutFile "${OUTPUT_FILE}"
InstallDir "$PROGRAMFILES64\Slicer Cleaner"
RequestExecutionLevel admin
SetCompressor /SOLID zlib
CRCCheck on
ShowInstDetails show
ShowUninstDetails show
BrandingText "Damian Brokowski (AlphaStudioDE)"
VIProductVersion "2.6.2.1"
VIFileVersion "2.6.2.1"
VIAddVersionKey /LANG=1033 "ProductName" "Slicer Cleaner"
VIAddVersionKey /LANG=1033 "CompanyName" "AlphaStudioDE"
VIAddVersionKey /LANG=1033 "LegalCopyright" "Copyright (c) 2026 Damian Brokowski (AlphaStudioDE)"
VIAddVersionKey /LANG=1033 "FileDescription" "Slicer Cleaner test-release setup"
VIAddVersionKey /LANG=1033 "FileVersion" "2.6.2.1"
!define MUI_ICON "${SOURCE_ROOT}\source\SlicerCleaner.ico"
!define MUI_UNICON "${SOURCE_ROOT}\source\SlicerCleaner.ico"
!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TEXT "Slicer Cleaner helps with slicer problems when a normal uninstall and reinstall is not enough.$\r$\n$\r$\nThis is a test release. Setup installs only Slicer Cleaner and its simulator. No slicer cleanup is performed by setup.$\r$\n$\r$\nA desktop shortcut and Start menu entries will be created."
!define MUI_FINISHPAGE_TEXT "Slicer Cleaner is installed.$\r$\n$\r$\nOpen the desktop shortcut when you are ready. Review the detected slicer locations and choose a separate safe model folder before confirming cleanup.$\r$\n$\r$\nThe Start menu also contains the memory-only simulator."
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_LICENSE "${SOURCE_ROOT}\LICENSE.txt"
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

!macro CheckLocation Prefix
Function ${Prefix}CheckLocation
 GetFullPathName $R0 "$INSTDIR"
 GetFullPathName $R1 "$PROGRAMFILES64\Slicer Cleaner"
 StrCmp $R0 $R1 +3
 MessageBox MB_OK|MB_ICONSTOP "This package can operate only in its dedicated Program Files folder."
 Abort
 StrCpy $R2 "$R0"
 check_parent_${Prefix}:
 System::Call 'kernel32::GetFileAttributesW(w rR2)i.rR3'
 IntCmp $R3 -1 parent_${Prefix}
 IntOp $R4 $R3 & 0x400
 IntCmp $R4 0 parent_${Prefix}
 MessageBox MB_OK|MB_ICONSTOP "A linked installation path was refused. No linked folder will be used."
 Abort
 parent_${Prefix}:
 StrLen $R3 $R2
 IntCmp $R3 3 done_${Prefix} done_${Prefix}
 ${GetParent} "$R2" $R2
 Goto check_parent_${Prefix}
 done_${Prefix}:
FunctionEnd
!macroend
!insertmacro CheckLocation ""
!insertmacro CheckLocation "un."

Function .onInit
 ${IfNot} ${RunningX64}
  MessageBox MB_OK|MB_ICONSTOP "This test package requires 64-bit Windows 10 or Windows 11."
  Abort
 ${EndIf}
 ${IfNot} ${AtLeastWin10}
  MessageBox MB_OK|MB_ICONSTOP "Windows 10 or later is required."
  Abort
 ${EndIf}
 SetRegView 64
 SetShellVarContext current
 ReadRegDWORD $0 HKLM "SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" "Release"
 IntCmp $0 528040 framework_ok framework_missing framework_ok
 framework_missing:
 MessageBox MB_OK|MB_ICONSTOP "Microsoft .NET Framework 4.8 or later is required. Setup will not download or install it automatically."
 Abort
 framework_ok:
 Call CheckLocation
 IfFileExists "$INSTDIR\*.*" 0 fresh
 ReadINIStr $0 "$INSTDIR\installation.ini" "SlicerCleaner" "ProductId"
 StrCmp $0 "${PRODUCT_ID}" fresh
 MessageBox MB_OK|MB_ICONSTOP "The destination exists without the expected Slicer Cleaner installation marker. Setup will not overwrite it."
 Abort
 fresh:
FunctionEnd

Section "Slicer Cleaner"
 Call CheckLocation
 SetOutPath "$INSTDIR"
 WriteINIStr "$INSTDIR\installation.ini" "SlicerCleaner" "ProductId" "${PRODUCT_ID}"
 ReadINIStr $0 "$INSTDIR\installation.ini" "SlicerCleaner" "ProductId"
 StrCmp $0 "${PRODUCT_ID}" +3
 MessageBox MB_OK|MB_ICONSTOP "The installation marker could not be saved. Setup stopped."
 Abort
 SetOverwrite on
 File "${APP_FILES}\SlicerCleaner.exe"
 File "${APP_FILES}\SlicerCleaner.exe.config"
 File "${APP_FILES}\SlicerCleaner-Simulator.exe"
 File "${APP_FILES}\SlicerCleaner-Simulator.exe.config"
 File "${SOURCE_ROOT}\LICENSE.txt"
 File "${SOURCE_ROOT}\THIRD-PARTY-NOTICES.txt"
 File /oname=NSIS-LICENSE.txt "${SOURCE_ROOT}\licenses\NSIS.txt"
 File /oname=TESTING.txt "${SOURCE_ROOT}\installer\TESTING.txt"
 WriteINIStr "$INSTDIR\installation.ini" "SlicerCleaner" "Version" "2.6.2-rc1"
 WriteUninstaller "$INSTDIR\Uninstall.exe"
 CreateDirectory "$SMPROGRAMS\Slicer Cleaner"
 CreateShortcut "$SMPROGRAMS\Slicer Cleaner\Slicer Cleaner.lnk" "$INSTDIR\SlicerCleaner.exe"
 CreateShortcut "$SMPROGRAMS\Slicer Cleaner\Memory-only simulator.lnk" "$INSTDIR\SlicerCleaner-Simulator.exe"
 CreateShortcut "$SMPROGRAMS\Slicer Cleaner\Uninstall Slicer Cleaner.lnk" "$INSTDIR\Uninstall.exe"
 CreateShortcut "$DESKTOP\Slicer Cleaner.lnk" "$INSTDIR\SlicerCleaner.exe"
 WriteRegStr HKLM "${UNINSTALL_KEY}" "DisplayName" "Slicer Cleaner"
 WriteRegStr HKLM "${UNINSTALL_KEY}" "DisplayVersion" "2.6.2 RC1"
 WriteRegStr HKLM "${UNINSTALL_KEY}" "Publisher" "Damian Brokowski (AlphaStudioDE)"
 WriteRegStr HKLM "${UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
 WriteRegStr HKLM "${UNINSTALL_KEY}" "DisplayIcon" "$INSTDIR\SlicerCleaner.exe"
 WriteRegStr HKLM "${UNINSTALL_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
 WriteRegStr HKLM "${UNINSTALL_KEY}" "URLInfoAbout" "https://github.com/AlphaStudioDE/Slicer-Cleaner"
 WriteRegDWORD HKLM "${UNINSTALL_KEY}" "NoModify" 1
 WriteRegDWORD HKLM "${UNINSTALL_KEY}" "NoRepair" 1
SectionEnd

Function un.onInit
 SetRegView 64
 SetShellVarContext current
 Call un.CheckLocation
 ReadINIStr $0 "$INSTDIR\installation.ini" "SlicerCleaner" "ProductId"
 StrCmp $0 "${PRODUCT_ID}" valid
 MessageBox MB_OK|MB_ICONSTOP "The installation marker is missing or changed. Uninstall was stopped."
 Abort
 valid:
FunctionEnd

Section "Uninstall"
 Call un.CheckLocation
 ClearErrors
 Delete "$INSTDIR\SlicerCleaner.exe"
 Delete "$INSTDIR\SlicerCleaner.exe.config"
 Delete "$INSTDIR\SlicerCleaner-Simulator.exe"
 Delete "$INSTDIR\SlicerCleaner-Simulator.exe.config"
 IfErrors files_busy
 Delete "$INSTDIR\LICENSE.txt"
 Delete "$INSTDIR\THIRD-PARTY-NOTICES.txt"
 Delete "$INSTDIR\NSIS-LICENSE.txt"
 Delete "$INSTDIR\TESTING.txt"
 Delete "$INSTDIR\installation.ini"
 Delete "$INSTDIR\Uninstall.exe"
 Delete "$DESKTOP\Slicer Cleaner.lnk"
 Delete "$SMPROGRAMS\Slicer Cleaner\Slicer Cleaner.lnk"
 Delete "$SMPROGRAMS\Slicer Cleaner\Memory-only simulator.lnk"
 Delete "$SMPROGRAMS\Slicer Cleaner\Uninstall Slicer Cleaner.lnk"
 RMDir "$SMPROGRAMS\Slicer Cleaner"
 RMDir "$INSTDIR"
 DeleteRegKey HKLM "${UNINSTALL_KEY}"
 Goto finished
 files_busy:
 MessageBox MB_OK|MB_ICONSTOP "Some Slicer Cleaner application files could not be removed. Close the application and retry. Models and other unknown files are not deleted by this uninstaller."
 Abort
 finished:
SectionEnd
