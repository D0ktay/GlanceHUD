using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using GlanceCore;

namespace GlanceHUD;

/// <summary>The counterpart of the Mac AppDelegate: wires config, HUD, controller, hotkeys and tray together.</summary>
internal sealed class AppHost : IDisposable
{
    private readonly Application _app;
    private readonly ConfigStore _store = new(ConfigStore.DefaultPath);
    private AppConfig _config = AppConfig.Default;
    private HotKeyCenter? _hotKeys;
    private HudWindow? _hud;
    private AssistantController? _controller;
    private TrayIcon? _tray;
    private CalibrationWindow? _calibration;

    public AppHost(Application app)
    {
        _app = app;
    }

    /// <summary>applicationDidFinishLaunching: seed and load the config, register hotkeys, report problems.</summary>
    public void Start()
    {
        var problems = new List<string>();
        try
        {
            _store.WriteDefaultIfMissing();
        }
        catch (Exception e)
        {
            Log.Error("Could not write default config", e);
        }
        var loaded = _store.Load();
        _config = loaded.Config;
        if (loaded.Warning is { } warning) problems.Add(warning);

        var hud = new HudWindow(() => _config);
        var controller = new AssistantController(new ScreenCapturer(), new ApiClient(), hud, new DelayScheduler(),
            ReloadSettings);
        _hud = hud;
        _controller = controller;

        var hotKeys = new HotKeyCenter();
        _hotKeys = hotKeys;
        void Register(HotKeySpec spec, Action action)
        {
            var status = hotKeys.Register(spec, action);
            if (status == 0) return;
            Log.Error($"Could not register {spec.Label} (vk 0x{spec.VirtualKey:X2}): error {status}");
            problems.Add(UIText.HotKeyFailed(spec.Label, status));
        }

        Register(HotKeySpec.Trigger, () => _ = controller.Trigger());
        // The Turkish-Q "İ/i" key, only if it is a key of its own on the current layout.
        var alternateKey = KeyboardLayout.VirtualKeyForScanCode(HotKeySpec.TriggerAlternate.ScanCode);
        if (HotKeyPlan.Alternate(alternateKey) is { } alternate)
            Register(alternate, () => _ = controller.Trigger());
        Register(HotKeySpec.Toggle, controller.ToggleVisibility);
        Register(HotKeySpec.FontLarger, () => ChangeFontSize(size => AppConfig.SteppedFontSize(size, 1)));
        Register(HotKeySpec.FontSmaller, () => ChangeFontSize(size => AppConfig.SteppedFontSize(size, -1)));
        Register(HotKeySpec.FontReset, () => ChangeFontSize(_ => AppConfig.BaseFontSize));
        Register(HotKeySpec.CornerToggle, ToggleCorner);
        Register(HotKeySpec.Quit, Quit);

        if (ReloadSettings().ApiKey is null) problems.Add(UIText.MissingApiKey(_config.Provider));

        if (_config.ShowMenuBarIcon)
        {
            _tray = new TrayIcon(new TrayIcon.Actions(
                Trigger: () => _ = controller.Trigger(),
                Toggle: controller.ToggleVisibility,
                Calibrate: CalibrateFromMenu,
                CaptureFullScreen: CaptureFullScreen,
                OpenConfig: OpenConfig,
                Quit: Quit));
        }

        if (problems.Count == 0) controller.ShowNotice(UIText.Ready, 4);
        else controller.ShowNotice(string.Join("\n\n", problems), 20);
    }

    /// <summary><c>GlanceHUD --calibrate</c>: only the region picker; saves the result and quits.</summary>
    public void RunCalibrationOnly()
    {
        RunCalibration(rect =>
        {
            if (rect is not null)
            {
                try
                {
                    _store.WriteCaptureRect(rect);
                }
                catch (Exception e)
                {
                    Log.Error("Could not save capture region", e);
                }
            }
            _app.Shutdown();
        });
    }

    /// <summary>Re-read on every trigger, so edits to the config file apply without a restart.</summary>
    private AssistantController.Settings ReloadSettings()
    {
        var loaded = _store.Load();
        _config = loaded.Config;
        var key = ApiKeySource.Resolve(_config.Provider, Environment.GetEnvironmentVariable, CredentialStore.ReadApiKey,
            _config);
        return new AssistantController.Settings(_config, key, loaded.Warning);
    }

    /// <summary>Saves the new size to the config file, so it sticks, and redraws the HUD if it is up.</summary>
    private void ChangeFontSize(Func<double, double> newSize)
    {
        var current = _store.Load().Config.FontSize;
        var next = newSize(current);
        if (next == current) return;
        try
        {
            _store.WriteFontSize(next);
        }
        catch (Exception e)
        {
            Log.Error("Could not save font size", e);
            return;
        }
        _config = _store.Load().Config;
        _hud?.Restyle();
    }

    /// <summary>Ctrl+Alt+→: moves the text to the other bottom corner, saves the choice and redraws the HUD.</summary>
    private void ToggleCorner()
    {
        var onLeft = !_store.Load().Config.HudOnLeft;
        try
        {
            _store.WriteHudOnLeft(onLeft);
        }
        catch (Exception e)
        {
            Log.Error("Could not save HUD corner", e);
            return;
        }
        _config = _store.Load().Config;
        _hud?.Restyle();
    }

    /// <summary>Opens the region picker on the primary monitor; <paramref name="finish"/> gets the rect, or null if cancelled.</summary>
    private void RunCalibration(Action<CaptureRect?> finish)
    {
        if (_calibration is not null)
        {
            _calibration.Activate();
            return;
        }
        var window = new CalibrationWindow(rect =>
        {
            _calibration = null;
            finish(rect);
        });
        _calibration = window;
        window.Begin();
    }

    private void CalibrateFromMenu()
    {
        RunCalibration(rect =>
        {
            if (rect is null) return;
            try
            {
                _store.WriteCaptureRect(rect);
                _controller?.ShowNotice(UIText.RegionSaved, 6);
            }
            catch (Exception e)
            {
                Log.Error("Could not save capture region", e);
                _controller?.ShowNotice(UIText.RegionFailed, 6);
            }
        });
    }

    private void CaptureFullScreen()
    {
        try
        {
            _store.WriteCaptureRect(null);
            _controller?.ShowNotice(UIText.RegionCleared, 5);
        }
        catch (Exception e)
        {
            Log.Error("Could not clear capture region", e);
            _controller?.ShowNotice(UIText.RegionFailed, 5);
        }
    }

    /// <summary>Opens the config file in the default editor for .json, or Notepad if that fails.</summary>
    private void OpenConfig()
    {
        try
        {
            _store.WriteDefaultIfMissing();
        }
        catch (Exception e)
        {
            Log.Error("Could not write default config", e);
        }
        try
        {
            Process.Start(new ProcessStartInfo(_store.FilePath) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e)
        {
            Log.Info($"No default app for the config file ({e.Message}); opening it in Notepad");
            try
            {
                var notepad = new ProcessStartInfo("notepad.exe") { UseShellExecute = false };
                notepad.ArgumentList.Add(_store.FilePath);
                Process.Start(notepad)?.Dispose();
            }
            catch (Exception inner)
            {
                Log.Error("Could not open the config file", inner);
            }
        }
    }

    private void Quit() => _app.Shutdown();

    public void Dispose()
    {
        _tray?.Dispose();
        _tray = null;
        _hotKeys?.Dispose();
        _hotKeys = null;
    }
}
