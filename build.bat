@echo off
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
set "APP=PC Setup Helper.exe"
set "SETUP=PC Setup Helper Setup.exe"
rem Only this folder's copy matters: an installed copy elsewhere may keep running while you build.
if exist "%APP%" ((call ) >>"%APP%") 2>nul || (echo This folder's copy of the app is running. Exit it from its tray icon first, then run build.bat again. & pause & exit /b 1)
rem The address feedback goes to (docs\FEEDBACK-SETUP.md). Not in the repository; without it the app cannot send feedback.
set "FORM="
if exist feedback-form.txt (set "FORM=/resource:feedback-form.txt,feedback-form.txt") else echo No feedback-form.txt: this build will not send feedback or crash reports.
echo Building PC Setup Helper...
"%CSC%" /nologo /target:winexe /optimize+ /win32icon:assets\app.ico /out:"%APP%" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll /reference:System.Xml.dll /reference:System.Xml.Linq.dll /reference:System.Web.Extensions.dll /reference:Microsoft.VisualBasic.dll %FORM% /recurse:src\*.cs > build-log.txt 2>&1
if errorlevel 1 goto failed
echo Building the installer...
rem The files the installer carries. Add new scripts\*.ps1 and rules\* files here (a test checks it). Never add data\, logs\ or input-methods-backup.json.
set PAYLOAD=/resource:"%APP%","payload/%APP%"
set PAYLOAD=%PAYLOAD% /resource:LICENSE,payload/LICENSE
set PAYLOAD=%PAYLOAD% /resource:README.md,payload/README.md
set PAYLOAD=%PAYLOAD% /resource:rules\storage-rules.json,payload/rules/storage-rules.json
set PAYLOAD=%PAYLOAD% /resource:scripts\input-methods.ps1,payload/scripts/input-methods.ps1
set PAYLOAD=%PAYLOAD% /resource:scripts\install-driver-updates.ps1,payload/scripts/install-driver-updates.ps1
set PAYLOAD=%PAYLOAD% /resource:scripts\storage-admin-details.ps1,payload/scripts/storage-admin-details.ps1
"%CSC%" /nologo /target:winexe /optimize+ /win32icon:assets\app.ico /out:"%SETUP%" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll %PAYLOAD% installer\*.cs src\Core\AppInfo.cs >> build-log.txt 2>&1
if errorlevel 1 goto failed
echo Build OK: "%APP%" and "%SETUP%"
timeout /t 3 >nul
exit /b 0

:failed
type build-log.txt & echo. & echo BUILD FAILED - details in build-log.txt & pause & exit /b 1
