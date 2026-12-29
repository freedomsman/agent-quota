@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "TRAY_COMPILER=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%TRAY_COMPILER%" set "TRAY_COMPILER=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%TRAY_COMPILER%" (
    echo The .NET Framework 4.8 compiler was not found.
    popd
    exit /b 1
)
"%TRAY_COMPILER%" /nologo /utf8output /platform:anycpu /target:winexe /optimize+ /codepage:65001 /out:AgentQuotaTray.exe /win32icon:tray\AgentQuota.ico /reference:System.Net.Http.dll /reference:System.Web.Extensions.dll tray\Backend.cs tray\Tray.cs tray\TrayTheme.cs tray\TrayLanguage.cs tray\WindowsDesktop.cs
set "TRAY_BUILD_RESULT=%ERRORLEVEL%"
if "%TRAY_BUILD_RESULT%"=="0" echo Built AgentQuotaTray.exe
popd
exit /b %TRAY_BUILD_RESULT%
