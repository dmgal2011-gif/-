@echo off
setlocal
rem RemoteDesk launcher: builds RemoteDesk.cs + Ui.cs into %LOCALAPPDATA%\RemoteDesk if needed, then starts it.
rem Pass "build" as the first argument to only build (no launch).
set "HERE=%~dp0"
set "SRC=%HERE%RemoteDesk.cs"
set "UI=%HERE%Ui.cs"
set "OUTDIR=%LOCALAPPDATA%\RemoteDesk"
set "EXE=%OUTDIR%\RemoteDesk.exe"
set "USED=%OUTDIR%\RemoteDesk.cs.used"
set "USED2=%OUTDIR%\Ui.cs.used"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
set "NEEDBUILD=0"
if not exist "%EXE%" set "NEEDBUILD=1"
if "%NEEDBUILD%"=="0" if not exist "%USED%" set "NEEDBUILD=1"
if "%NEEDBUILD%"=="0" if not exist "%USED2%" set "NEEDBUILD=1"
if "%NEEDBUILD%"=="0" (
  fc /b "%SRC%" "%USED%" >nul 2>&1
  if errorlevel 1 set "NEEDBUILD=1"
)
if "%NEEDBUILD%"=="0" (
  fc /b "%UI%" "%USED2%" >nul 2>&1
  if errorlevel 1 set "NEEDBUILD=1"
)
if "%NEEDBUILD%"=="1" (
  if not exist "%OUTDIR%" mkdir "%OUTDIR%"
  if not exist "%CSC%" (
    echo RemoteDesk: .NET Framework 4.x compiler ^(csc.exe^) not found.
    exit /b 1
  )
  "%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /out:"%EXE%" "%SRC%" "%UI%" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll >"%OUTDIR%\build.log" 2>&1
  if errorlevel 1 (
    echo RemoteDesk: build failed. Log: "%OUTDIR%\build.log"
    type "%OUTDIR%\build.log"
    echo If RemoteDesk is already running, exit it from the tray icon menu and run this file again.
    exit /b 1
  )
  copy /y "%SRC%" "%USED%" >nul
  copy /y "%UI%" "%USED2%" >nul
)
if /I "%~1"=="build" (
  echo RemoteDesk: build OK - "%EXE%"
  exit /b 0
)
start "" "%EXE%" %*
endlocal
