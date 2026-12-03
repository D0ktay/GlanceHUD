# GlanceHUD (Windows)

A small Windows helper that runs in the background. Press a shortcut and it captures the main screen, sends the image to Claude, and shows the answer as text in the bottom-right corner of the screen. The background is transparent and there is no box; the text is grey and semi-transparent so it stays out of the way. The text lets clicks through to the app underneath, never takes focus, has no taskbar button, is left out of Alt+Tab, and stays above other windows. The older dark-box look can be turned on in the settings.

It is the same app as the macOS version; this folder is its Windows counterpart.

| Shortcut | What it does |
|---|---|
| Ctrl+I | Captures the screen and asks Claude. The answer is prepared in the background and does not appear by itself |
| Ctrl+, | Shows or hides the answer in the bottom-right corner. Sends no new request; the last answer stays in memory |
| Ctrl+Alt+↑ / Ctrl+Alt+↓ | Makes the text half a unit larger / smaller. The new size is saved to the settings file |
| Ctrl+Alt+← | Resets the text to size 9 |
| Ctrl+Alt+→ | Moves the text between the bottom-right and bottom-left corners. The choice is saved to the settings file |
| Ctrl+Alt+K | Quits the app |

Nothing appears on screen by itself, errors included. Pressing Ctrl+I clears the text on screen and prepares the answer in the background; press Ctrl+, to see it. If the answer has not arrived yet you see a faint "…", which is replaced when the answer comes in. Text you have opened stays on screen until you press Ctrl+, again. If you want answers to appear by themselves, turn on `autoShow` in the settings.

The interface text and the default prompt are in Turkish. The answer comes back in the language of the prompt, so set `prompt` in the settings file to use another language.

## Install

The easiest way is the setup script: it builds, installs, creates the shortcuts, tests and starts the app. From the repository root:

```bat
powershell -NoProfile -ExecutionPolicy Bypass -File windows-kurulum\kur.ps1
```

Details and troubleshooting: [../windows-kurulum/README.md](../windows-kurulum/README.md). To install by hand instead, follow the steps below.

The app is a single `GlanceHUD.exe` and does not need .NET to be installed.

1. Copy `GlanceHUD.exe` to a permanent folder, for example `%LOCALAPPDATA%\Programs\GlanceHUD\`.
2. Double-click it.

If you downloaded the exe rather than building it, Windows may say "Windows protected your PC" on first launch because the file is unsigned; choose "More info" > "Run anyway". The first launch can take a few seconds; later ones are quick.

There is no taskbar button; a blue icon appears in the notification area (next to the clock, under the "^" arrow if needed). Right-click it for the menu, which has quit and the settings file. Starting the app a second time while it is running does nothing; the second copy exits quietly.

### 1. API key

Add your Anthropic API key to the Windows Credential Manager. In Command Prompt (the command prompts for the key, so it is not written to your command history):

```bat
cmdkey /generic:GlanceHUD /user:anthropic-api-key /pass
```

Or by hand: Control Panel > User Accounts > Credential Manager > Windows Credentials > "Add a generic credential". Internet or network address `GlanceHUD`, user name `anthropic-api-key`, and the key itself as the password.

The app looks for the key in this order: the `ANTHROPIC_API_KEY` environment variable → the Credential Manager → the `"apiKey"` field in the settings file. You do not need to restart the app after adding the key; it is found on the next Ctrl+I.

### 2. About the shortcuts

Windows has no separate screen recording permission; that step exists only on macOS.

If another app already holds one of the shortcuts, GlanceHUD cannot register it and shows which shortcut failed (with the error code) on screen at launch. Close the app that uses the shortcut and restart GlanceHUD.

On Turkish keyboards Windows treats AltGr as Ctrl+Alt, so AltGr+↑ works in place of Ctrl+Alt+↑. One consequence is that AltGr+K also quits the app; if your layout types a character with AltGr+K, that character cannot be typed while GlanceHUD is running.

Ctrl+I works on both the I and İ keys of a Turkish Q keyboard. Ctrl+, is the comma key, not the Ö key. The shortcuts follow the keyboard layout that is active when the app starts; restart the app after switching layouts. While GlanceHUD is running, these keys go to GlanceHUD in every app. For example, Ctrl+I no longer makes text italic in Word and Ctrl+, no longer opens the settings in VS Code.

### Start at login

The setup script does this for you. By hand: press Win+R, type `shell:startup` and press Enter, then put a shortcut to `GlanceHUD.exe` in the Startup folder that opens (right-drag the exe > "Create shortcuts here"). Put the shortcut there, not the exe itself.

## Settings

`%APPDATA%\GlanceHUD\config.json` (created on first launch; the notification-area menu item "Ayar dosyasını aç" opens it). Changes take effect on the next Ctrl+I, with no restart. Missing or invalid fields fall back to the default.

| Field | Default | Description |
|---|---|---|
| `model` | `claude-opus-5-5` | Claude model to use |
| `effort` | `low` | Thinking depth: `low`, `medium`, `high`, `xhigh`, `max`. Lower means a faster answer. Leave empty for the model's default |
| `prompt` | (Turkish prompt) | The question sent along with the image. The answer comes back in the language of this text |
| `autoShow` | `false` | If `true`, answers (and errors) appear by themselves as soon as they arrive |
| `autoHideSeconds` | `10` | Only with `autoShow` on: seconds after the answer finishes before it hides. `0` turns this off |
| `maxTokens` | `16000` | Upper limit for the answer (thinking included) |
| `maxImageLongEdge` | `2048` | Maximum length of the image's long edge, in pixels |
| `jpegQuality` | `0.85` | Image quality (0.3 to 1) |
| `hudWidth` | `480` | Maximum width of the text; longer lines wrap (pixels at 100% scaling; it grows with the display scale) |
| `fontSize` | `11` | Text size (from 6 to 32). Ctrl+Alt+↑ and Ctrl+Alt+↓ change it too |
| `textGray` | `0.5` | Text tone: `0` black, `1` white (when the box is off) |
| `textOpacity` | `0.7` | Text visibility: `0.15` very faint … `1` fully solid (when the box is off) |
| `showBox` | `false` | If `true`, the text is shown inside a dark, semi-transparent box with the model name underneath |
| `showMenuBarIcon` | `true` | Notification-area icon. With `false` there is no icon; quit the app with Ctrl+Alt+K |
| `hudOnLeft` | `false` | If `true`, the text appears in the bottom-left corner. Ctrl+Alt+→ changes it too |
| `apiKey` | — | Optional; the Credential Manager is preferred |

When saving the file from Notepad, leave the encoding on UTF-8 so that Turkish characters survive.

## Things to know

- If you have chosen a capture region, only that region is sent (notification-area menu > "Yakalama bölgesini seç…"; "Tüm ekranı yakala" returns to the full screen). Otherwise every Ctrl+I sends an image of the whole main screen to the Anthropic API. Do not press it while confidential information is on screen.
- The region is stored in real pixels of the main screen. Choose it again after changing the resolution or the display scale; a region that no longer fits the screen is ignored and the whole screen is sent. While choosing a region, Esc or a right click cancels.
- The text window asks Windows to leave it out of screenshots and recordings (`WDA_EXCLUDEFROMCAPTURE`). This works on Windows 10 version 2004 and later; on older versions the window can show up as a black rectangle in recordings. It also depends on the recording app: Windows' own tools and most sharing apps honour it, but some recording tools, or a phone camera, can capture it anyway.
- Because the text lets clicks through, it cannot be scrolled. Very long answers are cut off at 70% of the screen height ("…").
- The text always appears on the main screen, and only the main screen is captured (the one with "Make this my main display" selected under Settings > System > Display).
- If Claude declines a request for safety reasons, the server retries automatically with another model that Anthropic suggests; if that one declines too, an explanation appears on screen.
- The app has no console. Unexpected errors are written to `%LOCALAPPDATA%\GlanceHUD\glancehud.log`.

## Development

Requires the .NET 10 SDK. Run the commands from the `windows` folder.

```powershell
.\scripts\build.ps1                       # tests + single-file exe (build\GlanceHUD.exe; logs in build\logs\)
dotnet test tests\GlanceCore.Tests        # unit tests only
build\GlanceHUD.exe --snapshot hud.png    # sample image (on dark and light backgrounds), opens no window
build\GlanceHUD.exe --calibrate           # region picker only; saves the choice and exits
build\GlanceHUD.exe --selftest report.txt # checks the Windows-only parts against the real desktop; no API request

# One request against the real API (a small generated red image, not the screen; costs less than a cent)
$env:GLANCE_LIVE_TEST = '1'; $env:ANTHROPIC_API_KEY = '...'
dotnet test tests\GlanceCore.Tests --filter LiveApiTests
```

It also builds and tests on macOS and Linux (the exe itself only runs on Windows): `./scripts/build.sh`.

Layout: `src/GlanceCore` holds everything that does not need Windows (settings, request, stream parsing, state machine), with its tests under `tests/GlanceCore.Tests`; `src/GlanceHUD` holds the window, shortcuts, screen capture, notification-area icon and region picker (WPF).
