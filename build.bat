@echo off
echo === Building FullscreenLauncher ===
dotnet publish -c Release -r win-x64 -p:PublishSingleFile=true -p:SelfContained=true
if %errorlevel% neq 0 (
    echo Build failed.
    pause
    exit /b
)
set SRC=bin\Release\net9.0-windows\win-x64\publish
set DEST=release
if not exist %DEST% mkdir %DEST%
copy "%SRC%\FullscreenLauncher.exe" "%DEST%\FullscreenLauncher.exe" /Y
echo.
echo ✅ Build complete! Output: %DEST%\FullscreenLauncher.exe
pause
