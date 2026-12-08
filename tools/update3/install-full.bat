@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
set "ROOT=%~dp0"
set "RV="
set "EXITCODE=1"
set "MOVED_PLUGIN=0"
set "STAGE_CREATED=0"
if not defined APPDATA goto invalid
if not defined LOCALAPPDATA goto invalid
if not defined PROGRAMDATA goto invalid
if not exist "%ROOT%revit_version.txt" goto invalid
set /p RV=<"%ROOT%revit_version.txt"
if not "%RV%"=="2024" if not "%RV%"=="2025" if not "%RV%"=="2026" if not "%RV%"=="2027" goto invalid
set "PAYLOAD=%ROOT%PAYLOAD"
set "SOURCE_PLUGIN=%PAYLOAD%\VKiPT_Utilities"
set "DEST=%APPDATA%\Autodesk\Revit\Addins\%RV%"
set "GLOBAL=%PROGRAMDATA%\Autodesk\Revit\Addins\%RV%"
set "STORE=%LOCALAPPDATA%\WFAS\Update3\WFAS_Tools\%RV%"
set "LEGACY_STORE=%LOCALAPPDATA%\WFAS\Update21\WFAS_Tools\%RV%"
set "LOCK=%DEST%\.WFAS_Tools_Update3_%RV%.lock"
set "STAGE="
if not exist "%PAYLOAD%\VKiPT_Utilities.addin" goto invalid
if not exist "%SOURCE_PLUGIN%\VKiPT.Utilities.Bootstrap.Update3.dll" goto invalid
if not exist "%SOURCE_PLUGIN%\seed.zip" goto invalid
if not exist "%SOURCE_PLUGIN%\seed-release.txt" goto invalid
if not exist "%ROOT%SHA256SUMS.txt" goto invalid
pushd "%ROOT%" || goto invalid
for %%F in ("INSTALL.bat" "README-RU.txt" "BUILD_INFO.txt" "revit_version.txt" "PAYLOAD\VKiPT_Utilities.addin" "PAYLOAD\VKiPT_Utilities\VKiPT.Utilities.Bootstrap.Update3.dll" "PAYLOAD\VKiPT_Utilities\seed.zip" "PAYLOAD\VKiPT_Utilities\seed-release.txt") do call :verify "%%~F" || goto bad_hash
popd
call :check_revit
if errorlevel 2 goto process_error
if not errorlevel 1 goto revit_open
if exist "%STORE%" goto conflict
if exist "%LEGACY_STORE%" goto conflict
if exist "%DEST%\VKiPT_Utilities.addin" goto conflict
if exist "%DEST%\VKiPT_Utilities_B.addin" goto conflict
if exist "%DEST%\VKiPT_Utilities\" goto conflict
if exist "%GLOBAL%\VKiPT_Utilities.addin" goto conflict
if exist "%GLOBAL%\VKiPT_Utilities_B.addin" goto conflict
if exist "%GLOBAL%\VKiPT_Utilities\" goto conflict
if exist "%DEST%\WFAS.CommandStrip.addin" goto conflict
if exist "%DEST%\WFAS.CommandStrip.dll" goto conflict
if exist "%GLOBAL%\WFAS.CommandStrip.addin" goto conflict
if exist "%GLOBAL%\WFAS.CommandStrip.dll" goto conflict
if not exist "%DEST%\" mkdir "%DEST%" 2>nul
if not exist "%DEST%\" goto install_failed
mkdir "%LOCK%" 2>nul
if errorlevel 1 goto busy
set "STAGE=%DEST%\.WFAS_Tools_Update3_Install_%RANDOM%_%RANDOM%"
if exist "%STAGE%\" goto fail_locked
mkdir "%STAGE%" 2>nul
if errorlevel 1 goto fail_locked
set "STAGE_CREATED=1"
mkdir "%STAGE%\VKiPT_Utilities" 2>nul
if errorlevel 1 goto fail_locked
for %%F in ("VKiPT.Utilities.Bootstrap.Update3.dll" "seed.zip" "seed-release.txt") do (
  copy /b /y "%SOURCE_PLUGIN%\%%~F" "%STAGE%\VKiPT_Utilities\%%~F" >nul
  if errorlevel 1 goto fail_locked
  call :verify "PAYLOAD\VKiPT_Utilities\%%~F" "%STAGE%\VKiPT_Utilities\%%~F" || goto fail_locked
)
copy /y "%PAYLOAD%\VKiPT_Utilities.addin" "%STAGE%\VKiPT_Utilities.addin" >nul
if errorlevel 1 goto fail_locked
call :verify "PAYLOAD\VKiPT_Utilities.addin" "%STAGE%\VKiPT_Utilities.addin" || goto fail_locked
call :check_revit
if errorlevel 2 goto fail_locked
if not errorlevel 1 goto fail_locked
if exist "%DEST%\VKiPT_Utilities.addin" goto fail_locked
if exist "%DEST%\VKiPT_Utilities\" goto fail_locked
move "%STAGE%\VKiPT_Utilities" "%DEST%\VKiPT_Utilities" >nul
if errorlevel 1 goto fail_locked
set "MOVED_PLUGIN=1"
move "%STAGE%\VKiPT_Utilities.addin" "%DEST%\VKiPT_Utilities.addin" >nul
if errorlevel 1 goto fail_locked
rmdir /s /q "%STAGE%" 2>nul
rmdir "%LOCK%" 2>nul
echo.
echo WFAS_Tools 4.7.9 Update 3 pilot installed for Revit %RV%.
echo Start Revit %RV% to seed the verified Loader/Core package into the local Update3 store.
echo No administrator rights, PowerShell, Git or .NET SDK are required on the employee PC.
echo This pilot is not approved for employee rollout.
set "EXITCODE=0"
goto finish
:verify
set "VERIFY_PATH=%ROOT%%~1"
if not "%~2"=="" set "VERIFY_PATH=%~2"
if not exist "%VERIFY_PATH%" exit /b 1
set "EXPECTED="
for /f "usebackq tokens=1,* delims=|" %%H in ("%ROOT%SHA256SUMS.txt") do if /i "%%I"=="%~1" set "EXPECTED=%%H"
if not defined EXPECTED exit /b 1
set "HASH="
for /f "skip=1 delims=" %%H in ('certutil -hashfile "%VERIFY_PATH%" SHA256 2^>nul') do if not defined HASH set "HASH=%%H"
if not defined HASH exit /b 1
set "HASH=%HASH: =%"
if "%HASH:~63,1%"=="" exit /b 1
if not "%HASH:~64,1%"=="" exit /b 1
if /i not "%HASH%"=="%EXPECTED%" exit /b 1
exit /b 0
:check_revit
set "TASKFILE=%TEMP%\wfas_update3_revit_%RANDOM%_%RANDOM%.txt"
tasklist /fi "imagename eq Revit.exe" /fo csv /nh >"%TASKFILE%" 2>nul
if errorlevel 1 (
  del /q "%TASKFILE%" 2>nul
  exit /b 2
)
find /i "Revit.exe" "%TASKFILE%" >nul
set "TASKRC=%ERRORLEVEL%"
del /q "%TASKFILE%" 2>nul
exit /b %TASKRC%
:bad_hash
popd
echo Package integrity check failed. Nothing was installed.
goto finish
:process_error
echo Could not inspect Windows processes. Installation cancelled.
goto finish
:revit_open
echo Close all Revit processes and run INSTALL.bat again.
goto finish
:conflict
echo An existing WFAS install, legacy Update2 store, global install, or Command Strip prototype was found.
echo This first-install BAT will not overwrite or remove existing files.
echo Contact the administrator before migrating an existing installation.
goto finish
:busy
echo Another WFAS installation is in progress. Try again later.
goto finish
:fail_locked
if "%MOVED_PLUGIN%"=="1" if exist "%DEST%\VKiPT_Utilities\" rmdir /s /q "%DEST%\VKiPT_Utilities"
if "%STAGE_CREATED%"=="1" if defined STAGE if exist "%STAGE%\" rmdir /s /q "%STAGE%"
if exist "%LOCK%\" rmdir "%LOCK%" 2>nul
:install_failed
echo Installation did not complete. The Revit manifest was not activated.
goto finish
:invalid
echo Invalid or incomplete Update3 installer package.
goto finish
:finish
if /i not "%~1"=="nopause" pause
exit /b %EXITCODE%
