@echo off
rem Builds and runs the unit and integration tests. Usage: tests\run-tests.bat [filter]
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist bin mkdir bin
"%CSC%" /nologo /target:exe /main:KPSH.Tests.Runner /out:bin\run-tests.exe /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll /reference:System.Xml.dll /reference:System.Xml.Linq.dll /reference:System.Web.Extensions.dll /reference:Microsoft.VisualBasic.dll /recurse:..\src\*.cs /recurse:*.cs ..\installer\SetupEngine.cs > bin\build-log.txt 2>&1
if errorlevel 1 (type bin\build-log.txt & echo TEST BUILD FAILED & exit /b 1)
bin\run-tests.exe %*
exit /b %errorlevel%
