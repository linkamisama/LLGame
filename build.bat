@echo off
setlocal enabledelayedexpansion
rem 定位 MinGW-w64 工具链：优先用已解压的稳定目录，再退回 winget 安装目录
set "MINGW_BIN=%LOCALAPPDATA%\LLGameToolchain\mingw64\bin"
if not exist "%MINGW_BIN%\g++.exe" (
    set "MINGW_BIN="
    for /d %%D in ("%LOCALAPPDATA%\Microsoft\WinGet\Packages\BrechtSanders.WinLibs.POSIX.UCRT_*") do (
        if exist "%%D\mingw64\bin\g++.exe" set "MINGW_BIN=%%D\mingw64\bin"
    )
)
if not defined MINGW_BIN (
    echo [ERROR] MinGW-w64 toolchain not found.
    echo Expected: %LOCALAPPDATA%\LLGameToolchain\mingw64\bin\g++.exe
    exit /b 1
)
set "PATH=%MINGW_BIN%;%PATH%"
rem WinLibs 的 cmake 需要显式指定 CMAKE_ROOT
set "CMAKE_ROOT=%MINGW_BIN%\..\share\cmake-4.4"
echo [INFO] Toolchain: %MINGW_BIN%

cmake -S server -B server\build -G "MinGW Makefiles" -DCMAKE_BUILD_TYPE=Debug
if errorlevel 1 exit /b 1
cmake --build server\build -j 4
if errorlevel 1 exit /b 1
echo [OK] Build finished: server\build\game_server.exe
