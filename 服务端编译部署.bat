@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0"

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0server\deploy_server.ps1" %*
set "EXIT_CODE=%ERRORLEVEL%"

echo.
if not "%EXIT_CODE%"=="0" (
    echo [失败] 部署未完成，请查看上面的错误信息。
) else (
    echo [完成] 服务端已编译并部署。
)
pause
exit /b %EXIT_CODE%
