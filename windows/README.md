# GlanceHUD (Windows)

A small Windows helper that runs in the background. Press a shortcut and it captures the main screen, sends the image to an AI model (Claude by default; ChatGPT or Gemini if you choose), and shows the answer as text in the bottom-right corner of the screen. The background is transparent and there is no box; the text is grey and semi-transparent so it stays out of the way. The text lets clicks through to the app underneath, never takes focus, has no taskbar button, is left out of Alt+Tab, and stays above other windows. The older dark-box look can be turned on in the settings.

It is the same app as the macOS version; this folder is its Windows counterpart.

| Shortcut | What it does |
|---|---|
| Ctrl+I | Captures the screen and asks the selected provider. The answer is prepared in the background and does not appear by itself |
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

Add the key of the provider you use to the Windows Credential Manager. The default provider is Claude. In Command Prompt (the command prompts for the key, so it is not written to your command history):

```bat
cmdkey /generic:GlanceHUD /user:anthropic-api-key /pass
```

For ChatGPT or Gemini (see [Choosing a provider](#choosing-a-provider)), run that provider's command instead:

```bat
cmdkey /generic:GlanceHUD-OpenAI /user:openai-api-key /pass
cmdkey /generic:GlanceHUD-Gemini /user:gemini-api-key /pass
```

Or by hand: Control Panel > User Accounts > Credential Manager > Windows Credentials > "Add a generic credential". Internet or network address is the entry name from the table below (`GlanceHUD` for Claude), user name is the one from the table, and the key itself is the password.

The app looks only for the selected provider's key, in this order: environment variable → Credential Manager → the key field in the settings file. Each provider has its own names, so one provider's key is never sent to another company. You do not need to restart the app after adding the key; it is found on the next Ctrl+I.

| Provider | Environment variable | Entry name (`/generic:`) | User name (`/user:`) | Field in the settings file |
|---|---|---|---|---|
| Claude | `ANTHROPIC_API_KEY` | `GlanceHUD` | `anthropic-api-key` | `apiKey` |
| ChatGPT | `OPENAI_API_KEY` | `GlanceHUD-OpenAI` | `openai-api-key` | `openaiApiKey` |
| Gemini | `GEMINI_API_KEY`, else `GOOGLE_API_KEY` | `GlanceHUD-Gemini` | `gemini-api-key` | `geminiApiKey` |

### 2. About the shortcuts

Windows has no separate screen recording permission; that step exists only on macOS.

If another app already holds one of the shortcuts, GlanceHUD cannot register it and shows which shortcut failed (with the error code) on screen at launch. Close the app that uses the shortcut and restart GlanceHUD.

On Turkish keyboards Windows treats AltGr as Ctrl+Alt, so AltGr+↑ works in place of Ctrl+Alt+↑. One consequence is that AltGr+K also quits the app; if your layout types a character with AltGr+K, that character cannot be typed while GlanceHUD is running.

Ctrl+I works on both the I and İ keys of a Turkish Q keyboard. Ctrl+, is the comma key, not the Ö key. The shortcuts follow the keyboard layout that is active when the app starts; restart the app after switching layouts. While GlanceHUD is running, these keys go to GlanceHUD in every app. For example, Ctrl+I no longer makes text italic in Word and Ctrl+, no longer opens the settings in VS Code.

### Start at login

The setup script does this for you. By hand: press Win+R, type `shell:startup` and press Enter, then put a shortcut to `GlanceHUD.exe` in the Startup folder that opens (right-drag the exe > "Create shortcuts here"). Put the shortcut there, not the exe itself.

## Choosing a provider

The `provider` field in the settings file decides which service answers: `claude` (default), `openai` (ChatGPT) or `gemini`. `anthropic`, `chatgpt`, `gpt` and `google` are accepted too, in any letter case. An unknown value falls back to Claude.

To switch provider, change this field and add that provider's key. You can edit the field by hand or have the app write it (it leaves the other settings alone and creates the file if it is missing):

```bat
"%LOCALAPPDATA%\Programs\GlanceHUD\GlanceHUD.exe" --set-provider gemini
```

The setup script does the same with its `-Provider` option (see [../windows-kurulum/README.md](../windows-kurulum/README.md)).

The `model` field follows the provider: if it is empty, or clearly belongs to another provider (its name starts with `claude-` while the provider is `openai`, say), the selected provider's default model is used. So changing only `provider` works even while the file still says `"model": "claude-opus-5-5"`. A model name that matches no provider is sent as it is.

| Provider | Default model | Names counted as its models |
|---|---|---|
| `claude` | `claude-opus-5-5` | starting with `claude-` |
| `openai` | `gpt-6.2-astra` | starting with `gpt-`, `chatgpt-`, `codex-`, `o1`, `o3`, `o4` |
| `gemini` | `gemini-4-carbon` | starting with `gemini-`, `gemma-` |

`effort` is one scale for every provider (`low` … `max`); the app turns it into the value the selected model accepts. A level the model does not have drops to its highest one (for example `max` → `high` on Gemini 4 Carbon). If the model has no such setting, nothing is sent.

| Provider | Field sent | Values |
|---|---|---|
| Claude | `output_config.effort` | As given |
| ChatGPT | `reasoning.effort` | `low` … `max` as given on GPT-6 models; at most `high` on GPT-5, o3 and o4; not sent for models such as GPT-4o |
| Gemini | `thinkingConfig.thinkingLevel` | At most `xhigh` on Gemini 4 Neon and Hydrogen, at most `high` on other Gemini 4 and Gemini 3 models; not sent for Gemini 2.5 |

The system prompt and the `prompt` text are the same for every provider.

Claude is the path that has been tried against the real API. ChatGPT and Gemini support was written from the providers' documentation and passes the unit tests, but has not yet been tried with a real key. If something goes wrong, the error text on screen and the live test below show where.

## Settings

`%APPDATA%\GlanceHUD\config.json` (created on first launch; the notification-area menu item "Ayar dosyasını aç" opens it). Changes take effect on the next Ctrl+I, with no restart. Missing or invalid fields fall back to the default.

| Field | Default | Description |
|---|---|---|
| `provider` | `claude` | The service that answers: `claude`, `openai` (ChatGPT) or `gemini`. See [Choosing a provider](#choosing-a-provider) |
| `model` | `claude-opus-5-5` | Model to use. If empty, or another provider's model, the selected provider's default is used |
| `effort` | `low` | Thinking depth: `low`, `medium`, `high`, `xhigh`, `max`. Lower means a faster answer. Leave empty for the model's default. Turned into the value the model accepts on each provider |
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
| `apiKey` | — | Optional Claude key; the Credential Manager is preferred |
| `openaiApiKey` | — | Optional ChatGPT (OpenAI) key; the Credential Manager is preferred |
| `geminiApiKey` | — | Optional Gemini key; the Credential Manager is preferred |

When saving the file from Notepad, leave the encoding on UTF-8 so that Turkish characters survive.

## Things to know

- If you have chosen a capture region, only that region is sent (notification-area menu > "Yakalama bölgesini seç…"; "Tüm ekranı yakala" returns to the full screen). Otherwise every Ctrl+I sends an image of the whole main screen to the selected provider's API. Do not press it while confidential information is on screen.
- The region is stored in real pixels of the main screen. Choose it again after changing the resolution or the display scale; a region that no longer fits the screen is ignored and the whole screen is sent. While choosing a region, Esc or a right click cancels.
- The text window asks Windows to leave it out of screenshots and recordings (`WDA_EXCLUDEFROMCAPTURE`). This works on Windows 10 version 2004 and later; on older versions the window can show up as a black rectangle in recordings. It also depends on the recording app: Windows' own tools and most sharing apps honour it, but some recording tools, or a phone camera, can capture it anyway.
- Because the text lets clicks through, it cannot be scrolled. Very long answers are cut off at 70% of the screen height ("…").
- The text always appears on the main screen, and only the main screen is captured (the one with "Make this my main display" selected under Settings > System > Display).
- If Claude declines a request for safety reasons, the server retries automatically with another model that Anthropic suggests; if that one declines too, an explanation appears on screen. ChatGPT and Gemini have no such retry; a refusal or safety block is shown directly with an explanation.
- Requests to ChatGPT are sent with `store: false`, so OpenAI does not keep the screenshots for later retrieval.
- The app has no console. Unexpected errors are written to `%LOCALAPPDATA%\GlanceHUD\glancehud.log`.

## Development

Requires the .NET 10 SDK. Run the commands from the `windows` folder.

```powershell
.\scripts\build.ps1                       # tests + single-file exe (build\GlanceHUD.exe; logs in build\logs\)
dotnet test tests\GlanceCore.Tests        # unit tests only
build\GlanceHUD.exe --snapshot hud.png    # sample image (on dark and light backgrounds), opens no window
build\GlanceHUD.exe --calibrate           # region picker only; saves the choice and exits
build\GlanceHUD.exe --selftest report.txt # checks the Windows-only parts against the real desktop; no API request
build\GlanceHUD.exe --set-provider openai # writes the provider to the settings file and exits (exit code 2 for an unknown name)

# One request per provider against the real API (a small generated red image, not the screen; costs less than a cent).
# Only the test of a provider whose key is in the environment runs; the others are skipped.
$env:GLANCE_LIVE_TEST = '1'; $env:ANTHROPIC_API_KEY = '...'   # or OPENAI_API_KEY / GEMINI_API_KEY
dotnet test tests\GlanceCore.Tests --filter LiveApiTests
```

It also builds and tests on macOS and Linux (the exe itself only runs on Windows): `./scripts/build.sh`.

Layout: `src/GlanceCore` holds everything that does not need Windows (settings, providers, request, stream parsing, state machine), with its tests under `tests/GlanceCore.Tests`; each provider's request format and stream decoder is in its own file (`ClaudeApi.cs`, `OpenAIApi.cs`, `GeminiApi.cs`), and the shared part is in `Provider.cs` and `ApiClient.cs`; `src/GlanceHUD` holds the window, shortcuts, screen capture, notification-area icon and region picker (WPF).
