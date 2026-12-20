@echo off
REM Starts the Nexus web front end (localhost:5099) and opens it in your browser.
REM Detection, art harvesting and launching happen in the native Nexus.Web process.
cd /d "%~dp0"
if not exist "publish-web\Nexus.Web.exe" (
  echo publish-web\Nexus.Web.exe not found. Run first:
  echo   dotnet publish Nexus.Web\Nexus.Web.csproj -c Release -o publish-web
  pause
  exit /b 1
)
start "Nexus Web" /min "publish-web\Nexus.Web.exe"
timeout /t 2 /nobreak >nul
start "" "http://localhost:5099"
