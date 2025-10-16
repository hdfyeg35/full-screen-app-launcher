# FullscreenLauncher

A super-lightweight, fullscreen app launcher for Steam Deck Windows / Xbox Fullscreen Experience.

## Features
- Fullscreen, borderless, stays open in background  
- Centered grid, vertical-only scroll  
- Per-app icons or auto-extracted from `.exe` / `.lnk`  
- Per-app `showArrow` to control Windows shortcut overlay  
- JSON5 config with optional `background` color  
- Arrow keys + Enter; controller works via keyboard mapping

## Build
- Requires .NET SDK 9 (works with 8 too)

```powershell
.\build.bat
```

## autostart
Place toggle-autostart.ps1 inside folder with FullscreenLauncer.exe, right click and "Run with PowerShell". Script will print the current status and ask for amin.

To unregister autostart rerun the script (can be from any dir).

## Disclaimer
This project’s documentation and setup scripts were created with assistance from **AI (OpenAI ChatGPT, model GPT-5)**.  
All code has been reviewed and tested manually, but please use at your own risk.
