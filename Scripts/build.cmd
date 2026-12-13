@echo off
setlocal
where pwsh >nul 2>nul
if errorlevel 1 goto :nopwsh
rem On a line of its own, never inside ( ): a ) in an argument would end the block.
pwsh -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" %*
set "RC=%ERRORLEVEL%"
goto :wait
:nopwsh
echo This needs PowerShell 7: https://aka.ms/powershell
set "RC=1"
:wait
rem A failed build always waits for a key. A good one waits only when this file was started from
rem Explorer - a double click, whose window closes the moment it ends. Started from PowerShell, Git
rem Bash, an open Command Prompt, a task or a CI step it does not wait: the output stays on screen,
rem or nobody is there to press a key.
rem DIFFUSIONNEXUSSTUDIO_BUILD_PAUSE=never switches the wait off altogether, =always forces it. Spaces
rem are taken out first: "set DIFFUSIONNEXUSSTUDIO_BUILD_PAUSE=never && build.cmd" stores "never ".
set "MODE="
if defined DIFFUSIONNEXUSSTUDIO_BUILD_PAUSE set "MODE=%DIFFUSIONNEXUSSTUDIO_BUILD_PAUSE: =%"
set "WAIT="
if /i "%MODE%"=="never" goto :finish
if /i "%MODE%"=="always" set "WAIT=1"
if defined MODE if not defined WAIT echo DIFFUSIONNEXUSSTUDIO_BUILD_PAUSE is "%MODE%", which is neither never nor always - ignored.
if not "%RC%"=="0" set "WAIT=1"
if not defined WAIT pwsh -NoProfile -ExecutionPolicy Bypass -File "%~dp0_started-by-explorer.ps1" && set "WAIT=1"
rem Its own line, not pause's: pause prints in the Windows display language.
if defined WAIT (
    echo Press any key to continue . . .
    pause >nul
)
:finish
exit /b %RC%
