@echo off
setlocal
set "NOPAUSE=0"
if /I "%~1"=="nopause" set "NOPAUSE=1"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo ERROR: .NET Framework 4.x csc.exe not found at %CSC%
    if "%NOPAUSE%"=="0" pause
    exit /b 1
)

echo Building HFQueueManager.exe (AnyCPU, .NET 4.x)...
"%CSC%" /nologo /target:winexe /platform:anycpu /codepage:65001 /optimize+ /debug:pdbonly /warn:4 ^
    /win32manifest:"%~dp0app.manifest" ^
    /r:System.dll ^
    /r:System.Core.dll ^
    /r:System.Drawing.dll ^
    /r:System.Security.dll ^
    /r:System.Web.Extensions.dll ^
    /r:System.Windows.Forms.dll ^
    /out:"%~dp0HFQueueManager.exe" ^
    "%~dp0HFQueueManager.cs"

if errorlevel 1 (
    echo.
    echo BUILD FAILED. Check the compiler output above.
    if "%NOPAUSE%"=="0" pause
    exit /b 1
)

if not exist "%~dp0HFQueueManager.exe.config" (
    echo WARNING: HFQueueManager.exe.config not found next to exe; long-path switches will not load.
)

echo.
echo BUILD SUCCEEDED: %~dp0HFQueueManager.exe
if "%NOPAUSE%"=="0" pause
