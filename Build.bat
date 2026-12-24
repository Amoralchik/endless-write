@echo off
rem Builds EndlessWrite.exe with the C# compiler that ships with Windows. Nothing to install.
setlocal
set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
set "HERE=%~dp0"
rem Opened from inside the zip, Windows unpacks this file alone.
if not exist "%HERE%src\App.cs" (
  echo The source is missing. Unpack all of the zip into a folder first, then open Build.bat there.
  if not "%~1"=="--quiet" pause
  exit /b 1
)
"%FW%\csc.exe" -nologo -codepage:65001 -optimize -target:winexe -platform:x64 -out:"%HERE%EndlessWrite.new.exe" ^
  -win32manifest:"%HERE%src\app.manifest" -resource:"%HERE%src\SettingsWindow.xaml",SettingsWindow.xaml ^
  -resource:"%HERE%src\Styles.xaml",Styles.xaml -resource:"%HERE%src\Rewriter.xaml",Rewriter.xaml -resource:"%HERE%src\Checker.xaml",Checker.xaml ^
  -resource:"%HERE%CHANGELOG.md",CHANGELOG.md -resource:"%HERE%LICENSE",LICENSE ^
  "@%HERE%src\references.rsp" -lib:"%FW%\WPF" "%HERE%src\*.cs"
if errorlevel 1 (
  echo Build failed.
  if not "%~1"=="--quiet" pause
  exit /b 1
)
rem A running copy cannot be overwritten, but it can be moved aside.
del "%HERE%EndlessWrite.old.exe" >nul 2>&1
if exist "%HERE%EndlessWrite.exe" move /y "%HERE%EndlessWrite.exe" "%HERE%EndlessWrite.old.exe" >nul
move /y "%HERE%EndlessWrite.new.exe" "%HERE%EndlessWrite.exe" >nul || exit /b 1
del "%HERE%EndlessWrite.old.exe" >nul 2>&1
echo Built EndlessWrite.exe
if exist "%HERE%EndlessWrite.old.exe" echo Exit the running Endless Write and start it again to use the new version.
rem Keeps the window open after a double-click.
if not "%~1"=="--quiet" pause
exit /b 0
