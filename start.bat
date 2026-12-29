@echo off
title LeaveFlow — Annual Leave Management System
cd /d "%~dp0"
echo Starting LeaveFlow on http://localhost:5080 ...
start "" cmd /c "timeout /t 3 /nobreak >nul && start http://localhost:5080"
dotnet run --launch-profile LeaveFlow
pause
