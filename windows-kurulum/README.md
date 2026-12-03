# GlanceHUD — Windows setup

This folder ("kurulum" is Turkish for "setup") holds everything needed to install GlanceHUD on a Windows PC from start to finish. The guide is written both for a person installing by hand and for Claude installing on someone's behalf.

## One command

From the repository root, in PowerShell or Command Prompt:

```bat
git clone https://github.com/D0ktay/GlanceHUD.git
cd GlanceHUD
powershell -NoProfile -ExecutionPolicy Bypass -File windows-kurulum\kur.ps1
```

When installing by hand you can also double-click `kur.cmd`, which does the same thing.

No administrator rights are needed. If the script ends with exit code `0` the installation is complete; the `== SONUÇ` ("result") section at the end summarises what happened.

## Requirements

- 64-bit Windows 10 (version 2004 or later) or Windows 11
- An internet connection (the build tools and packages are downloaded)
- About 1.5 GB of temporary free space; once installed the app takes 70 MB
- An Anthropic API key

.NET does not need to be installed. If the PC has no .NET 10 SDK, the script downloads a temporary copy and deletes it after the build.

## What the script does

1. Checks the Windows version.
2. Builds the app from source (the `windows/` folder) into a single `GlanceHUD.exe`. A first install takes 3–10 minutes, most of it downloading.
3. Closes a running older version, copies the exe to `%LOCALAPPDATA%\Programs\GlanceHUD\`, and adds shortcuts to the Start menu and to Windows startup.
4. Looks for the API key in the Windows Credential Manager; if there is none and a person started the script, it asks for the key.
5. Runs the self-test: window, exclusion from screen capture, shortcuts, taking a screenshot, reading the key. The HUD shows on screen for a few seconds; that is expected. No request is sent to the API.
6. Starts the app. "GlanceHUD hazır." ("GlanceHUD is ready") appears in the bottom-right corner for a few seconds and a blue icon appears in the notification area.

The script can be run again; it updates the existing installation and leaves the settings file and the stored key alone.

| Option | What it does |
|---|---|
| `-ApiKey <key>` | Stores the key in the Credential Manager |
| `-NoAutostart` | Does not set up starting with Windows (and removes it if present) |
| `-NoStart` | Does not start the app after installing |
| `-NoSelfTest` | Skips the self-test |
| `-OwnSdk` | Downloads its own temporary SDK instead of using the PC's .NET (if an installed SDK causes trouble) |
| `-KeepSdk` | Keeps the downloaded temporary SDK |

The script's messages are in Turkish, like the app's interface. The lines that matter:

| Line | Meaning |
|---|---|
| `KURULDU: <path>` | Installed at that path |
| `ÖZ-TEST: geçti` / `ÖZ-TEST: BAŞARISIZ` | Self-test passed / failed |
| `API ANAHTARI: hazır` | An API key is in place |
| `EKSİK: API anahtarı kayıtlı değil` | No API key is stored yet |
| `UYARI: …` | A warning; the install still finished |
| `KURULUM BAŞARISIZ: …` | The install failed, with the reason |

## API key

The app looks for the key in this order: the `ANTHROPIC_API_KEY` environment variable → the Credential Manager → the `"apiKey"` field in the settings file.

If the script ends with `EKSİK: API anahtarı kayıtlı değil`, the user needs to run this in their own Command Prompt. It prompts for the key and does not show it on screen:

```bat
cmdkey /generic:GlanceHUD /user:anthropic-api-key /pass
```

The app does not need a restart; the key is found on the next `Ctrl+I`.

**For Claude:** when Claude runs the script the key cannot be asked for, because the command is not attached to a person's keyboard. Rather than having the key typed into the chat, ask the user to run the `cmdkey` command above in their own terminal. If the user has already written the key in the chat, you can store it with `-ApiKey`.

## Checking the installation

If the script ended with exit code `0` and the `== SONUÇ` section says `ÖZ-TEST: geçti`, the Windows-specific parts work. The detailed report is at `%LOCALAPPDATA%\GlanceHUD\kurulum-oz-test.txt`.

The self-test sends no real request to Claude. To try the whole path, with an API key in place press `Ctrl+I`, wait a few seconds, then open the answer with `Ctrl+,`.

## Using it

| Shortcut | What it does |
|---|---|
| Ctrl+I | Captures the screen and asks Claude; the answer is prepared in the background |
| Ctrl+, | Shows or hides the answer in the bottom-right corner |
| Ctrl+Alt+↑ / Ctrl+Alt+↓ | Makes the text larger / smaller |
| Ctrl+Alt+← | Resets the text to size 9 |
| Ctrl+Alt+→ | Moves the text between the bottom-right and bottom-left corners |
| Ctrl+Alt+K | Quits the app |

The settings are in `%APPDATA%\GlanceHUD\config.json`; right-click the notification-area icon and choose "Ayar dosyasını aç" to open it. All settings and details: [../windows/README.md](../windows/README.md).

## Troubleshooting

| Symptom | What to do |
|---|---|
| `.NET SDK indirilemedi` (SDK download failed) | Check the internet connection and run the script again. Log: `%LOCALAPPDATA%\GlanceHUD\kurulum\sdk-kurulum.log` |
| `Derleme başarısız oldu` (build failed) | The end of the log is printed; the full log is `%LOCALAPPDATA%\GlanceHUD\kurulum\derleme.log`. If an installed .NET is the cause, try `-OwnSdk` |
| `hotkey ... error 1409` in the self-test | Another app uses that shortcut. Close it and run the script again |
| `capture exclusion` fails in the self-test | Expected on Windows versions older than 2004; the text can show up in screen recordings |
| The app does not open, or closes at once | Look at `%LOCALAPPDATA%\GlanceHUD\glancehud.log` |
| No answer after `Ctrl+I` | Open it with `Ctrl+,`; an error is shown there (missing key, invalid key, no connection) |

If you already have a `GlanceHUD.exe` (for example from the GitHub Actions artifact), put it in this folder next to `kur.ps1`; the script skips the build and installs that file.

## Uninstall

```bat
powershell -NoProfile -ExecutionPolicy Bypass -File windows-kurulum\kaldir.ps1
```

Removes the app and its shortcuts. Add `-RemoveKey` to delete the API key as well, and `-RemoveSettings` to delete the settings file and the logs.
