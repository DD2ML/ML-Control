@echo off
rem Build unter Windows mit dem C#-Compiler, der im .NET Framework 4.x enthalten ist.
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist bin mkdir bin
"%CSC%" /nologo /nowarn:0162,0168,0219,0414,0649,1591 /target:winexe /optimize+ /platform:anycpu /out:bin\ML-Control.exe ^
  /win32icon:res\app.ico ^
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll ^
  /resource:res\DSEG7Classic-Bold.ttf,DSEG7.ttf ^
  /resource:res\DSEG14Classic-Bold.ttf,DSEG14.ttf ^
  /resource:res\app.ico,app.ico ^
  /resource:res\web.html,web.html ^
  /resource:res\opus-decoder.min.js,opus-decoder.js ^
  /recurse:lib\Concentus\*.cs ^
  src\*.cs
if errorlevel 1 (echo Build fehlgeschlagen & exit /b 1)
echo OK: bin\ML-Control.exe
