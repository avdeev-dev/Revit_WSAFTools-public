@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
set "ROOT=%~dp0"
set "RV="
set "EXITCODE=1"
set "MOVED_PLUGIN=0"
if not exist "%ROOT%revit_version.txt" goto invalid
set /p RV=<"%ROOT%revit_version.txt"
if not "%RV%"=="2024" goto invalid
if not defined APPDATA goto invalid
if not defined LOCALAPPDATA goto invalid
set "PAYLOAD=%ROOT%MIGRATION_ALPHA_OPT_IN"
set "SOURCE_PLUGIN=%PAYLOAD%\VKiPT_Utilities"
set "DEST=%APPDATA%\Autodesk\Revit\Addins\%RV%"
set "GLOBAL=%PROGRAMDATA%\Autodesk\Revit\Addins\%RV%"
set "STORE=%LOCALAPPDATA%\WFAS\Update21\WFAS_Tools\%RV%"
set "LOCK=%DEST%\.WFAS_Tools_2024_install.lock"
set "STAGE="
if not exist "%PAYLOAD%\VKiPT_Utilities.addin" goto invalid
if not exist "%SOURCE_PLUGIN%\VKiPT.Utilities.Bootstrap.dll" goto invalid
if not exist "%SOURCE_PLUGIN%\seed.zip" goto invalid
if not exist "%SOURCE_PLUGIN%\seed-release.txt" goto invalid
if not exist "%SOURCE_PLUGIN%\seed-alpha.opt-in" goto invalid
if not exist "%ROOT%SHA256SUMS.txt" goto invalid
pushd "%ROOT%" || goto invalid
for %%F in ("INSTALL.bat" "README-RU.txt" "BUILD_INFO.txt" "revit_version.txt" "MIGRATION_ALPHA_OPT_IN\VKiPT_Utilities.addin" "MIGRATION_ALPHA_OPT_IN\VKiPT_Utilities\VKiPT.Utilities.Bootstrap.dll" "MIGRATION_ALPHA_OPT_IN\VKiPT_Utilities\seed.zip" "MIGRATION_ALPHA_OPT_IN\VKiPT_Utilities\seed-release.txt" "MIGRATION_ALPHA_OPT_IN\VKiPT_Utilities\seed-alpha.opt-in") do call :verify "%%~F" || goto bad_hash
popd
call :check_revit
if errorlevel 2 goto process_error
if errorlevel 1 goto revit_open
if exist "%STORE%" goto conflict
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
set "STAGE=%DEST%\.WFAS_Tools_Install_%RANDOM%_%RANDOM%"
mkdir "%STAGE%" 2>nul
if errorlevel 1 goto fail_locked
robocopy "%SOURCE_PLUGIN%" "%STAGE%\VKiPT_Utilities" /E /COPY:DAT /R:1 /W:1 /NFL /NDL /NJH /NJS /NP >nul
if errorlevel 8 goto fail_locked
copy /y "%PAYLOAD%\VKiPT_Utilities.addin" "%STAGE%\VKiPT_Utilities.addin" >nul
if errorlevel 1 goto fail_locked
call :check_revit
if errorlevel 2 goto fail_locked
if errorlevel 1 goto fail_locked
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
echo WFAS_Tools 4.7.9 Alpha установлен для Revit 2024.
echo Теперь запустите Revit 2024. При первом запуске Bootstrap проверит пакет и развернёт ядро автоматически.
echo Пакет установлен в профиль текущего пользователя; права администратора не требуются.
set "EXITCODE=0"
goto finish
:verify
if not exist "%ROOT%%~1" exit /b 1
set "EXPECTED="
for /f "usebackq tokens=1,* delims=|" %%H in ("%ROOT%SHA256SUMS.txt") do if /i "%%I"=="%~1" set "EXPECTED=%%H"
if not defined EXPECTED exit /b 1
set "HASH="
for /f "skip=1 delims=" %%H in ('certutil -hashfile "%ROOT%%~1" SHA256 2^>nul') do if not defined HASH set "HASH=%%H"
if not defined HASH exit /b 1
set "HASH=%HASH: =%"
if "%HASH:~63,1%"=="" exit /b 1
if not "%HASH:~64,1%"=="" exit /b 1
if /i not "%HASH%"=="%EXPECTED%" exit /b 1
exit /b 0
:check_revit
set "TASKFILE=%TEMP%\wfas_revit_%RANDOM%_%RANDOM%.txt"
tasklist /fi "imagename eq Revit.exe" /fo csv /nh >"%TASKFILE%" 2>nul
if errorlevel 1 (
  del /q "%TASKFILE%" 2>nul
  exit /b 2
)
find /i "Revit.exe" "%TASKFILE%" >nul
set "TASKRC=%ERRORLEVEL%"
del /q "%TASKFILE%" 2>nul
if "%TASKRC%"=="0" exit /b 1
exit /b 0
:bad_hash
popd
echo Ошибка: пакет повреждён или контрольные суммы не совпадают. Установка не выполнялась.
goto finish
:process_error
echo Не удалось проверить процессы Windows. Установка отменена.
goto finish
:revit_open
echo Закройте все окна Revit и повторно запустите INSTALL.bat.
goto finish
:conflict
echo Обнаружена существующая установка WFAS или отдельный прототип Command Strip.
echo Установщик не будет перезаписывать или удалять существующие файлы.
echo Обратитесь к администратору и приложите этот экран.
goto finish
:busy
echo Уже выполняется установка WFAS_Tools. Повторите позже.
goto finish
:fail_locked
if "%MOVED_PLUGIN%"=="1" if exist "%DEST%\VKiPT_Utilities\" rmdir /s /q "%DEST%\VKiPT_Utilities"
if defined STAGE if exist "%STAGE%\" rmdir /s /q "%STAGE%"
if exist "%LOCK%\" rmdir "%LOCK%" 2>nul
:install_failed
echo Установка не завершена. Файлы пакета не были активированы.
goto finish
:invalid
echo Ошибка: неполный пакет или пакет не для Revit 2024.
goto finish
:finish
if /i not "%~1"=="nopause" pause
exit /b %EXITCODE%
