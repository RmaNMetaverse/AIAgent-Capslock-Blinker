# AIAgent-CapslockBlinker

This Windows 10 and 11 tray utility blinks your keyboard’s Caps Lock light while a connected AI agent works locally. When the last active turn finishes or is interrupted, the LED returns to its normal Caps Lock indication.

## Run it

1. Double-click `AIAgent-CapslockBlinker.exe` from File Explorer in your normal Windows session.
2. Right-click **AIAgent-CapslockBlinker** in the notification area. If it’s tucked away, open the hidden icons menu near the clock. Select **Test light** to check your keyboard.
3. Open **Blink speed** for fast (0.5 seconds), normal (1 second), slow (2 seconds), or a custom 0.5–10 second blink. Each time is one full on-and-off cycle. The tray remembers your choice.
4. Select **Start with Windows** if you want the tray app to run at sign-in. Use **Exit** to stop it for the current session.

The app sends Windows keyboard indicator commands directly to a compatible keyboard driver. Capitalization remains under your control while the LED blinks. **Pause blinking** restores the normal indicator until you resume. When the keyboard driver cannot accept LED commands, the tray reports **Direct Caps Lock LED unavailable**.

## Automatic agent detection

The tray discovers installed or running clients at startup and checks again while it runs. It registers the activity hooks for each client it finds. **Agent connections** shows the setup status. Reopen a client if it cached its hook settings before setup.

| Agent | Windows clients covered |
| --- | --- |
| Codex (automatic) | ChatGPT desktop in Codex mode and native Codex CLI |
| Claude Code | Claude Code CLI and local Claude Code sessions in Claude Desktop |
| Antigravity | Antigravity app, CLI, and IDE versions that support native hooks |
| Grok Build CLI | Native `grok` terminal client |
| Grok Build desktop | Local Agents Window sessions |

The app adds its own commands to the agent’s user-level hook settings and preserves existing settings. It saves a `.capslock-backup` next to a settings file before changing it. Launch the app again after moving the executable so it can update its hook paths. The connections use documented lifecycle hooks for [Claude Code](https://code.claude.com/docs/en/hooks), [Antigravity](https://antigravity.google/docs/hooks/), and [Grok Build](https://docs.grok.com/build/features/hooks).

When upgrading from CodexCapsLock, exit the old tray app and open the updated executable once. The new tray picks up the saved blink speed and migrates the existing Windows startup entry and its agent hooks.

To remove the app, turn off **Start with Windows**, exit the tray, and run `./AIAgent-CapslockBlinker.exe --remove-hooks` before deleting the executable.

## Activity detection

The utility reads Codex turn status under `%USERPROFILE%\.codex`, or `CODEX_HOME` if set. The paginated history index and legacy session logs are opened read-only. The monitor checks writer locks when available and uses a 30-minute freshness window otherwise.

Connected clients write small activity markers under `%LOCALAPPDATA%\CodexCapsLock\Activity`. Markers identify a session and its current turn using hashed IDs. A marker expires after 30 minutes without a signal, which clears the light if a client crashes before sending its completion event.

## Build from source

Run `./Build.ps1` in PowerShell from this folder. It uses the Windows .NET Framework compiler to produce `AIAgent-CapslockBlinker.exe` without downloading packages.
