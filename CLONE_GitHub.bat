@echo off
chcp 65001 >nul
setlocal EnableExtensions DisableDelayedExpansion
cd /d "%~dp0" || goto fail
call "%~dp0tools\git_common.bat" find
if errorlevel 1 goto fail

echo Будет создана соседняя папка VKiPT_Utilities_Git.
echo %GIT_URL%
for %%D in ("%~dp0..\VKiPT_Utilities_Git") do set "DEST=%%~fD"
echo "%DEST%"
if exist "%DEST%" echo Папка уже существует. Ничего не перезаписывается.
if exist "%DEST%" goto fail
choice /c YN /m "Клонировать"
if errorlevel 2 goto fail
if not errorlevel 1 goto fail
"%GIT_EXE%" clone --branch main "%GIT_URL%" "%DEST%"
if errorlevel 1 goto fail
echo Готово. Откройте новую папку. При необходимости разместите MinGit отдельно или задайте MINGIT_DIR.
goto done

:fail
echo ERROR: операция остановлена. Проверьте сообщения выше.
pause
exit /b 1
:done
pause
exit /b 0
