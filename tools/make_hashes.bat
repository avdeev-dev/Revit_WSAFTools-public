@echo off
setlocal EnableExtensions DisableDelayedExpansion
pushd "%~1" || exit /b 1
if exist SHA256SUMS.txt del /q SHA256SUMS.txt
if exist "VKiPT_Utilities\github.ini" goto fail
if exist "VKiPT_Utilities\permissions.json" goto fail
for %%F in ("VKiPT_Utilities\VKiPT.Utilities.Core.dll" "VKiPT_Utilities\VKiPT.Utilities.dll" "VKiPT_Utilities.addin" "VKiPT_Utilities_B.addin" "INSTALL.bat" "UNINSTALL.bat" "ROLLBACK.bat" "revit_version.txt") do (
    call :hash "%%~F"
    if errorlevel 1 goto fail
)
if exist "VKiPT_Utilities\VKiPT.Utilities.Core.pdb" (
    call :hash "VKiPT_Utilities\VKiPT.Utilities.Core.pdb"
    if errorlevel 1 goto fail
)
popd
exit /b 0
:hash
if not exist "%~1" exit /b 1
set "HASH="
for /f "skip=1 delims=" %%H in ('certutil -hashfile "%~1" SHA256 2^>nul') do if not defined HASH set "HASH=%%H"
if not defined HASH exit /b 1
set "HASH=%HASH: =%"
if "%HASH:~63,1%"=="" exit /b 1
if not "%HASH:~64,1%"=="" exit /b 1
echo(%HASH%| findstr /r /x /i "[0-9a-f][0-9a-f]*" >nul
if errorlevel 1 exit /b 1
>>SHA256SUMS.txt echo %HASH%^|%~1
exit /b 0
:fail
if exist SHA256SUMS.txt del /q SHA256SUMS.txt
popd
exit /b 1
