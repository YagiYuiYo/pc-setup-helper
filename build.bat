@echo off
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
tasklist /FI "IMAGENAME eq PC Setup Helper.exe" 2>nul | find /I "PC Setup Helper" >nul
if not errorlevel 1 (echo The app is running. Exit it from its tray icon first, then run build.bat again. & pause & exit /b 1)
echo Building PC Setup Helper...
"%CSC%" /nologo /target:winexe /optimize+ /win32icon:assets\app.ico /out:"PC Setup Helper.exe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll /reference:System.Web.Extensions.dll /recurse:src\*.cs > build-log.txt 2>&1
if errorlevel 1 (type build-log.txt & echo. & echo BUILD FAILED - details in build-log.txt & pause & exit /b 1)
echo Build OK: "PC Setup Helper.exe"
timeout /t 3 >nul
