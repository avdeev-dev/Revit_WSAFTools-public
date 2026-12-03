@echo off
setlocal
set "RV=2024"
if exist "%~dp0revit_version.txt" set /p RV=<"%~dp0revit_version.txt"
set "DEST=%APPDATA%\Autodesk\Revit\Addins\%RV%"
taskkill /f /im VKiPT.Tasks.exe >nul 2>nul
del /q "%DEST%\VKiPT_Utilities.addin" 2>nul
rmdir /s /q "%DEST%\VKiPT_Utilities" 2>nul
if exist "%DEST%\VKiPT_Utilities" echo Часть файлов занята Revit - они удалятся, если запустить UNINSTALL.bat после закрытия Revit.
echo Плагин "ВКиПТ Утилиты" удален из Revit %RV%. Версия v1 ClearHeightChecker, если установлена, не затронута.
pause
