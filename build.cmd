@echo off
dotnet publish "%~dp0src\DmmStudio" -c Release -r win-x64 --self-contained false -o "%~dp0publish"
pause
