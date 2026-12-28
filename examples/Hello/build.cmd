@echo off
rem Собирает модуль компилятором, который есть в каждой Windows. Нужен BlazeButtons.exe: укажите путь к его папке.
rem Пример: build.cmd C:\BlazeButtons
if "%~1"=="" (echo Specify the folder with BlazeButtons.exe & exit /b 1)
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:library /platform:x64 /codepage:65001 /r:"%~1\BlazeButtons.exe" /out:"%~1\modules\Hello.dll" "%~dp0Hello.cs"
