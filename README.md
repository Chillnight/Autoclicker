# Autoclicker

Autoclicker repeats mouse clicks or a key press on Windows. Pick an output, set a fixed or random interval, and use a hotkey to start or stop it.

## Download

Get the [latest release](https://github.com/Chillnight/Autoclicker/releases/latest) for Windows x64. Both downloads include the .NET runtime.

- **Installer:** Run the setup EXE to add Autoclicker to your Start menu. It installs for your account and offers an optional desktop shortcut.
- **Portable:** Extract the ZIP and open `Autoclicker.exe`. Keep the files in the extracted folder together.

## Use it

Choose a mouse button or **Keyboard key** under **Output**. Clicks follow the cursor. Key presses go to the app that has focus. Set the interval, or turn on **Random interval** and enter a minimum and maximum in milliseconds.

| Default key | Action |
| --- | --- |
| F6 | Start or stop |
| F7 | Start |
| F8 | Stop |
| F9 | Click or press once |

You can change those shortcuts in **Hotkeys**. Very short intervals depend on Windows timer resolution. Windows can block synthetic input to an app running with higher privileges.

## Updates and settings

Select **Check for updates** to check GitHub. If a newer release is available, **Open release** takes you to the downloads. Run the new installer over the existing installation, or extract the new portable ZIP into a fresh folder.

Settings live in `%LOCALAPPDATA%\Autoclicker\settings.json`. Setup and uninstall leave them in place. The app contacts GitHub only when you check for an update. It has no telemetry.

## Build

Use the .NET 10 SDK on Windows. The packaging script also needs [Inno Setup 7](https://jrsoftware.org/inno-setup/downloads).

```powershell
.\scripts\Build.ps1
.\scripts\Package.ps1 -CompilerPath 'C:\path\to\ISCC.exe'
.\scripts\Test.ps1
```

The packages and SHA-256 checksums go into `artifacts\release-<version>`. Add `-IncludeNative` to the test command to exercise Windows hotkey registration on an interactive desktop.
