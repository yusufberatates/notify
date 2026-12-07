' Starts Health Reminders without a console window.
' "Start-HealthReminders.vbs /restart" closes a running copy first (it saves where it was), for example after an update.
Set fso = CreateObject("Scripting.FileSystemObject")
dir = fso.GetParentFolderName(WScript.ScriptFullName)
extra = ""
If WScript.Arguments.Count > 0 Then
    If LCase(WScript.Arguments(0)) = "/restart" Then extra = " -Restart"
End If
CreateObject("WScript.Shell").Run "powershell.exe -NoProfile -ExecutionPolicy Bypass -STA -WindowStyle Hidden -File """ & dir & "\HealthReminders.ps1""" & extra, 0, False
