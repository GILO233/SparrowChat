@echo off
setlocal
set "VSROOT="
for /f "usebackq delims=" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VSROOT=%%i"
if not defined VSROOT exit /b 1
call "%VSROOT%\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 1
rc /nologo /fo obj\Installer\wizard.res Tools\Installer\wizard.rc
if errorlevel 1 exit /b 1
cl /nologo /std:c++17 /MT /EHsc /utf-8 /O2 /DUNICODE /D_UNICODE /Iobj\Installer Tools\Installer\wizard.cpp obj\Installer\wizard.res /Foobj\Installer\wizard.obj /Feobj\Installer\setup.exe /link /SUBSYSTEM:WINDOWS /MANIFEST:EMBED /MANIFESTINPUT:Tools\Installer\wizard.manifest msi.lib user32.lib shell32.lib advapi32.lib ole32.lib uuid.lib shlwapi.lib
exit /b %errorlevel%
