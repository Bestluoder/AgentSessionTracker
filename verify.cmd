@echo off
setlocal

set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%VSWHERE%" (
  echo ERROR: Visual Studio Installer vswhere.exe was not found.
  exit /b 1
)

for /f "usebackq tokens=*" %%i in (`"%VSWHERE%" -latest -products * -requires Microsoft.Component.MSBuild -property installationPath`) do set "VS_PATH=%%i"
if not defined VS_PATH (
  echo ERROR: Visual Studio with MSBuild was not found.
  exit /b 1
)

set "MSBUILD=%VS_PATH%\MSBuild\Current\Bin\MSBuild.exe"
set "VSTEST=%VS_PATH%\Common7\IDE\CommonExtensions\Microsoft\TestWindow\vstest.console.exe"

"%MSBUILD%" AgentSessionTracker.sln /t:Rebuild /p:Configuration=Debug /p:Platform="Any CPU" /nologo
if errorlevel 1 exit /b %errorlevel%

"%VSTEST%" AgentSessionTracker.Tests\bin\Debug\AgentSessionTracker.Tests.dll /Platform:x86 /InIsolation /Logger:Console;Verbosity=minimal
if errorlevel 1 exit /b %errorlevel%

echo Verification passed.
exit /b 0
