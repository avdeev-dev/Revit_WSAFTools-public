@echo off
setlocal
set "RV=2024"
if exist "%~dp0revit_version.txt" set /p RV=<"%~dp0revit_version.txt"
set "DEST=%APPDATA%\Autodesk\Revit\Addins\%RV%"
taskkill /f /im VKiPT.Tasks.exe >nul 2>nul
del /q "%DEST%\WFAS_Tools.addin" 2>nul
rmdir /s /q "%DEST%\WFAS_Tools" 2>nul
if exist "%DEST%\WFAS_Tools" echo — áâì ä ©«®¢ § ­ïâ  Revit - ®­¨ ã¤ «ïâáï, ¥á«¨ § ¯ãáâ¨âì UNINSTALL.bat ¯®á«¥ § ªàëâ¨ï Revit.
echo « £¨­ "‚Š¨’ “â¨«¨âë" ã¤ «¥­ ¨§ Revit %RV%. ‚¥àá¨ï v1 ClearHeightChecker, ¥á«¨ ãáâ ­®¢«¥­ , ­¥ § âà®­ãâ .
pause
