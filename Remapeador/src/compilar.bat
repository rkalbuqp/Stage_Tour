@echo off
cd /d %~dp0
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
%FW%\csc.exe /nologo /target:winexe /optimize+ /out:..\StageTourRemap.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll /r:%FW%\netstandard.dll /r:..\Nefarius.ViGEm.Client.dll StageTourRemap.cs Controle.cs DualSense.cs
pause
