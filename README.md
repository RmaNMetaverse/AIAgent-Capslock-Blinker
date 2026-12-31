# AIAgent-CapslockBlinker

CapsLock Blinker runs on Windows laptops, MacBooks, and Linux desktops. It blinks your keyboard’s Caps Lock light while a connected AI agent works locally. When the last active turn finishes or is interrupted, the app restores the light to its normal indication. Blinking uses direct LED control and leaves capitalization under your control.

[Download the 44-second cross-platform trailer with the agent terminal demo (MP4)](https://github.com/RmaNMetaverse/AIAgent-Capslock-Blinker/releases/download/v1.0.0/AIAgent-CapslockBlinker-Promo-Agent-Demo.mp4).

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
2. Right-click **AIAgent-CapslockBlinker** in the notification area. If it’s tucked away, open the hidden icons menu near the clock. Select **Test light** to check your keyboard.
3. Open **Blink speed** for fast (0.5 seconds), normal (1 second), slow (2 seconds), or a custom 0.5–10 second blink. Each time is one full on-and-off cycle. The tray remembers your choice.
4. Select **Start with Windows** if you want the tray app to run at sign-in. Use **Exit** to stop it for the current session.

### macOS

1. Unzip the download, move the app to **Applications**, and open it. Use the Caps Lock icon in the menu bar.
2. The release uses an ad hoc signature and has no Apple notarization. If macOS blocks the first launch, see [Apple’s instructions for downloaded apps](https://support.apple.com/en-us/102445).
3. Select **Test light**. If access is denied, select **Allow keyboard light access**, enable the app in **System Settings → Privacy & Security → Input Monitoring**, then quit and reopen it.
4. Use **Start at login** if you want the app to run when you sign in. macOS may ask you to approve it in Login Items.

### Linux

1. Extract the archive to a permanent folder. Open a terminal in that folder and run `./AIAgent-CapslockBlinker`. The GTK window provides the controls. Desktops with a tray icon can also reopen the window from the tray.
2. On Ubuntu 24.04 and related distributions install the desktop and SQLite dependencies with `sudo apt install python3-gi gir1.2-gtk-3.0 libsqlite3-0`. The package bundles the .NET runtime. On other glibc distributions install the equivalent GTK 3, PyGObject and SQLite packages.
3. Select **Test light**. If your keyboard exposes an `*:capslock` LED in `/sys/class/leds` but your user cannot write its brightness, the bundled udev rule grants that access to the `capslock-led` group. Run the following from the extracted folder, then restart.

   ```sh
   getent group capslock-led >/dev/null || sudo groupadd --system capslock-led
   sudo usermod -aG capslock-led "$USER"
   sudo install -m 644 70-capslock-blinker.rules /etc/udev/rules.d/
   ```

4. Use **Start at login** to launch the app automatically in your desktop session.

### LED brightness and compatibility

Every on phase uses the highest level exposed by the keyboard control. Linux uses each LED’s `max_brightness`. Windows sends the driver’s full-on command. macOS uses the top HID level or the built-in indicator’s on mode. Actual brightness in daylight depends on the keyboard. If the operating system or keyboard does not expose direct LED control, the app shows **Direct Caps Lock LED unavailable** and still displays agent activity. **Pause blinking** restores the normal indication until you resume.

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
- Linux from the extracted folder `./AIAgent-CapslockBlinker --remove-hooks`. If you installed the optional udev rule, remove `/etc/udev/rules.d/70-capslock-blinker.rules` and restart to return the device to its usual permissions.

## Build from source

- On Windows, run `./Build.ps1` in PowerShell. It uses the Windows .NET Framework compiler without downloading packages. Run `./scripts/test-windows.ps1` with Python 3.12 or newer to build and run the Windows regression tests.
- On Linux and macOS, install the .NET 10 SDK and run `bash scripts/build-unix.sh` to build for the host architecture. On macOS, also install the Xcode command line tools. Archives are written to `dist/`.
- GitHub Actions builds Windows and both architectures on macOS and Linux. It tests the packaged applications and publishes the five downloads and checksums when a version tag such as `v1.0.0` passes. CI uses virtual machines. Verify the physical LED on a keyboard with **Test light**.
