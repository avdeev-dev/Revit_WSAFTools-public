@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
set "RV="
set "SNAP="
set "INTERNAL=0"
if /i "%~1"=="internal" (
    set "INTERNAL=1"
    set "SNAP=%~2"
    set "RV=%~3"
)
if not defined RV if exist "%~dp0revit_version.txt" set /p RV=<"%~dp0revit_version.txt"
if not "%RV%"=="2024" if not "%RV%"=="2025" if not "%RV%"=="2026" if not "%RV%"=="2027" goto fail
set "STATE=%APPDATA%\VKiPT_Utilities"
set "BACK=%STATE%\backups\Revit%RV%"
set "DEST=%APPDATA%\Autodesk\Revit\Addins\%RV%"
set "PD=%DEST%\VKiPT_Utilities"
set "LOCK=%BACK%\install.lock"
if not defined SNAP if exist "%BACK%\previous.txt" set /p SNAP=<"%BACK%\previous.txt"
if not defined SNAP goto fail
set "SNAP=%SNAP:"=%"
if not exist "%SNAP%\complete.txt" goto fail
rem Legacy restore must not replace or discard an isolated worker.
if exist "%PD%\MetadataWorker" goto fail
if exist "%SNAP%\plugin\MetadataWorker" goto fail
if "%INTERNAL%"=="0" if exist "%SNAP%\first_install.txt" goto fail
set "CHECK="
set /p CHECK=<"%SNAP%\complete.txt"
if not "%CHECK%"=="%RV%" goto fail
:wait_revit
set "TASKFILE=%TEMP%\vkipt_tasks_%RANDOM%_%RANDOM%.txt"
tasklist /fi "imagename eq Revit.exe" /fo csv /nh >"%TASKFILE%" 2>nul
if errorlevel 1 goto fail_task
find /i "Revit.exe" "%TASKFILE%" >nul
set "TASKRC=%ERRORLEVEL%"
del /q "%TASKFILE%" 2>nul
if "%TASKRC%"=="1" goto revit_closed
if "%INTERNAL%"=="1" goto fail
if not "%TASKRC%"=="0" goto fail
echo Закройте ВСЕ окна Revit, сохранив модели.
choice /c YN /m "Проверить снова (Y) или отменить откат (N)"
if errorlevel 2 exit /b 1
goto wait_revit
:revit_closed
if "%INTERNAL%"=="1" goto restore
echo Восстановить предыдущую установку Revit %RV%? Личные настройки пользователя не меняются.
choice /c YN /m "Восстановить"
if errorlevel 2 exit /b 1
mkdir "%LOCK%" 2>nul
if errorlevel 1 goto fail
call "%~f0" internal "%SNAP%" "%RV%"
set "RC=%ERRORLEVEL%"
rmdir "%LOCK%" 2>nul
if "%RC%"=="0" (echo Предыдущая версия восстановлена.) else echo Откат не завершён. Не запускайте Revit.
pause
exit /b %RC%
:restore
if exist "%SNAP%\plugin\" (
    if not exist "%PD%" mkdir "%PD%"
    robocopy "%SNAP%\plugin" "%PD%" /MIR /XJ /R:1 /W:1 /NFL /NDL /NJH /NJS /NP >nul
    if errorlevel 8 goto fail
) else (
    rem First installation: only remove files created by our installer.
    for %%F in (VKiPT.Utilities.Core.dll VKiPT.Utilities.dll VKiPT.Utilities.Core.pdb revit_version.txt ROLLBACK.bat) do if exist "%PD%\%%F" del /q "%PD%\%%F"
)
if exist "%SNAP%\VKiPT_Utilities.addin" (
    copy /y "%SNAP%\VKiPT_Utilities.addin" "%DEST%\VKiPT_Utilities.addin" >nul || goto fail
) else if exist "%DEST%\VKiPT_Utilities.addin" (
    del /q "%DEST%\VKiPT_Utilities.addin" || goto fail
)
>>"%STATE%\update.log" echo %DATE% %TIME% ^| Revit %RV% ^| Rollback completed
exit /b 0
:unlock_fail
rmdir "%LOCK%" 2>nul
goto fail
:fail_task
del /q "%TASKFILE%" 2>nul
echo Закройте все окна Revit перед откатом.
:fail
echo Ошибка отката: резервная копия не найдена, Revit открыт или файл занят.
if "%INTERNAL%"=="0" pause
exit /b 1
