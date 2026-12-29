@echo off
setlocal
set "VSROOT="
for /f "usebackq delims=" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VSROOT=%%i"
if not defined VSROOT exit /b 1
call "%VSROOT%\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 1
cl /nologo /LD /std:c++17 /MT /EHsc /O2 Lite\Textures.cpp /Fo%1\Textures.obj /link /OUT:%1\PinyinD3D.dll /IMPLIB:%1\PinyinD3D.lib d3d11.lib dxgi.lib d2d1.lib dwrite.lib
if errorlevel 1 exit /b 1
cl /nologo /LD /std:c++20 /MT /EHsc /O2 Lite\WindowsOcr.cpp /Fo%1\WindowsOcr.obj /link /OUT:%1\SparrowOcr.dll /IMPLIB:%1\SparrowOcr.lib windowsapp.lib
if errorlevel 1 exit /b 1
cl /nologo /std:c++20 /MT /EHsc /O2 /utf-8 Lite\WindowsPinyin.cpp /Fo%1\WindowsPinyin.obj /Fe%1\WindowsPinyin.exe windowsapp.lib
if errorlevel 1 exit /b 1
cl /nologo /LD /std:c++17 /MT /EHsc /O2 /utf-8 Lite\CurrentIme.cpp /Fo%1\CurrentIme.obj /link /OUT:%1\SparrowIme.dll /IMPLIB:%1\SparrowIme.lib ole32.lib oleaut32.lib user32.lib uuid.lib
if errorlevel 1 exit /b 1
if not defined SPARROW_RIME_SDK exit /b 0
cl /nologo /std:c++17 /MT /EHsc /O2 /utf-8 /I"%SPARROW_RIME_SDK%\include" Tools\Rime\bridge.cpp "%SPARROW_RIME_SDK%\lib\rime.lib" /Fo%1\bridge.obj /Fe%1\VRCompose.exe
