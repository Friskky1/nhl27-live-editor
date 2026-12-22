@echo off
rem Builds NHL27LiveEditor.exe with the compiler that comes with Windows.
cd /d "%~dp0src"
set N=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
"%N%\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /unsafe /out:..\NHL27LiveEditor.exe /resource:ui.xaml,ui.xaml /r:%N%\WPF\PresentationFramework.dll /r:%N%\WPF\PresentationCore.dll /r:%N%\WPF\WindowsBase.dll /r:%N%\System.Xaml.dll App.cs Engine.cs Weights.cs Table.cs
