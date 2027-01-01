# AIAgent-CapslockBlinker

CapsLock Blinker shows when local AI agents are working on Windows, macOS, and Linux. The desktop indicator pulses during active turns and returns to idle when the last turn ends. On Windows, the physical Caps Lock light is enabled by default for the current session. The utility does not change the Caps Lock typing state.

## Run it

[View the latest release on GitHub](https://github.com/RmaNMetaverse/AIAgent-Capslock-Blinker/releases/latest).

| Platform | Download |
| --- | --- |
| Windows 10 or 11 | [Windows executable](https://github.com/RmaNMetaverse/AIAgent-Capslock-Blinker/releases/latest/download/AIAgent-CapslockBlinker.exe) |
| macOS 15 or later, Apple silicon | [macOS Apple silicon ZIP](https://github.com/RmaNMetaverse/AIAgent-Capslock-Blinker/releases/latest/download/AIAgent-CapslockBlinker-macOS-arm64.zip) |
| macOS 15 or later, Intel | [macOS Intel ZIP](https://github.com/RmaNMetaverse/AIAgent-Capslock-Blinker/releases/latest/download/AIAgent-CapslockBlinker-macOS-x64.zip) |
| Linux desktop, x86-64 | [Linux x64 archive](https://github.com/RmaNMetaverse/AIAgent-Capslock-Blinker/releases/latest/download/AIAgent-CapslockBlinker-Linux-x64.tar.gz) |
| Linux desktop, ARM64 | [Linux ARM64 archive](https://github.com/RmaNMetaverse/AIAgent-Capslock-Blinker/releases/latest/download/AIAgent-CapslockBlinker-Linux-arm64.tar.gz) |

### Windows

1. Double-click `AIAgent-CapslockBlinker.exe` from File Explorer in your normal Windows session.
2. Right-click **AIAgent-CapslockBlinker** in the notification area. If it’s tucked away, open the hidden icons menu near the clock.
3. Select **Test tray icon (keyboard if enabled)** to preview the keyboard light. **Use physical Caps Lock light (this session)** starts checked on every launch. The app pulses every connected keyboard whose Caps Lock light accepts Windows indicator commands, including external keyboards connected during a pulse. Some keyboard drivers may accept a command without changing the visible light. Turn this option off to return control to Windows.
4. Open **Blink speed** for fast (0.5 seconds), normal (1 second), slow (2 seconds), or a custom 0.5–10 second blink. Each time is one full on-and-off cycle. The tray remembers your choice.
5. Select **Start with Windows** if you want the tray app to run at sign-in. Use **Exit** to stop it for the current session.

### macOS

1. Unzip the download, move the app to **Applications**, and open it. Use the Caps Lock icon in the menu bar.
2. The release uses an ad hoc signature and has no Apple notarization. If macOS blocks the first launch, see [Apple’s instructions for downloaded apps](https://support.apple.com/en-us/102445).
3. Select **Test indicator** to preview the menu bar pulse.
4. Use **Start at login** if you want the app to run when you sign in. macOS may ask you to approve it in Login Items.

### Linux

1. Extract the archive to a permanent folder. Open a terminal in that folder and run `./AIAgent-CapslockBlinker`. The GTK window provides the controls. Desktops with a tray icon can also reopen the window from the tray.
2. On Ubuntu 24.04 and related distributions install the desktop and SQLite dependencies with `sudo apt install python3-gi gir1.2-gtk-3.0 libsqlite3-0`. The package bundles the .NET runtime. On other glibc distributions install the equivalent GTK 3, PyGObject and SQLite packages.
3. Select **Test indicator** to preview the pulse in the GTK window and any visible tray icon.
4. Use **Start at login** to launch the app automatically in your desktop session.

### Recovering the keyboard light after v1.0.0

Quit the old app and replace it with v1.0.1 or later, including the copy launched at sign-in. Restart the computer to reload the keyboard driver, then press Caps Lock twice in a text editor to check whether the built-in light tracks capitalization again. Reconnect an external keyboard if its light is still stuck. If the light is still abnormal after restart, leave physical LED control off while checking the laptop's keyboard and firmware.

On macOS, you can remove the old app’s Input Monitoring permission under **System Settings → Privacy & Security → Input Monitoring**. On Linux, if you installed the previous release’s udev rule, remove `/etc/udev/rules.d/70-capslock-blinker.rules` before restarting. Replace the old app at the same path or update your startup entry to the new location.

## Automatic agent detection

The tray discovers installed or running clients at startup and checks again while it runs. It registers the activity hooks for each client it finds. **Agent connections** shows the setup status. Reopen a client if it cached its hook settings before setup.

| Agent | Clients with local activity reporting |
| --- | --- |
| Codex (automatic) | ChatGPT desktop in Codex mode and native Codex CLI |
| Claude Code | Claude Code CLI and local Claude Code sessions in Claude Desktop |
| Antigravity | Antigravity app, CLI, and IDE versions that support native hooks |
| Grok Build CLI | Native `grok` terminal client |
| Grok Build desktop | Local Agents Window sessions |

The app adds its own commands to the agent’s user-level hook settings and preserves existing settings. It saves a `.capslock-backup` next to a settings file before changing it. Launch the app again after moving the executable so it can update its hook paths. The connections use documented lifecycle hooks for [Claude Code](https://code.claude.com/docs/en/hooks), [Antigravity](https://antigravity.google/docs/hooks/), and [Grok Build](https://docs.grok.com/build/features/hooks).




## Update & Uninstall
On Windows, when upgrading from CodexCapsLock, exit the old tray app and open the updated executable once. The new tray picks up the saved blink speed and migrates the existing Windows startup entry and its agent hooks.

To remove the app, turn off its startup option and quit it. Then run the command for your system before deleting the app.

- Windows from the executable’s folder `./AIAgent-CapslockBlinker.exe --remove-hooks`
- macOS if installed in Applications `/Applications/AIAgent-CapslockBlinker.app/Contents/MacOS/capslock-worker --remove-hooks`
- Linux from the extracted folder `./AIAgent-CapslockBlinker --remove-hooks`

## Build from source

- On Windows, run `./Build.ps1` in PowerShell. It uses the Windows .NET Framework compiler without downloading packages. Run `./scripts/test-windows.ps1` with Python 3.12 or newer to build and run the Windows regression tests.
- On Linux and macOS, install the .NET 10 SDK and run `bash scripts/build-unix.sh` to build for the host architecture. On macOS, also install the Xcode command line tools. Archives are written to `dist/`.
- GitHub Actions builds Windows and both architectures on macOS and Linux. It tests the packaged applications and publishes the five downloads and checksums when a version tag passes.
