@echo off
dotnet publish "%~dp0src\DmmStudio" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o "%~dp0publish"
if errorlevel 1 exit /b %errorlevel%
for %%f in ("%~dp0publish\*.pdb") do if exist "%%~f" del "%%~f"
pause
