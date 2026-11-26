!macro NSIS_HOOK_POSTINSTALL
  ; Preserve an existing login registration and its StartupApproved state.
  Push $0
  Push $1
  ReadRegStr $0 HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "${PRODUCTNAME}"
  ${If} $0 == "$\"$INSTDIR\${MAINBINARYNAME}.exe$\""
    StrCpy $0 '$0 --launch-at-login'
    StrLen $1 $0
    ${If} $1 <= 260
      WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "${PRODUCTNAME}" "$0"
    ${Else}
      DetailPrint "Pinora preserved the startup entry. Install to a shorter path for background startup."
    ${EndIf}
  ${EndIf}
  Pop $1
  Pop $0

  ; Repair existing app shortcuts even when /UPDATE skips normal shortcut creation.
  ${If} $NoShortcutMode != 1
    ${If} ${FileExists} "$SMPROGRAMS\${PRODUCTNAME}.lnk"
      CreateShortcut "$SMPROGRAMS\${PRODUCTNAME}.lnk" "$INSTDIR\${MAINBINARYNAME}.exe"
      !insertmacro SetLnkAppUserModelId "$SMPROGRAMS\${PRODUCTNAME}.lnk"
    ${EndIf}
    ${If} ${FileExists} "$DESKTOP\${PRODUCTNAME}.lnk"
      CreateShortcut "$DESKTOP\${PRODUCTNAME}.lnk" "$INSTDIR\${MAINBINARYNAME}.exe"
      !insertmacro SetLnkAppUserModelId "$DESKTOP\${PRODUCTNAME}.lnk"
    ${EndIf}
  ${EndIf}
!macroend
