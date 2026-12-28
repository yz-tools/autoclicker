@echo off
rem Builds EncoreAutoClicker.exe with the C# compiler that is already part of Windows.
cd /d "%~dp0"
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
"%FW%\csc.exe" /nologo /target:winexe /optimize+ /warn:4 /out:..\EncoreAutoClicker.exe /win32icon:app.ico /win32manifest:app.manifest ^
  /resource:Window.xaml,Window.xaml /lib:"%FW%\WPF" ^
  /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll ^
  Native.cs Targets.cs Runner.cs Recording.cs Recorder.cs Settings.cs App.cs RecordTab.cs
if errorlevel 1 exit /b 1
echo Done: EncoreAutoClicker.exe
