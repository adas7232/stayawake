@echo off
rem Builds StayAwake.exe using the C# compiler built into Windows (no installs needed).
cd /d "%~dp0"

set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
    echo Could not find the .NET compiler on this PC.
    pause
    exit /b 1
)

set ICON=
if exist "StayAwake.ico" set ICON=/win32icon:StayAwake.ico

"%CSC%" /nologo /target:winexe /optimize+ %ICON% /out:StayAwake.exe StayAwake.cs

if exist StayAwake.exe (
    echo.
    echo Done! StayAwake.exe is ready in this folder.
    echo Double-click StayAwake.exe to run it.
) else (
    echo.
    echo Build failed - see errors above.
)
pause
