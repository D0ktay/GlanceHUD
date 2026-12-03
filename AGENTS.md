# GlanceHUD

A small background app that sends a screenshot to an AI service and shows the answer in a corner of the screen. The answer can come from Claude (default), ChatGPT or Gemini; the `provider` field in the settings file decides which. There are two versions:

- **macOS** (Swift): `Sources/`, `Tests/`; install and usage are in the root `README.md`.
- **Windows** (C# / .NET 10): `windows/`; details are in `windows/README.md`.

## When asked to install on Windows

If the user says "install" (or "kur") on a Windows PC, read and follow `windows-kurulum/README.md`. In short, from the repository root:

```bat
powershell -NoProfile -ExecutionPolicy Bypass -File windows-kurulum\kur.ps1
```

- If the user wants a service other than Claude, add `-Provider openai` or `-Provider gemini`. If they have not said which one and it is unclear which service's API key they have, ask.
- The script builds, installs, tests and starts the app; it needs no administrator rights and no preinstalled .NET.
- When it finishes, relay the `== SONUÇ` (result) section to the user. The script's messages are in Turkish; the guide has a table of what the result lines mean.
- If the API key is missing, ask the user to run the `cmdkey` command printed on the script's `EKSİK` line in their own terminal; do not have the key typed into the chat.

## Development

- macOS: `./scripts/test.sh`, `./scripts/build-app.sh`
- The Windows version also builds and tests on macOS: `./windows/scripts/build.sh`
- The Windows-only parts are tested on GitHub Actions with `GlanceHUD.exe --selftest` (`.github/workflows/windows.yml`).
- The two versions must behave the same: a change in `Sources/GlanceCore` gets its counterpart in `windows/src/GlanceCore`.
- The Claude path has been tried against the real API. The ChatGPT and Gemini paths were written from the providers' documentation; to try them with a real request, run the `GLANCE_LIVE_TEST=1` tests with the matching key.
