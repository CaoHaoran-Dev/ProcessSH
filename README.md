# ProcessSH

> A Windows port of RunProcess — a Spotlight-style command launcher with a system-native backdrop and system tray integration.

---

## Overview

ProcessSH is a lightweight Windows application that provides a quick command execution interface inspired by the Windows Run dialog. It combines the power of PowerShell 7 with a polished, modern interface that remains accessible from the system tray at all times.

**Version 2.1.0** — brings ProcessSH in line with RunProcess 3.6: session mode, workflows, error explanations, multiple windows and a Lite interface mode. Still no built-in auto-update and no remote execution.

---

## Features

- **Command Execution** – Execute any PowerShell command with real-time output display
- **ANSI Colors** – Full support for 8/16/256 colors and 24-bit truecolor. Output from `git status`, `Get-ChildItem`, `Select-String`, etc. is rendered with proper colors
- **Tab Completion** – Auto-complete workflows, aliases, command history, system commands, and file paths
- **Command History** – Navigate previous commands with ↑ / ↓, ranked by frecency (frequency × recency)
- **History Search** – Press `Ctrl+R` to fuzzy-search the entire history
- **Aliases** – Define short names like `gs` → `git status`; they appear first in completion
- **Workflows** – Store a multi-line script under a short name and run all of it by typing that name
- **Session Mode** – Optional persistent `pwsh` per window: `cd`, `$env:` and variables survive across commands
- **Error Explanations** – A plain-language hint is appended when a command fails (command not found, access denied, missing path, network, syntax, …)
- **Multiple Windows** – Every window is an independent session with its own executor and working directory
- **Interface Modes** – Classic (input + options + output) or Lite (borderless single line that grows only when there is output)
- **Custom Paths** – Add folders like `D:\Tools` or `%USERPROFILE%\bin`. Executables found there can be run by name, resolved via `PATHEXT`
- **Drag & Drop** – Drag files from Explorer to automatically populate file paths with proper escaping
- **Administrator Execution** – Execute commands with elevated privileges via a UAC prompt; `Ctrl+Enter` runs the current command elevated
- **Global Hotkey** – Show or hide the window from anywhere with `Ctrl+Alt+R` (customizable in Settings)
- **System Tray Integration** – A WinUI tray menu (fixed list, never scrolls): **New Window**, Show/Hide, Clear History, Settings, Help, About, Quit — each item shows its shortcut; no taskbar icon
- **High-DPI Aware** – Per-monitor v2: every window is laid out in logical units and converted to physical pixels for the current display scale
- **Window Material** – Mica, Mica Alt, Acrylic, or solid. Applied across all windows
- **Floating Window** – Spotlight-style floating window, positioned at the bottom-left of the screen
- **Single Tray, Many Windows** – One tray icon owned by the main window; extra windows are pure sessions
- **Custom Working Directory** – Configure the default working directory for new windows
- **Automatic Hide on Deactivate** – Window hides automatically when the application loses focus
- **Multi-language** – English, Simplified Chinese, and Traditional Chinese

---

## Usage

Open the application, click the icon in the system tray, type a command, and press Enter.

| Input | Result |
|-------|--------|
| `Get-ChildItem` | List files |
| `cd C:\Users` | Change directory (session mode only; see below) |
| `git status` | Show Git status (with colors) |
| `C:\Windows\notepad.exe` | Launch Notepad |
| `deploy` | Run the workflow named `deploy` |

---

## Keyboard Shortcuts

| Key | Action |
|-----|--------|
| `Ctrl+Alt+R` | Show or hide the window globally (customizable in Settings) |
| `Ctrl+N` | Open a new window (independent session) |
| `Ctrl+R` | Search command history |
| `Ctrl+,` | Open Settings |
| `F1` | Open Help |
| `Ctrl+Enter` | Execute the current command as administrator |
| `Ctrl+Space` | Open the completion popup |
| `Enter` | Execute |
| `Shift+Enter` | Newline (multi-line input) |
| `Tab` | Completion popup |
| `↑` `↓` | Command history navigation |
| `Esc` | Close completion, or hide the window |

> **Note:** The default hotkey uses `Ctrl+Alt` instead of `Ctrl+Win` because Windows reserves many `Win` key combinations and `RegisterHotKey` cannot reliably capture them.

---

## Appearance

Window material can be selected in **Settings → Appearance**:

| Material | Description | Availability |
|----------|-------------|--------------|
| Mica | Desktop wallpaper sampling, static | Windows 11 |
| Mica Alt | Higher contrast variant of Mica | Windows 11 |
| Acrylic | Real-time blur with noise | Windows 11 (full) |
| None | Solid system window background | All versions |

The chosen style applies to the main window, Settings, Help, About, and History Search.

If a material is unsupported on the current system, the option is hidden from the list and the next best fallback is applied automatically.

---

## Window Behavior

By default, the main window hides automatically when the application loses focus, matching the behavior of Spotlight. This can be disabled in **Settings → General**.

When the Settings, Help, About, or History Search window is open, the main window stays visible until the auxiliary window is closed.

Closing the main window hides it rather than exiting the application. To quit, use **Tray → Quit**.

---

## Working Directory

Configure in **Settings → Paths**. If not set, the user's home directory is used.

This only affects newly opened windows. If the configured path no longer exists, the application falls back to the home directory and displays a warning in Settings.

> **Note:** Without session mode every command runs in a fresh `pwsh` process, so `cd` does not persist. Enable **Settings → Session** to keep one shell per window — `cd` and variables then carry over, and the window title shows the current directory.

---

## Session Mode

Enable in **Settings → Session**. It affects newly opened windows.

In session mode each window keeps one long-running `pwsh` process. Commands are streamed into it, which gives behaviour much closer to a real terminal:

| Behaviour | Normal | Session |
|-----------|--------|---------|
| After `cd` | Back to the configured directory | Stays in the new directory |
| After `$env:X = "y"` | Lost | Retained |
| After `$x = 1` | Lost | Retained |
| Startup cost | A new `pwsh` per command | One shell, reused |
| Isolation | Fully isolated | Shared inside one window |

The window title shows the current directory, and a small terminal glyph marks the window as a session.

Because a hung PowerShell command cannot be interrupted through stdin, cancelling or timing out restarts the shell — which clears the session state.

---

## Workflows

A workflow is a multi-line script stored under a short name. Typing the name runs every line of it.

Manage them in **Settings → Workflows** (add / edit / delete). They are stored at:

```
%LOCALAPPDATA%\ProcessSH\workflows.json
```

Format:

```json
{
  "Workflows": [
    {
      "name": "deploy",
      "description": "Build and deploy",
      "commands": "cd C:\\repo\nnpm run build\nnpm run deploy"
    }
  ]
}
```

Workflows rank above aliases in the completion popup. Unlike aliases they do not take trailing arguments — the whole script is executed as-is. The history records the workflow *name*, not its body.

---

## Interface Modes

**Settings → Appearance → Interface Mode** switches between two layouts. The choice applies to newly opened windows.

| Mode | Description |
|------|-------------|
| Classic | Input card, a row with the administrator toggle, then the output area |
| Lite | Borderless single-line launcher that grows only when there is output |

In Lite mode the administrator toggle is hidden; hold `Ctrl` and press `Enter` to run the current command elevated instead. The leading terminal glyph turns orange while elevation is armed.

---

## Error Explanations

When a command fails, ProcessSH appends a plain-language hint based on the output — for example a missing command, access denied, a path that does not exist, a network failure, or a PowerShell parse error. Turn it off in **Settings → Appearance → Explain command failures**.

---

## Command History

Every executed command is recorded. The history powers two features:

- **↑ / ↓ navigation** – ranked by frecency: frequently used and recently used commands rise to the top
- **Ctrl+R search** – fuzzy matching across the whole history (`gst` matches `git status`)

History is stored at:

```
%LOCALAPPDATA%\ProcessSH\history.json
```

Maximum 500 entries. The oldest least-recently-used entries are pruned first.

Clear all history from the tray menu: **Clear History**.

---

## Aliases

Aliases let you define short names for frequently used commands. They rank above everything else in the completion popup.

Built-in examples:

| Alias | Expands to |
|-------|-----------|
| `gs` | `git status` |
| `gp` | `git pull --rebase` |
| `ll` | `Get-ChildItem -Force` |
| `serve` | `python3 -m http.server 8000` |
| `which` | `Get-Command` |

Custom aliases live in:

```
%LOCALAPPDATA%\ProcessSH\aliases.json
```

Format:

```json
[
  { "name": "gs", "expansion": "git status" },
  { "name": "serve", "expansion": "python3 -m http.server 8000" }
]
```

Aliases can also be managed in **Settings → Aliases**. Changes take effect immediately.

---

## Custom Paths

**Settings → Paths** has two sections.

### Default Working Directory

Configure the working directory for new commands. If not set, the user's home directory is used. Only affects newly opened commands.

If the configured path no longer exists, the application falls back to the home directory and displays a warning in Settings.

### Custom Paths

Add folders whose executables can be run by name.

| Input | Resolves to |
|-------|-------------|
| `myscript` (in `D:\Tools`, added here) | `D:\Tools\myscript.exe` |
| `fastfetch` (installed via Scoop) | `C:\Users\Me\scoop\shims\fastfetch.exe` |

Folders here are **appended to PATH**, so the system PATH and any PATH set in your PowerShell profile are preserved. Executables are resolved by `pwsh` itself, following `PATHEXT` order.

Custom paths live in:

```
%LOCALAPPDATA%\ProcessSH\paths.json
```

Format:

```json
{
  "Paths": [
    "D:\\Tools",
    "%USERPROFILE%\\bin"
  ]
}
```

Changes take effect immediately.

---

## Administrator Execution

Enable "Run as administrator" before executing a command to receive a UAC prompt. The command runs in a separate elevated `pwsh` process.

> **Note:** In elevated mode, output is not returned to the main window. This is a limitation of the `runas` verb — the elevated process is fully detached.

---

## Language

ProcessSH supports English, Simplified Chinese, and Traditional Chinese. Language can be switched at runtime in **Settings → General → Language**.

---

## Requirements

- Windows 10 version 2004 (build 19041) or later
- x64 or ARM64
- PowerShell 7 or later (install from Microsoft Store or GitHub)

---

## Installation

### Download (Recommended)

Two installers are provided, choose the one that fits your needs:

| Installer | Size | Requires Windows App SDK Runtime |
|-----------|------|----------------------------------|
| `ProcessSH-Setup-x.x.x-self-contained.exe` | Larger | **No** — includes the runtime |
| `ProcessSH-Setup-x.x.x-framework-dependent.exe` | Smaller | **Yes** — must be installed separately |

**Recommended:** download the `self-contained` installer for a zero-setup experience.

1. Download and run the installer.
2. The installer will detect your architecture (x64 or ARM64) and install the correct version.
3. If PowerShell 7 is not installed, the installer will offer to open Microsoft Store.
4. If you choose the `framework-dependent` installer, make sure to install the [Windows App SDK Runtime](https://aka.ms/windowsappsdk/1.6/latest/windowsappruntimeinstall-x64.exe) first.

### Build from Source

```powershell
git clone https://github.com/CaoHaoran-Dev/ProcessSH.git
cd ProcessSH
dotnet build
dotnet run
```

Requires .NET 10 SDK and Windows App SDK 1.6+.

### Build the Installer

A PowerShell script `build.ps1` is provided at the repository root to automate the entire build process:

```powershell
# Build both installers (version is read from ProcessSH.csproj)
.\build.ps1

# Specify a version explicitly
.\build.ps1 -Version 2.1.1

# Specify Inno Setup path if installed in a non-default location
.\build.ps1 -InnoSetup "D:\Tools\Inno Setup 7\ISCC.exe"

# Only publish, skip installer compilation
.\build.ps1 -SkipInstaller

# Only compile installers (publish already done)
.\build.ps1 -SkipPublish

# Non-interactive (CI): never waits for a key press
.\build.ps1 -SkipInstaller -NoPause
```

The script performs:

1. `dotnet publish` for `self-contained` and `framework-dependent` configurations, on both `x64` and `ARM64`. Each output folder is **emptied first**, so files left over from an earlier build can never leak into an installer
2. Trimming of every publish output: debug symbols (`.pdb`) removed, the framework's 86 language resource folders cut down to the three languages the app supports, and MSIX-only Store/splash icons dropped
3. Validation of the publish output
4. Compilation of `installer.iss` and `installer-framework.iss` with Inno Setup

> `PublishReadyToRun` is disabled on purpose: it adds roughly 42 MB to every self-contained output (210 MB → 166 MB without it), and this app stays resident in the tray, so the JIT time it saves is not worth the size.

Output:

- `publish\self-contained\{x64,arm64}\`
- `publish\framework-dependent\{x64,arm64}\`
- `installer_output\ProcessSH-Setup-<version>-self-contained.exe`
- `installer_output\ProcessSH-Setup-<version>-framework-dependent.exe`

Requires [Inno Setup 7](https://jrsoftware.org/isdl.php) (64-bit).

If you prefer to run the commands manually:

```powershell
cd ProcessSH

# Self-contained
dotnet publish -c Release -r win-x64 --self-contained true -p:WindowsAppSDKSelfContained=true -o ..\publish\self-contained\x64
dotnet publish -c Release -r win-arm64 --self-contained true -p:WindowsAppSDKSelfContained=true -o ..\publish\self-contained\arm64

# Framework-dependent
dotnet publish -c Release -r win-x64 --self-contained false -p:WindowsAppSDKSelfContained=false -o ..\publish\framework-dependent\x64
dotnet publish -c Release -r win-arm64 --self-contained false -p:WindowsAppSDKSelfContained=false -o ..\publish\framework-dependent\arm64

# Compile installers
& "C:\Program Files\Inno Setup 7\ISCC.exe" ..\installer.iss
& "C:\Program Files\Inno Setup 7\ISCC.exe" ..\installer-framework.iss
```

---

## Tests

Pure logic is covered by a dependency-free test host — no NuGet packages, so it runs offline:

```powershell
dotnet run --project ProcessSH.Tests
```

It prints one PASS/FAIL line per case and exits non-zero on failure. Covered: shell quoting, command preprocessing and interactive detection, error classification, ANSI stripping, tray-menu metrics (the "menu does not fill its window" math) and DPI scaling.

---

## Configuration Files

ProcessSH stores user data in:

```
%LOCALAPPDATA%\ProcessSH\
├── aliases.json     # command aliases
├── history.json     # command history (max 500 entries)
├── paths.json       # custom executable search paths
├── workflows.json   # multi-line scripts run by name
└── settings.json    # application settings
```

### aliases.json

```json
[
  { "name": "gs", "expansion": "git status" },
  { "name": "serve", "expansion": "python3 -m http.server 8000" }
]
```

### paths.json

```json
{
  "Paths": [
    "D:\\Tools",
    "%USERPROFILE%\\bin"
  ]
}
```

### history.json

Managed automatically. Maximum 500 entries.

### settings.json

Managed by the application. Edited indirectly through the Settings window.

---

## Tech Stack

- C# + WinUI 3 + Windows App SDK
- [H.NotifyIcon.WinUI](https://github.com/HavenDV/H.NotifyIcon) — system tray integration
- Win32 `RegisterHotKey` — global hotkey
- A persistent `pwsh` stdin/stdout loop with delimiter framing — session mode

---

## Project Structure

```
ProcessSH/
├── ProcessSH/
│   ├── Assets/              # Icons, images, localization JSON
│   ├── Models/              # AppSettings, AliasStore, PathStore, CommandHistory,
│   │                        #   CommandSuggester, Suggestion, WorkflowStore, Localization
│   ├── Services/            # CommandExecutor, PersistentPwsh, ElevatedRunner,
│   │                        #   HotkeyManager, LaunchAtLogin
│   ├── Utils/               # ANSIParser, ShellQuoting, CommandPreprocessor,
│   │                        #   ErrorClassifier, BackdropHelper
│   ├── ViewModels/          # CommandViewModel
│   ├── Views/               # Settings/Help/About pages and windows, HistorySearchPage, OutputTextView
│   ├── App.xaml.cs          # window registry: primary window + extra session windows
│   ├── MainPage.xaml.cs
│   └── MainWindow.xaml.cs
├── installer.iss                    # Self-contained installer
├── installer-framework.iss          # Framework-dependent installer
├── build.ps1                        # One-click build script (reads the version from the csproj)
├── ProcessSH.Tests/                 # dependency-free test host for the pure logic
└── README.md
```

---

## Differences from RunProcess (macOS)

ProcessSH 2.1.0 aligns with RunProcess 3.6 in features and behavior, with the following intentional differences:

| Feature | RunProcess (macOS) | ProcessSH (Windows) |
|---------|-------------------|---------------------|
| Session mode | ✅ Persistent zsh | ✅ Persistent pwsh (one per window) |
| Remote execution | ✅ Paired hosts, per-capability policy | ❌ Not implemented |
| Auto-update | ✅ Sparkle | ❌ Manual download from GitHub Releases |
| Workflows | ✅ `workflows.yml` | ✅ `workflows.json` (JSON keeps the dependency list empty) |
| App bundles | `.app` bundles via `open -b` | Not applicable; uses `.exe` / `.lnk` / `.bat` / `.cmd` |
| Appearance | Liquid Glass / Frosted Glass | Mica / Mica Alt / Acrylic |
| Path separator | `:` (colon) | `;` (semicolon) |
| Home notation | `~` | `%USERPROFILE%` |
| Sudo | Password dialog, output captured | UAC prompt (`runas`), elevated process is detached |

---

## Documentation

- [简体中文 README](Docs/zh-Hans/README.zh-Hans.md)
- [繁體中文 README](Docs/zh-Hant/README.zh-Hant.md)
- [License](LICENSE)

---

## License

MIT © 2026 CaoHaoran-Dev