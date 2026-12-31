@echo off
setlocal
rem   build.cmd          one standalone Keris-Studio.exe
rem   build.cmd small    smaller exe that needs the .NET 11 Runtime
set "SC=true"
if /i "%~1"=="small" set "SC=false"
dotnet publish "%~dp0KerisStudio.csproj" -c Release -r win-x64 --self-contained %SC% -p:DebugType=none -o "%~dp0publish"
