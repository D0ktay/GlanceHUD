# GlanceHUD — Windows setup

This folder ("kurulum" is Turkish for "setup") holds everything needed to install GlanceHUD on a Windows PC from start to finish. The guide is written both for a person installing by hand and for an assistant (Claude, Gemini, Codex and the like) installing on someone's behalf.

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
- An API key for the provider you will use: Anthropic (Claude, the default), OpenAI (ChatGPT) or Google (Gemini)

.NET does not need to be installed. If the PC has no .NET 10 SDK, the script downloads a temporary copy and deletes it after the build.

## What the script does

1. Checks the Windows version.
2. Builds the app from source (the `windows/` folder) into a single `GlanceHUD.exe`. A first install takes 3–10 minutes, most of it downloading.
3. Closes a running older version, copies the exe to `%LOCALAPPDATA%\Programs\GlanceHUD\`, and adds shortcuts to the Start menu and to Windows startup.
4. If `-Provider` was given, writes the provider to the settings file. Then looks for the current provider's API key in the Windows Credential Manager; if there is none and a person started the script, it asks for the key.
5. Runs the self-test: window, exclusion from screen capture, shortcuts, taking a screenshot, reading the key. The HUD shows on screen for a few seconds; that is expected. No request is sent to the API.
6. Starts the app. "GlanceHUD hazır." ("GlanceHUD is ready") appears in the bottom-right corner for a few seconds and a blue icon appears in the notification area.

The script can be run again; it updates the existing installation and leaves the settings file and the stored key alone (with `-Provider`, only the `provider` field in the settings file changes).

| Option | What it does |
|---|---|
| `-Provider claude\|openai\|gemini` | Writes the provider that will answer to the settings file. Without it the file's choice stays (`claude` if there is no file) |
| `-ApiKey <key>` | Stores the key in the Credential Manager, under the current provider's entry |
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
| `SAĞLAYICI: <name>` | The provider in effect |
| `API ANAHTARI: hazır` | An API key is in place |
| `EKSİK: … API anahtarı kayıtlı değil` | No API key is stored yet for that provider; the `cmdkey` command to run is printed below it |
| `UYARI: …` | A warning; the install still finished |
| `KURULUM BAŞARISIZ: …` | The install failed, with the reason |

## Provider and API key

GlanceHUD uses Claude by default. For ChatGPT or Gemini, give the script `-Provider`; it has the app itself (`GlanceHUD.exe --set-provider`) write the choice to the settings file:

```bat
powershell -NoProfile -ExecutionPolicy Bypass -File windows-kurulum\kur.ps1 -Provider gemini
```

The model does not need changing separately: if the `model` in the settings file belongs to another provider, the app uses the selected provider's default model. Details: [../windows/README.md](../windows/README.md#choosing-a-provider).

Each provider's key is a separate entry in the Credential Manager. The app looks only for the selected provider's key, in this order: environment variable → Credential Manager → the key field in the settings file.

| Provider | Environment variable | Command that stores the key | Field in the settings file |
|---|---|---|---|
| Claude | `ANTHROPIC_API_KEY` | `cmdkey /generic:GlanceHUD /user:anthropic-api-key /pass` | `apiKey` |
| ChatGPT | `OPENAI_API_KEY` | `cmdkey /generic:GlanceHUD-OpenAI /user:openai-api-key /pass` | `openaiApiKey` |
| Gemini | `GEMINI_API_KEY`, else `GOOGLE_API_KEY` | `cmdkey /generic:GlanceHUD-Gemini /user:gemini-api-key /pass` | `geminiApiKey` |

If the script ends with `EKSİK: … API anahtarı kayıtlı değil`, the current provider's `cmdkey` command is printed right below it. The user needs to run that command in their own Command Prompt. It prompts for the key and does not show it on screen. For Claude:

```bat
cmdkey /generic:GlanceHUD /user:anthropic-api-key /pass
```

The app does not need a restart; the key is found on the next `Ctrl+I`.

Claude is the path that has been tried against the real API. ChatGPT and Gemini support was written from the providers' documentation but has not yet been tried with a real key.

**For the assistant doing the install (Claude, Gemini, Codex and the like):** when an assistant runs the script the key cannot be asked for, because the command is not attached to a person's keyboard. Rather than having the key typed into the chat, ask the user to run the `cmdkey` command from the `== SONUÇ` section in their own terminal. If the user has already written the key in the chat, you can store it with `-ApiKey`; it goes to the entry of the provider chosen with `-Provider` (or, without it, the one in the settings file).

## Checking the installation

If the script ended with exit code `0` and the `== SONUÇ` section says `ÖZ-TEST: geçti`, the Windows-specific parts work. The detailed report is at `%LOCALAPPDATA%\GlanceHUD\kurulum-oz-test.txt`.

The self-test sends no real request to the provider; its report says which providers have a stored key and which provider the settings file selects. To try the whole path, with an API key in place press `Ctrl+I`, wait a few seconds, then open the answer with `Ctrl+,`.

## Using it

| Shortcut | What it does |
|---|---|
| Ctrl+I | Captures the screen and asks the selected provider; the answer is prepared in the background |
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

Removes the app and its shortcuts. Add `-RemoveKey` to delete the API keys as well (the entries of all three providers), and `-RemoveSettings` to delete the settings file and the logs.
