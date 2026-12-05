; Smart Business Hub Web Pro: Windows installer (NSIS 3, Unicode).
; Built by installer/build-installer.sh (Linux) or installer/build-installer.ps1 (Windows), which stage the files under STAGE.
;
; Guarantees:
;  - Installs its OWN private PostgreSQL (own folder, own data directory, own service "SBHWebProDB", own port, bound to 127.0.0.1).
;    It never modifies, stops or reuses any other PostgreSQL installation and never opens the database port in the firewall.
;  - Upgrades keep all data and settings (C:\ProgramData\SmartBusinessHubWebPro); the provisioning step changes nothing when a
;    configuration already exists. Database schema updates run as additive EF Core migrations when the service starts.
;  - Uninstall removes program files, services, shortcuts and the firewall rule, but KEEPS the data folder (database, backups,
;    uploads, license). Deleting data is a separate manual decision.
;  - It does not touch Smart Business Hub Desktop (different folders, services and registry keys).
;  - No private license signing key is ever included. Only a PUBLIC verification key can be embedded, at build time.

Unicode true
ManifestDPIAware true
RequestExecutionLevel admin
SetCompressor /SOLID lzma
SetCompressorDictSize 64

!include MUI2.nsh
!include LogicLib.nsh
!include nsDialogs.nsh
!include x64.nsh
!include WinMessages.nsh

!ifndef VERSION
  !define VERSION "1.0.0"
!endif
!ifndef STAGE
  !define STAGE "stage"
!endif
!ifndef OUTFILE
  !define OUTFILE "SmartBusinessHubWebPro-Setup.exe"
!endif
!ifndef PGMAJOR
  !define PGMAJOR "17"
!endif

!define PRODUCT "Smart Business Hub Web Pro"
!define REGKEY "Software\SmartBusinessHubWebPro"
!define UNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\SmartBusinessHubWebPro"
!define APPSVC "SBHWebPro"
!define DBSVC "SBHWebProDB"
!define FWRULE "Smart Business Hub Web Pro"
!define PS 'powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -Command'

Name "${PRODUCT}"
OutFile "${OUTFILE}"
InstallDir "$PROGRAMFILES64\Smart Business Hub Web Pro"
InstallDirRegKey HKLM "${REGKEY}" "InstallDir"
BrandingText "${PRODUCT} ${VERSION}"
ShowInstDetails show
ShowUninstDetails show

VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "${PRODUCT}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "FileDescription" "${PRODUCT} Setup"
VIAddVersionKey "CompanyName" "Smart Business Hub"
VIAddVersionKey "LegalCopyright" "Smart Business Hub"

!define MUI_ICON "assets\app.ico"
!define MUI_UNICON "assets\app.ico"
!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "Open ${PRODUCT} in the browser"
!define MUI_FINISHPAGE_RUN_FUNCTION OpenApp
!define MUI_FINISHPAGE_SHOWREADME ""
!define MUI_FINISHPAGE_SHOWREADME_FUNCTION ShowGuide
!define MUI_FINISHPAGE_SHOWREADME_TEXT "Show the installation guide"
!define MUI_FINISHPAGE_SHOWREADME_NOTCHECKED

Var DataRoot
Var IsUpgrade
Var AppPort
Var Lan
Var PortField
Var LanBox

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_LICENSE "${STAGE}\docs\LICENSE-NOTICES.txt"
!define MUI_PAGE_CUSTOMFUNCTION_PRE SkipDirOnUpgrade
!insertmacro MUI_PAGE_DIRECTORY
Page custom NetworkPage NetworkPageLeave
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "English"

; ------------------------------------------------------------------ init
Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "${PRODUCT} requires 64-bit Windows 10 or later."
    Abort
  ${EndIf}
  SetRegView 64
  SetShellVarContext all
  StrCpy $DataRoot "$APPDATA\SmartBusinessHubWebPro"
  StrCpy $AppPort "5080"
  StrCpy $Lan "0"
  StrCpy $IsUpgrade "0"
  ${If} ${FileExists} "$DataRoot\config\server.json"
    StrCpy $IsUpgrade "1"
    ReadINIStr $0 "$DataRoot\config\installer.ini" "server" "port"
    ${If} $0 != ""
      StrCpy $AppPort $0
    ${EndIf}
    ReadINIStr $0 "$DataRoot\config\installer.ini" "server" "lan"
    ${If} $0 == "1"
      StrCpy $Lan "1"
    ${EndIf}
  ${EndIf}
  ReadRegStr $0 HKLM "${REGKEY}" "InstallDir"
  ${If} $0 != ""
    StrCpy $INSTDIR $0
  ${EndIf}
FunctionEnd

Function SkipDirOnUpgrade
  ; An upgrade keeps the existing program folder so services and shortcuts stay valid.
  ${If} $IsUpgrade == "1"
    ReadRegStr $0 HKLM "${REGKEY}" "InstallDir"
    ${If} $0 != ""
      Abort
    ${EndIf}
  ${EndIf}
FunctionEnd

; ------------------------------------------------------------------ network page (fresh installs only)
Function NetworkPage
  ${If} $IsUpgrade == "1"
    Abort ; keep the existing port and LAN settings (change them later in the Server Manager)
  ${EndIf}
  !insertmacro MUI_HEADER_TEXT "Network" "Choose how the web app is reached."
  nsDialogs::Create 1018
  Pop $0
  ${NSD_CreateLabel} 0 0 100% 24u "Web server port. If this port is taken, the next free port is used automatically."
  Pop $0
  ${NSD_CreateNumber} 0 26u 60u 12u "$AppPort"
  Pop $PortField
  ${NSD_CreateCheckbox} 0 50u 100% 12u "Allow phones, tablets and other PCs on this network to use the app (LAN)"
  Pop $LanBox
  ${If} $Lan == "1"
    ${NSD_Check} $LanBox
  ${EndIf}
  ${NSD_CreateLabel} 0 68u 100% 48u "LAN access adds a Windows Firewall rule for the web port on Private and Domain networks only. The database is never exposed: it listens on this computer only. You can change these settings later in the Server Manager."
  Pop $0
  nsDialogs::Show
FunctionEnd

Function NetworkPageLeave
  ${NSD_GetText} $PortField $0
  ${If} $0 < 1024
  ${OrIf} $0 > 65535
    MessageBox MB_ICONEXCLAMATION "Enter a port between 1024 and 65535."
    Abort
  ${EndIf}
  StrCpy $AppPort $0
  ${NSD_GetState} $LanBox $1
  ${If} $1 == ${BST_CHECKED}
    StrCpy $Lan "1"
  ${Else}
    StrCpy $Lan "0"
  ${EndIf}
FunctionEnd

; ------------------------------------------------------------------ prerequisites
Function EnsureVcRuntime
  ; The bundled PostgreSQL binaries need the Microsoft Visual C++ 2015-2022 runtime (x64).
  ReadRegDWORD $0 HKLM "SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64" "Installed"
  ${If} $0 == 1
    Return
  ${EndIf}
  !ifdef VCREDIST
    DetailPrint "Installing Microsoft Visual C++ runtime..."
    InitPluginsDir
    File "/oname=$PLUGINSDIR\vc_redist.x64.exe" "${VCREDIST}"
    ExecWait '"$PLUGINSDIR\vc_redist.x64.exe" /install /quiet /norestart' $1
    ${If} $1 != 0
    ${AndIf} $1 != 3010
    ${AndIf} $1 != 1638
      MessageBox MB_ICONSTOP "The Microsoft Visual C++ runtime could not be installed (code $1). Nothing else was changed."
      Abort
    ${EndIf}
  !else
    MessageBox MB_ICONSTOP "${PRODUCT} needs the Microsoft Visual C++ 2015-2022 Redistributable (x64).$\r$\n$\r$\nInstall it from Microsoft (https://aka.ms/vs/17/release/vc_redist.x64.exe) and run this setup again.$\r$\n$\r$\nNothing has been changed on this computer."
    Abort
  !endif
FunctionEnd

; ------------------------------------------------------------------ install
Section "Install"
  SetRegView 64
  SetShellVarContext all
  Call EnsureVcRuntime

  ${If} $IsUpgrade == "1"
    DetailPrint "Upgrade: stopping the server (data is kept)..."
    nsExec::ExecToLog 'taskkill.exe /IM SBHWebProManager.exe /F'
    nsExec::ExecToLog '${PS} "Stop-Service -Name ${APPSVC} -Force -ErrorAction SilentlyContinue"'
    ; Stop only OUR database service, so its binaries can be replaced. No other PostgreSQL service is touched.
    nsExec::ExecToLog '${PS} "Stop-Service -Name ${DBSVC} -Force -ErrorAction SilentlyContinue"'
    Sleep 1500
    ; Program folders hold no business data (that lives in $DataRoot); replace them cleanly.
    RMDir /r "$INSTDIR\app"
    RMDir /r "$INSTDIR\manager"
  ${EndIf}

  SetOutPath "$INSTDIR\app"
  File /r "${STAGE}\app\*.*"
  SetOutPath "$INSTDIR\manager"
  File /r "${STAGE}\manager\*.*"
  ; PostgreSQL binaries go in a folder per major version, so an upgrade bundling a newer major never breaks an existing data folder.
  SetOutPath "$INSTDIR\pgsql\${PGMAJOR}"
  File /r "${STAGE}\pgsql\*.*"
  SetOutPath "$INSTDIR\docs"
  File /r "${STAGE}\docs\*.*"
  SetOutPath "$INSTDIR"
  File "assets\app.ico"

  ; ---- first-time setup of the private database and configuration (no-op on upgrade)
  CreateDirectory "$DataRoot"
  CreateDirectory "$DataRoot\logs"
  ${If} $Lan == "1"
    StrCpy $1 "--lan"
  ${Else}
    StrCpy $1 ""
  ${EndIf}
  DetailPrint "Preparing the database (this can take a minute)..."
  nsExec::ExecToLog '"$INSTDIR\app\SmartBusinessHub.Api.exe" provision --pg-bin "$INSTDIR\pgsql\${PGMAJOR}\bin" --pg-data "$DataRoot\pgdata" --data-root "$DataRoot" --pg-port 5544 --app-port $AppPort $1'
  Pop $0
  ${If} $0 != "0"
    MessageBox MB_ICONSTOP "Database setup failed (code $0). Details are shown in the installer log and in $DataRoot\logs.$\r$\nNo existing data was deleted."
    Abort
  ${EndIf}

  ; Final values chosen by the provisioning step (it moves to a free port when the requested one is taken).
  ReadINIStr $AppPort "$DataRoot\config\installer.ini" "server" "port"
  ReadINIStr $Lan "$DataRoot\config\installer.ini" "server" "lan"
  ReadINIStr $2 "$DataRoot\config\installer.ini" "database" "pgbin"
  ReadINIStr $3 "$DataRoot\config\installer.ini" "database" "pgdata"

  ; ---- database service (ours only)
  nsExec::ExecToLog 'sc.exe query ${DBSVC}'
  Pop $0
  ${If} $0 != "0"
    DetailPrint "Registering the database service ${DBSVC}..."
    nsExec::ExecToLog '"$2\pg_ctl.exe" register -N ${DBSVC} -D "$3" -S auto'
    Pop $0
    ${If} $0 != "0"
      MessageBox MB_ICONSTOP "Could not register the database service (code $0). No data was deleted."
      Abort
    ${EndIf}
    nsExec::ExecToLog 'sc.exe description ${DBSVC} "Private PostgreSQL instance for ${PRODUCT} (localhost only)."'
  ${EndIf}

  ; ---- application service
  nsExec::ExecToLog 'sc.exe query ${APPSVC}'
  Pop $0
  ${If} $0 != "0"
    DetailPrint "Registering the web server service ${APPSVC}..."
    nsExec::ExecToLog 'sc.exe create ${APPSVC} binPath= "\"$INSTDIR\app\SmartBusinessHub.Api.exe\"" start= delayed-auto depend= ${DBSVC} DisplayName= "${PRODUCT}"'
    Pop $0
    ${If} $0 != "0"
      MessageBox MB_ICONSTOP "Could not register the web server service (code $0). No data was deleted."
      Abort
    ${EndIf}
  ${Else}
    nsExec::ExecToLog 'sc.exe config ${APPSVC} binPath= "\"$INSTDIR\app\SmartBusinessHub.Api.exe\"" start= delayed-auto depend= ${DBSVC}'
  ${EndIf}
  nsExec::ExecToLog 'sc.exe description ${APPSVC} "${PRODUCT} web server (business app, POS, inventory and accounting)."'
  nsExec::ExecToLog 'sc.exe failure ${APPSVC} reset= 86400 actions= restart/5000/restart/15000/restart/60000'
  nsExec::ExecToLog 'sc.exe failure ${DBSVC} reset= 86400 actions= restart/5000/restart/15000/restart/60000'

  ; ---- firewall: web port only, Private/Domain profiles only, and only when LAN access is on
  nsExec::ExecToLog 'netsh.exe advfirewall firewall delete rule name="${FWRULE}"'
  ${If} $Lan == "1"
    nsExec::ExecToLog 'netsh.exe advfirewall firewall add rule name="${FWRULE}" dir=in action=allow protocol=TCP localport=$AppPort profile=private,domain'
  ${EndIf}

  ; ---- start
  DetailPrint "Starting services..."
  nsExec::ExecToLog '${PS} "Start-Service -Name ${DBSVC}; Start-Service -Name ${APPSVC}"'
  Pop $0
  ${If} $0 != "0"
    MessageBox MB_ICONEXCLAMATION "The services were installed but did not start. Open the Server Manager to see the status and logs."
  ${EndIf}

  ; ---- shortcuts
  CreateDirectory "$SMPROGRAMS\${PRODUCT}"
  WriteINIStr "$SMPROGRAMS\${PRODUCT}\${PRODUCT}.url" "InternetShortcut" "URL" "http://localhost:$AppPort/"
  WriteINIStr "$SMPROGRAMS\${PRODUCT}\${PRODUCT}.url" "InternetShortcut" "IconFile" "$INSTDIR\app.ico"
  WriteINIStr "$SMPROGRAMS\${PRODUCT}\${PRODUCT}.url" "InternetShortcut" "IconIndex" "0"
  WriteINIStr "$DESKTOP\${PRODUCT}.url" "InternetShortcut" "URL" "http://localhost:$AppPort/"
  WriteINIStr "$DESKTOP\${PRODUCT}.url" "InternetShortcut" "IconFile" "$INSTDIR\app.ico"
  WriteINIStr "$DESKTOP\${PRODUCT}.url" "InternetShortcut" "IconIndex" "0"
  CreateShortCut "$SMPROGRAMS\${PRODUCT}\Server Manager.lnk" "$INSTDIR\manager\SBHWebProManager.exe" "" "$INSTDIR\manager\SBHWebProManager.exe" 0
  CreateShortCut "$DESKTOP\${PRODUCT} Server Manager.lnk" "$INSTDIR\manager\SBHWebProManager.exe" "" "$INSTDIR\manager\SBHWebProManager.exe" 0
  CreateShortCut "$SMPROGRAMS\${PRODUCT}\Guides.lnk" "$INSTDIR\docs"
  CreateShortCut "$SMPROGRAMS\${PRODUCT}\Uninstall.lnk" "$INSTDIR\Uninstall.exe"

  ; ---- registration
  WriteRegStr HKLM "${REGKEY}" "InstallDir" "$INSTDIR"
  WriteRegStr HKLM "${REGKEY}" "DataRoot" "$DataRoot"
  WriteRegStr HKLM "${REGKEY}" "Version" "${VERSION}"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  WriteRegStr HKLM "${UNINSTKEY}" "DisplayName" "${PRODUCT}"
  WriteRegStr HKLM "${UNINSTKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKLM "${UNINSTKEY}" "Publisher" "Smart Business Hub"
  WriteRegStr HKLM "${UNINSTKEY}" "DisplayIcon" "$INSTDIR\app.ico"
  WriteRegStr HKLM "${UNINSTKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${UNINSTKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKLM "${UNINSTKEY}" "NoModify" 1
  WriteRegDWORD HKLM "${UNINSTKEY}" "NoRepair" 1
SectionEnd

Function ShowGuide
  Exec 'notepad.exe "$INSTDIR\docs\INSTALLATION_GUIDE.md"'
FunctionEnd

Function OpenApp
  ExecShell "open" "http://localhost:$AppPort/"
FunctionEnd

; ------------------------------------------------------------------ uninstall (keeps all business data)
Function un.onInit
  SetRegView 64
  SetShellVarContext all
  ReadRegStr $DataRoot HKLM "${REGKEY}" "DataRoot"
  ${If} $DataRoot == ""
    StrCpy $DataRoot "$APPDATA\SmartBusinessHubWebPro"
  ${EndIf}
FunctionEnd

Section "Uninstall"
  nsExec::ExecToLog 'taskkill.exe /IM SBHWebProManager.exe /F'
  nsExec::ExecToLog '${PS} "Stop-Service -Name ${APPSVC} -Force -ErrorAction SilentlyContinue"'
  nsExec::ExecToLog 'sc.exe delete ${APPSVC}'
  nsExec::ExecToLog '${PS} "Stop-Service -Name ${DBSVC} -Force -ErrorAction SilentlyContinue"'
  nsExec::ExecToLog 'sc.exe delete ${DBSVC}'
  nsExec::ExecToLog 'netsh.exe advfirewall firewall delete rule name="${FWRULE}"'
  Sleep 1500

  RMDir /r "$INSTDIR\app"
  RMDir /r "$INSTDIR\manager"
  RMDir /r "$INSTDIR\pgsql"
  RMDir /r "$INSTDIR\docs"
  Delete "$INSTDIR\app.ico"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"

  Delete "$SMPROGRAMS\${PRODUCT}\*.*"
  RMDir "$SMPROGRAMS\${PRODUCT}"
  Delete "$DESKTOP\${PRODUCT}.url"
  Delete "$DESKTOP\${PRODUCT} Server Manager.lnk"

  DeleteRegKey HKLM "${UNINSTKEY}"
  ; The InstallDir/DataRoot values are kept so that a later reinstall finds the data again.
  DeleteRegValue HKLM "${REGKEY}" "Version"

  MessageBox MB_ICONINFORMATION "${PRODUCT} was removed.$\r$\n$\r$\nYour business data, database, backups and license were KEPT in:$\r$\n$DataRoot$\r$\n$\r$\nReinstalling uses this data again. Delete that folder manually only if you are sure you no longer need it (make a backup copy first)."
SectionEnd
