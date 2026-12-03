# GlanceHUD

A small background app that sends a screenshot to Claude and shows the answer in a corner of the screen. There are two versions:

- **macOS** (Swift): `Sources/`, `Tests/`; install and usage are in the root `README.md`.
- **Windows** (C# / .NET 10): `windows/`; details are in `windows/README.md`.

## When asked to install on Windows

If the user says "install" (or "kur") on a Windows PC, read and follow `windows-kurulum/README.md`. In short, from the repository root:

```bat
powershell -NoProfile -ExecutionPolicy Bypass -File windows-kurulum\kur.ps1
```

The script builds, installs, tests and starts the app; it needs no administrator rights and no preinstalled .NET. When it finishes, relay the `== SONUÇ` (result) section to the user. If the API key is missing, ask the user to run the `cmdkey` command from that guide in their own terminal; do not have the key typed into the chat.

## Development

- macOS: `./scripts/test.sh`, `./scripts/build-app.sh`
- The Windows version also builds and tests on macOS: `./windows/scripts/build.sh`
- The Windows-only parts are tested on GitHub Actions with `GlanceHUD.exe --selftest` (`.github/workflows/windows.yml`).
