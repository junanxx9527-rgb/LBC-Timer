Option Explicit
Dim shell, fso, baseDir, exePath
Set shell = CreateObject("WScript.Shell")
Set fso = CreateObject("Scripting.FileSystemObject")
baseDir = fso.GetParentFolderName(WScript.ScriptFullName)
exePath = fso.BuildPath(baseDir, "dist\LBC Timer.exe")
If Not fso.FileExists(exePath) Then
    MsgBox "Please run build.ps1 first.", 48, "LBC Timer"
Else
    shell.Run Chr(34) & exePath & Chr(34) & " --background", 0, False
End If
