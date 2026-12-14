@echo off
set "PUB=%CD%\publish"
set "OUT=%CD%\installer-out"
if not exist "%OUT%" mkdir "%OUT%"
"C:\Program Files (x86)\Inno Setup 6\ISCC.exe" /DMyAppVersion=1.14 "/DMyPublishDir=%PUB%" "/DMyOutputDir=%OUT%" "installer\installer.iss"
