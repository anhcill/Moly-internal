@echo off
setlocal
title MOLY Desktop - Watch - PRODUCTION API
cd /d "%~dp0InternalManagement.Desktop"
if errorlevel 1 exit /b 1
set "MOLY_API_BASE_URL=https://internal-management-api-production-6f08.up.railway.app/"

echo MOLY Desktop - Watch
echo Production API uses LIVE data. Ctrl+C to stop. Ctrl+R to restart.
if /i "%~1"=="--list" (
    dotnet watch --project InternalManagement.Desktop.csproj --non-interactive --list
    exit /b
)
if not "%~1"=="" set "MOLY_API_BASE_URL=%~1"
dotnet watch --project InternalManagement.Desktop.csproj --non-interactive run
if errorlevel 1 pause
