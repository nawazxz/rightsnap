@echo off
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /optimize /target:winexe /platform:x64 /out:"%~dp0RightSnap.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll "%~dp0RightSnap.cs"
