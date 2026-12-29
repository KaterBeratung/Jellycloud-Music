@echo off
rem Baut JellycloudLoudness.dll. Aufruf: build.cmd <Zielordner>. Braucht die C++-Buildtools von Visual Studio.
setlocal
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%VSWHERE%" goto :missing
for /f "usebackq delims=" %%i in (`"%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VS=%%i"
if not defined VS goto :missing
call "%VS%\VC\Auxiliary\Build\vcvars64.bat" >nul || goto :missing
if not exist "%~1" mkdir "%~1"
cl /nologo /std:c++17 /EHsc /O2 /MT /W3 /utf-8 /DNDEBUG /LD "%~dp0Loudness.cpp" /Fo"%~1\\" /Fe"%~1\JellycloudLoudness.dll" /link /nologo /DEF:"%~dp0Loudness.def" /IMPLIB:"%~1\JellycloudLoudness.lib" WindowsApp.lib
exit /b %errorlevel%
:missing
echo Loudness.cpp: C++-Buildtools von Visual Studio fehlen (Workload "Desktopentwicklung mit C++"). 1>&2
exit /b 1
