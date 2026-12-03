@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
set "ROOT=%~dp0"
set "RV="
if exist "%ROOT%revit_version.txt" set /p RV=<"%ROOT%revit_version.txt"
if not "%RV%"=="2024" if not "%RV%"=="2025" if not "%RV%"=="2026" if not "%RV%"=="2027" goto invalid
set "SRC=%ROOT%VKiPT_Utilities"
set "DEST=%APPDATA%\Autodesk\Revit\Addins\%RV%"
set "PD=%DEST%\VKiPT_Utilities"
set "STATE=%APPDATA%\VKiPT_Utilities"
set "BACK=%STATE%\backups\Revit%RV%"
set "LOCK=%BACK%\install.lock"
set "SNAP=%BACK%\snapshot_%RANDOM%_%RANDOM%"
set "LOG=%STATE%\update.log"
set "EXITCODE=1"
rem MetadataWorker migration requires Developer Center; never omit its files.
if exist "%SRC%\MetadataWorker" goto invalid
if exist "%PD%\MetadataWorker" goto invalid
if not exist "%ROOT%SHA256SUMS.txt" goto invalid
pushd "%ROOT%" || goto invalid
for %%F in ("VKiPT_Utilities\VKiPT.Utilities.Core.dll" "VKiPT_Utilities\VKiPT.Utilities.dll" "VKiPT_Utilities.addin" "VKiPT_Utilities_B.addin" "INSTALL.bat" "UNINSTALL.bat" "ROLLBACK.bat" "revit_version.txt") do (
    call :verify "%%~F"
    if errorlevel 1 goto bad_hash
)
if exist "VKiPT_Utilities\VKiPT.Utilities.Core.pdb" (
    call :verify "VKiPT_Utilities\VKiPT.Utilities.Core.pdb"
    if errorlevel 1 goto bad_hash
)
rem Public packages must not contain retired credentials/access configurations.
if exist "VKiPT_Utilities\github.ini" goto bad_hash
if exist "VKiPT_Utilities\permissions.json" goto bad_hash
findstr /i /l /c:"|VKiPT_Utilities\github.ini" /c:"|VKiPT_Utilities\permissions.json" /c:"|VKiPT_Utilities/github.ini" /c:"|VKiPT_Utilities/permissions.json" "SHA256SUMS.txt" >nul
if not errorlevel 1 goto bad_hash
if errorlevel 2 goto bad_hash
popd
:wait_revit
call :revit_open
if errorlevel 2 goto fail_before
if not errorlevel 1 goto wait_input
goto closed
:wait_input
echo Закройте ВСЕ окна Revit, сохранив модели. Установщик сам их не завершает.
choice /c YN /m "Проверить снова (Y) или отменить установку (N)"
if errorlevel 2 goto cancelled
goto wait_revit
:closed
if not exist "%BACK%" mkdir "%BACK%"
mkdir "%LOCK%" 2>nul
if errorlevel 1 goto busy
if not exist "%STATE%" mkdir "%STATE%"
>>"%LOG%" echo %DATE% %TIME% ^| Revit %RV% ^| Install started
mkdir "%SNAP%" || goto fail_locked
if exist "%PD%\" (
    mkdir "%SNAP%\plugin" || goto fail_locked
    robocopy "%PD%" "%SNAP%\plugin" /E /XJ /R:1 /W:1 /NFL /NDL /NJH /NJS /NP >nul
    if errorlevel 8 goto fail_locked
)
if exist "%DEST%\VKiPT_Utilities.addin" (
    copy /y "%DEST%\VKiPT_Utilities.addin" "%SNAP%\VKiPT_Utilities.addin" >nul || goto fail_locked
)
if not exist "%SNAP%\plugin\" if not exist "%SNAP%\VKiPT_Utilities.addin" >"%SNAP%\first_install.txt" echo 1
>"%SNAP%\complete.txt" echo %RV%
copy /y "%ROOT%ROLLBACK.bat" "%BACK%\ROLLBACK.bat" >nul || goto fail_locked
copy /y "%ROOT%revit_version.txt" "%BACK%\revit_version.txt" >nul || goto fail_locked
rem A complete snapshot must exist before touching installed files.
call :revit_open
if not errorlevel 1 goto fail_locked
if errorlevel 2 goto fail_locked
if not exist "%PD%" (
    mkdir "%PD%" || goto fail_restore
)
copy /y "%SRC%\VKiPT.Utilities.Core.dll" "%PD%\" >nul || goto fail_restore
copy /y "%SRC%\VKiPT.Utilities.dll" "%PD%\" >nul || goto fail_restore
if exist "%PD%\VKiPT.Utilities.Core.pdb" del /q "%PD%\VKiPT.Utilities.Core.pdb"
if exist "%PD%\VKiPT.Utilities.Core.pdb" goto fail_restore
if exist "%SRC%\VKiPT.Utilities.Core.pdb" (
    copy /y "%SRC%\VKiPT.Utilities.Core.pdb" "%PD%\" >nul || goto fail_restore
)
rem Existing local legacy configs are deliberately left untouched.
copy /y "%ROOT%revit_version.txt" "%PD%\" >nul || goto fail_restore
copy /y "%ROOT%VKiPT_Utilities.addin" "%DEST%\VKiPT_Utilities.addin" >nul || goto fail_restore
rem Leave the old alternate loader untouched; the active manifest now points to the main loader.
if exist "%SNAP%\first_install.txt" goto no_previous
>"%BACK%\previous.txt.new" echo "%SNAP%"
move /y "%BACK%\previous.txt.new" "%BACK%\previous.txt" >nul || goto fail_restore
goto previous_done
:no_previous
if exist "%BACK%\previous.txt" del /q "%BACK%\previous.txt"
:previous_done
>>"%LOG%" echo %DATE% %TIME% ^| Revit %RV% ^| Install completed ^| "%SNAP%"
rmdir "%LOCK%" 2>nul
echo Установка завершена. Запустите Revit %RV%.
echo Резервная копия: "%SNAP%"
echo Для возврата: "%BACK%\ROLLBACK.bat"
set "EXITCODE=0"
goto finish
:fail_restore
>>"%LOG%" echo %DATE% %TIME% ^| Revit %RV% ^| Install failed; restoring snapshot
call "%ROOT%ROLLBACK.bat" internal "%SNAP%" "%RV%"
if errorlevel 1 (
    echo ВНИМАНИЕ: автоматическое восстановление не удалось. Не запускайте Revit.
    echo Резервная копия: "%SNAP%"
) else echo Предыдущая установка восстановлена.
goto fail_locked
:fail_locked
>>"%LOG%" echo %DATE% %TIME% ^| Revit %RV% ^| Install failed
rmdir "%LOCK%" 2>nul
:fail_before
echo Установка не завершена. Проверьте журнал "%LOG%".
goto finish
:busy
echo Уже выполняется установка или откат. Если процесс аварийно завершился, проверьте резервные копии и удалите пустую папку "%LOCK%" вручную.
goto finish
:bad_hash
popd
:invalid
echo Ошибка: неполный, повреждённый или несовместимый пакет. Ничего не установлено.
goto finish
:cancelled
echo Установка отменена.
goto finish
:revit_open
rem 0 = open, 1 = closed, 2 = could not inspect processes
set "TASKFILE=%TEMP%\vkipt_tasks_%RANDOM%_%RANDOM%.txt"
tasklist /fi "imagename eq Revit.exe" /fo csv /nh >"%TASKFILE%" 2>nul
if errorlevel 1 (
    del /q "%TASKFILE%" 2>nul
    exit /b 2
)
find /i "Revit.exe" "%TASKFILE%" >nul
set "TASKRC=%ERRORLEVEL%"
del /q "%TASKFILE%" 2>nul
exit /b %TASKRC%
:verify
if not exist "%~1" exit /b 1
set "EXPECTED="
for /f "usebackq tokens=1,* delims=|" %%H in ("SHA256SUMS.txt") do if /i "%%I"=="%~1" set "EXPECTED=%%H"
if not defined EXPECTED exit /b 1
set "HASH="
for /f "skip=1 delims=" %%H in ('certutil -hashfile "%~1" SHA256 2^>nul') do if not defined HASH set "HASH=%%H"
if not defined HASH exit /b 1
set "HASH=%HASH: =%"
if "%HASH:~63,1%"=="" exit /b 1
if not "%HASH:~64,1%"=="" exit /b 1
if /i not "%HASH%"=="%EXPECTED%" exit /b 1
exit /b 0
:finish
if /i not "%~1"=="nopause" pause
exit /b %EXITCODE%
