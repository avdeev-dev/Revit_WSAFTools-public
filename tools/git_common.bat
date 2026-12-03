@echo off
rem Called by parent scripts; GIT_EXE stays in caller environment.
if /i "%~1"=="find" goto find
if /i "%~1"=="check" goto check
if /i "%~1"=="stage" goto stage
if /i "%~1"=="author" goto author
exit /b 1
:find
set "GIT_EXE="
set "GIT_URL=https://github.com/avdeev-dev/Revit_WSAFTools-public.git"
call :try "%~dp0..\cmd\git.exe"
if not defined GIT_EXE call :try "%~dp0..\MinGit\cmd\git.exe"
if not defined GIT_EXE call :try "%~dp0MinGit\cmd\git.exe"
if not defined GIT_EXE if defined MINGIT_DIR call :try "%MINGIT_DIR%\cmd\git.exe"
if not defined GIT_EXE for /f "delims=" %%G in ('where git.exe 2^>nul') do if not defined GIT_EXE call :try "%%G"
if not defined GIT_EXE echo Git не найден. Установите Git for Windows или распакуйте MinGit.
if not defined GIT_EXE exit /b 1
echo Git: "%GIT_EXE%"
"%GIT_EXE%" --version
exit /b %errorlevel%
:try
if not exist "%~1" exit /b 1
"%~1" --version >nul 2>nul
if errorlevel 1 exit /b 1
set "GIT_EXE=%~f1"
exit /b 0
:check
if not exist .git echo Нет локального репозитория. Используйте SETUP или CLONE.
if not exist .git exit /b 1
"%GIT_EXE%" status -sb
if errorlevel 1 goto unsafe
set "CURRENT_BRANCH="
for /f "delims=" %%B in ('call "%GIT_EXE%" branch --show-current') do set "CURRENT_BRANCH=%%B"
if not "%CURRENT_BRANCH%"=="main" echo Требуется ветка main.
if not "%CURRENT_BRANCH%"=="main" exit /b 1
set "REMOTE_URL="
for /f "delims=" %%R in ('call "%GIT_EXE%" remote get-url origin') do set "REMOTE_URL=%%R"
if not "%REMOTE_URL%"=="%GIT_URL%" echo origin не соответствует ожидаемому URL.
if not "%REMOTE_URL%"=="%GIT_URL%" exit /b 1
exit /b 0
:author
"%GIT_EXE%" var GIT_AUTHOR_IDENT >nul 2>nul
if not errorlevel 1 exit /b 0
echo Укажите имя и email автора в Git, затем повторите запуск:
echo   "%GIT_EXE%" config --local user.name "Your Name"
echo   "%GIT_EXE%" config --local user.email "your-email"
exit /b 1
:stage
if not exist config\github.template.ini exit /b 1
findstr /i /c:"token" config\github.template.ini >nul
if not errorlevel 1 goto secret
"%GIT_EXE%" add -A -- .gitignore BUILD_ALL.bat BUILD_Revit2024.bat BUILD_Revit2025.bat BUILD_Revit2026.bat BUILD_Revit2027.bat Directory.Build.props VERSION.txt README.md VKiPT_Utilities.addin VKiPT_Utilities_B.addin SETUP_GitHub.bat CLONE_GitHub.bat PUBLISH_GitHub.bat CHECK_ENVIRONMENT.bat src docs tools config/github.template.ini config/permissions.json
if errorlevel 1 exit /b 1
"%GIT_EXE%" diff --cached --name-status
if errorlevel 1 exit /b 1
echo Проверьте весь список, включая ранее подготовленные файлы. Не отправляйте ключи, токены и закрытые данные.
choice /c YN /d N /t 60 /m "Подтвердить содержимое коммита"
if errorlevel 2 exit /b 1
if not errorlevel 1 exit /b 1
exit /b 0

:unsafe
echo При dubious ownership используйте только конкретный safe.directory из сообщения Git, если каталог доверенный.
exit /b 1

:secret
echo Уберите поля token из общего шаблона.
exit /b 1
