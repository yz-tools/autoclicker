@echo off
rem Builds and runs all tests, about two minutes. Do not touch the mouse or keyboard meanwhile.
rem They run one after the other because they all need the mouse.
cd /d "%~dp0"
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
set OUT=%TEMP%\autoclicker-tests
if not exist "%OUT%" mkdir "%OUT%"
set SRC=..\source\Native.cs ..\source\Targets.cs ..\source\Runner.cs ..\source\Recording.cs ..\source\Recorder.cs Pad.cs
"%FW%\csc.exe" /nologo /out:"%OUT%\engine.exe" %SRC% EngineTests.cs || exit /b 1
"%FW%\csc.exe" /nologo /out:"%OUT%\app.exe" /lib:"%FW%\WPF" /r:UIAutomationClient.dll /r:UIAutomationTypes.dll /r:WindowsBase.dll %SRC% AppTests.cs RecordTests.cs NeighbourTests.cs || exit /b 1
echo class Nothing { } > "%OUT%\empty.cs"
"%FW%\csc.exe" /nologo /target:library /platform:x64 /out:"%OUT%\empty.dll" "%OUT%\empty.cs" || exit /b 1
"%OUT%\engine.exe" || exit /b 1
"%OUT%\app.exe" "%~dp0..\EncoreAutoClicker.exe" "%OUT%" click || exit /b 1
"%OUT%\app.exe" "%~dp0..\EncoreAutoClicker.exe" "%OUT%" record || exit /b 1
"%OUT%\app.exe" "%~dp0..\EncoreAutoClicker.exe" "%OUT%" neighbours || exit /b 1
