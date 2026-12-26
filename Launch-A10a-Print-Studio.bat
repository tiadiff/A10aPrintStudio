@echo off
setlocal
set "EXE=%~dp0bin\Release\net8.0-windows10.0.19041.0\A10aPrintStudio.exe"
if not exist "%EXE%" (
    echo Building A10aPrintStudio in Release mode...
    dotnet build "%~dp0A10aPrintStudio.csproj" -c Release
    if errorlevel 1 (
        pause
        exit /b 1
    )
)
start "" "%EXE%" %*
