@echo off
setlocal DisableDelayedExpansion

python -c "import sys; sys.exit(sys.version_info < (3, 9))" >nul 2>nul
if errorlevel 1 goto try_py
python "%~dp0Tools\Backup-Project.py" %*
goto finished

:try_py
py -3 -c "import sys; sys.exit(sys.version_info < (3, 9))" >nul 2>nul
if errorlevel 1 goto missing_python
py -3 "%~dp0Tools\Backup-Project.py" %*
goto finished

:missing_python
echo Python 3.9 or newer is required. Install Python and run this file again.
set "backupExitCode=1"
goto close

:finished
set "backupExitCode=%errorlevel%"

:close
if "%~1"=="" pause
exit /b %backupExitCode%
