Unicode True
!include "MUI2.nsh"
!include "nsDialogs.nsh"
!include "FileFunc.nsh"
!include "LogicLib.nsh"

!ifndef APP_VERSION
  !define APP_VERSION "0.2.0"
!endif
!ifndef PUBLISH_DIR
  !define PUBLISH_DIR "..\src\FlickVox\bin\Release\publish"
!endif
!ifndef ICON_PATH
  !define ICON_PATH "..\src\FlickVox\Assets\FlickVox.ico"
!endif
!ifndef WELCOME_BMP
  !define WELCOME_BMP "assets\welcome.bmp"
!endif
!ifndef HEADER_BMP
  !define HEADER_BMP "assets\header.bmp"
!endif
!ifndef OUT_FILE
  !define OUT_FILE "..\dist\FlickVox-${APP_VERSION}-x64-setup.exe"
!endif

!define APP_NAME "FlickVox"
!define APP_PUBLISHER "10ishk"
!define APP_URL "https://github.com/10ishk/FlickVox"
!define UNINSTALL_REG_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\FlickVoxLocalPreview"
!define SHORTCUT_NAME "FlickVox Local Preview"

Name "${APP_NAME} ${APP_VERSION}"
OutFile "${OUT_FILE}"
InstallDir "$LOCALAPPDATA\Programs\FlickVox-LocalPreview"
RequestExecutionLevel user
SetCompressor /SOLID lzma
ShowInstDetails show
ShowUninstDetails show

VIProductVersion "${APP_VERSION}.0"
VIAddVersionKey "ProductName" "${APP_NAME}"
VIAddVersionKey "CompanyName" "${APP_PUBLISHER}"
VIAddVersionKey "FileDescription" "${APP_NAME} Installer"
VIAddVersionKey "FileVersion" "${APP_VERSION}"
VIAddVersionKey "ProductVersion" "${APP_VERSION}"
VIAddVersionKey "LegalCopyright" "MIT License — ${APP_PUBLISHER}"

!define MUI_ABORTWARNING
!define MUI_ICON "${ICON_PATH}"
!define MUI_UNICON "${ICON_PATH}"
!define MUI_HEADERIMAGE
!define MUI_HEADERIMAGE_RIGHT
!define MUI_HEADERIMAGE_BITMAP "${HEADER_BMP}"
!define MUI_HEADERIMAGE_UNBITMAP "${HEADER_BMP}"
!define MUI_WELCOMEFINISHPAGE_BITMAP "${WELCOME_BMP}"
!define MUI_UNWELCOMEFINISHPAGE_BITMAP "${WELCOME_BMP}"

!define MUI_WELCOMEPAGE_TITLE "Welcome to FlickVox ${APP_VERSION}"
!define MUI_WELCOMEPAGE_TEXT "FlickVox Local Preview installs in your Windows profile and uses its own settings and voices. Quit any running FlickVox instance from its tray menu before continuing."

!define MUI_FINISHPAGE_RUN "$INSTDIR\FlickVox.exe"
!define MUI_FINISHPAGE_RUN_PARAMETERS "--local-preview"
!define MUI_FINISHPAGE_RUN_TEXT "Launch FlickVox Local Preview"

Var CreateDesktopShortcut
Var DesktopCheckbox

!insertmacro MUI_PAGE_WELCOME
Page custom OptionsPageCreate OptionsPageLeave
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "English"

Function .onInit
  SetShellVarContext current
  StrCpy $INSTDIR "$LOCALAPPDATA\Programs\FlickVox-LocalPreview"
  StrCpy $CreateDesktopShortcut "0"
FunctionEnd

Function OptionsPageCreate
  !insertmacro MUI_HEADER_TEXT "Shortcuts" "Choose optional shortcuts for FlickVox."
  nsDialogs::Create 1018
  Pop $0
  ${If} $0 == error
    Abort
  ${EndIf}

  ${NSD_CreateLabel} 0 8u 100% 24u "FlickVox automatically adds a Start Menu shortcut. You can also create a Desktop shortcut:"
  Pop $0

  ${NSD_CreateCheckbox} 0 40u 100% 14u "Create a Desktop shortcut"
  Pop $DesktopCheckbox
  ${If} $CreateDesktopShortcut == "1"
    ${NSD_Check} $DesktopCheckbox
  ${EndIf}

  nsDialogs::Show
FunctionEnd

Function OptionsPageLeave
  ${NSD_GetState} $DesktopCheckbox $CreateDesktopShortcut
FunctionEnd

Function un.onInit
  SetShellVarContext current
  StrCmp $INSTDIR "$LOCALAPPDATA\Programs\FlickVox-LocalPreview" valid
  SetErrorLevel 3
  Abort
  valid:
FunctionEnd

!macro RequireFlickVoxClosed
  ; Acquire the same named mutex as the app for the duration of file operations.
  ; Keep the handle open throughout file operations.
  System::Call 'kernel32::CreateMutexW(p 0, i 0, w "FlickVox.SingleInstance") p.r0 ?e'
  Pop $1
  ${If} $0 == 0
  ${OrIf} $1 == 183
    ${If} $0 != 0
      System::Call 'kernel32::CloseHandle(p r0)'
    ${EndIf}
    MessageBox MB_OK|MB_ICONEXCLAMATION "Quit FlickVox from its notification-area menu, then run setup again." /SD IDOK
    SetErrorLevel 2
    Quit
  ${EndIf}
!macroend

Section "FlickVox" SecMain
  SectionIn RO
  !insertmacro RequireFlickVoxClosed
  StrCpy $9 $0
  IfFileExists "$INSTDIR\FlickVox.LocalPreview" installPayload
  IfFileExists "$INSTDIR\*.*" 0 installPayload
  MessageBox MB_OK|MB_ICONEXCLAMATION "The Local Preview install folder already contains files from another installation. Move that folder aside before running setup." /SD IDOK
  SetErrorLevel 3
  Quit

  installPayload:
  SetOutPath "$INSTDIR"
  FileOpen $0 "$INSTDIR\FlickVox.LocalPreview" w
  FileClose $0
  SetOverwrite on
  File /r "${PUBLISH_DIR}\*.*"

  WriteUninstaller "$INSTDIR\Uninstall.exe"

  ; Start Menu shortcut (always)
  CreateShortcut "$SMPROGRAMS\${SHORTCUT_NAME}.lnk" "$INSTDIR\FlickVox.exe" "--local-preview" "$INSTDIR\FlickVox.exe" 0

  ; Optional Desktop shortcut (interactive checkbox, skipped during silent /S unless explicitly configured)
  ${If} $CreateDesktopShortcut == "1"
    CreateShortcut "$DESKTOP\${SHORTCUT_NAME}.lnk" "$INSTDIR\FlickVox.exe" "--local-preview" "$INSTDIR\FlickVox.exe" 0
  ${EndIf}

  ; Persist install directory & Apps & Features entry (fixed HKCU key for clean in-place upgrades)
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  IntFmt $0 "0x%08X" $0

  WriteRegStr HKCU "${UNINSTALL_REG_KEY}" "DisplayName" "${SHORTCUT_NAME}"
  WriteRegStr HKCU "${UNINSTALL_REG_KEY}" "DisplayVersion" "${APP_VERSION}"
  WriteRegStr HKCU "${UNINSTALL_REG_KEY}" "Publisher" "${APP_PUBLISHER}"
  WriteRegStr HKCU "${UNINSTALL_REG_KEY}" "DisplayIcon" "$INSTDIR\FlickVox.exe,0"
  WriteRegStr HKCU "${UNINSTALL_REG_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${UNINSTALL_REG_KEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegStr HKCU "${UNINSTALL_REG_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTALL_REG_KEY}" "URLInfoAbout" "${APP_URL}"
  WriteRegDWORD HKCU "${UNINSTALL_REG_KEY}" "EstimatedSize" $0
  WriteRegDWORD HKCU "${UNINSTALL_REG_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTALL_REG_KEY}" "NoRepair" 1
  System::Call 'kernel32::CloseHandle(p r9)'
SectionEnd

Section "Uninstall"
  !insertmacro RequireFlickVoxClosed

  Delete "$SMPROGRAMS\${SHORTCUT_NAME}.lnk"
  Delete "$DESKTOP\${SHORTCUT_NAME}.lnk"

  !include "${REMOVE_PAYLOAD}"
  Delete "$INSTDIR\FlickVox.LocalPreview"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"

  DeleteRegKey HKCU "${UNINSTALL_REG_KEY}"
SectionEnd
