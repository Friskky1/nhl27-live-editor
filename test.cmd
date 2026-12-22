@echo off
rem Tests the edit and undo code on copies, not on the game itself.
cd /d "%~dp0src"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /unsafe /out:"%TEMP%\nhl27selftest.exe" SelfTest.cs Engine.cs Weights.cs && "%TEMP%\nhl27selftest.exe"
