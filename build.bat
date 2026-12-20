@echo off
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize+ /target:winexe /lib:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF" /r:Microsoft.VisualBasic.dll /win32icon:Platzfresser.ico /out:Platzfresser.exe *.cs
if errorlevel 1 (echo Fehler beim Bauen. & pause & exit /b 1)
echo Fertig: Platzfresser.exe
