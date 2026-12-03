@echo off
chcp 65001 >nul
setlocal EnableExtensions DisableDelayedExpansion
cd /d "%~dp0" || goto fail
call "%~dp0tools\git_common.bat" find
if errorlevel 1 goto fail

echo --- GitHub (чтение репозитория)
"%GIT_EXE%" ls-remote "%GIT_URL%" HEAD
if errorlevel 1 echo Нет доступа к репозиторию или требуется авторизация.
echo --- Локальный репозиторий
if exist .git "%GIT_EXE%" status -sb
echo --- GitHub CLI
where gh.exe 2>nul
if not errorlevel 1 gh auth status
echo --- .NET SDK
where dotnet.exe 2>nul
if not errorlevel 1 dotnet --list-sdks
echo --- Версия проекта
if exist VERSION.txt type VERSION.txt
echo Диагностика завершена. Отсутствие SDK не мешает публикации исходников.
goto done

:fail
echo ERROR: операция остановлена. Проверьте сообщения выше.
pause
exit /b 1
:done
pause
exit /b 0
