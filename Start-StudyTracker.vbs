' Starts Study Tracker without a console window.
' A copy that is running already (of any edition) closes first and saves where it was, then this one
' takes over. So this is also how an update or a switch to another edition is applied.
Set fso = CreateObject("Scripting.FileSystemObject")
dir = fso.GetParentFolderName(WScript.ScriptFullName)
CreateObject("WScript.Shell").Run "powershell.exe -NoProfile -ExecutionPolicy Bypass -STA -WindowStyle Hidden -File """ & dir & "\StudyTracker.ps1"" -Restart", 0, False
