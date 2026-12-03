using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using GlanceCore;

namespace GlanceHUD;

internal static class Program
{
    /// <summary>Per user session: a second launch would fail to register the hotkeys anyway.</summary>
    private const string SingleInstanceName = @"Local\GlanceHUD.SingleInstance";

    [STAThread]
    private static int Main(string[] args)
    {
        // app.manifest already asks for per-monitor-v2 DPI awareness; this is a fallback in case the exe ever
        // ships without the manifest. When the manifest has set it, the call fails harmlessly (ERROR_ACCESS_DENIED).
        NativeMethods.SetProcessDpiAwarenessContext(NativeMethods.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Error("Unhandled exception" + (e.IsTerminating ? " (terminating)" : ""), e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("Unobserved task exception", e.Exception);
            e.SetObserved();
        };
        // WinForms (tray menu) would otherwise replace WPF's DispatcherSynchronizationContext on the UI thread.
        System.Windows.Forms.WindowsFormsSynchronizationContext.AutoInstall = false;

        // `GlanceHUD --snapshot out.png` renders a sample HUD to a PNG and exits.
        var snapshot = Array.IndexOf(args, "--snapshot");
        if (snapshot >= 0 && snapshot + 1 < args.Length)
            return Snapshot.Write(args[snapshot + 1]) ? 0 : 1;

        // `GlanceHUD --set-provider gemini` writes the provider into the config file and exits (used by the installer).
        var setProvider = Array.IndexOf(args, "--set-provider");
        if (setProvider >= 0)
            return SetProvider(setProvider + 1 < args.Length ? args[setProvider + 1] : null);

        // `GlanceHUD --selftest report.txt` checks the Windows-only parts against the real desktop and exits.
        var selfTest = Array.IndexOf(args, "--selftest");
        if (selfTest >= 0 && selfTest + 1 < args.Length)
            return SelfTest.Run(args[selfTest + 1]);

        // `GlanceHUD --calibrate` shows only the region picker, saves the result and quits. It may run next to
        // the main instance: it only writes the config file.
        var calibrateOnly = args.Contains("--calibrate");
        Mutex? instance = null;
        if (!calibrateOnly)
        {
            instance = new Mutex(initiallyOwned: true, SingleInstanceName, out var createdNew);
            if (!createdNew)
            {
                instance.Dispose();
                return 0;
            }
        }

        try
        {
            System.Windows.Forms.Application.EnableVisualStyles();
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.DispatcherUnhandledException += (_, e) =>
            {
                Log.Error("Unhandled UI exception", e.Exception);
                // A background helper should keep running rather than vanish over one failed action.
                e.Handled = true;
            };
            var host = new AppHost(app);
            app.Startup += (_, _) =>
            {
                if (calibrateOnly) host.RunCalibrationOnly();
                else host.Start();
            };
            app.Exit += (_, _) => host.Dispose();
            return app.Run();
        }
        catch (Exception e)
        {
            Log.Error("Fatal error", e);
            return 1;
        }
        finally
        {
            if (instance is not null)
            {
                instance.ReleaseMutex();
                instance.Dispose();
            }
        }
    }

    /// <summary>
    /// Writes <c>provider</c> into the config file through <see cref="ConfigStore"/> (creating the file if missing,
    /// keeping every other key). 0 on success, 2 for a missing or unknown name, 1 if the file could not be written.
    /// It may run next to the main instance, which reads the file again on every request.
    /// </summary>
    private static int SetProvider(string? name)
    {
        if (ProviderInfo.Parse(name) is not { } provider)
        {
            Log.Error($"--set-provider: unknown provider \"{name}\" (expected claude, openai or gemini)");
            return 2;
        }
        try
        {
            new ConfigStore(ConfigStore.DefaultPath).WriteProvider(provider);
            Log.Info($"Provider set to {provider.Id()}");
            return 0;
        }
        catch (Exception e)
        {
            Log.Error("--set-provider: could not write the config file", e);
            return 1;
        }
    }
}
