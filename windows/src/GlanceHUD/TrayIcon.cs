using System;
using System.Windows.Forms;
using GlanceCore;

namespace GlanceHUD;

/// <summary>
/// Notification-area icon: the app has no window in the taskbar, so this is the visible way to reach settings or
/// quit. Right-click opens the menu (the Mac menu bar item opens it on any click).
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    public sealed record Actions(
        Action Trigger,
        Action Toggle,
        Action Calibrate,
        Action CaptureFullScreen,
        Action OpenConfig,
        Action Quit);

    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu;

    public TrayIcon(Actions actions)
    {
        _menu = new ContextMenuStrip();
        _menu.Items.Add(Item(UIText.MenuTrigger, actions.Trigger));
        _menu.Items.Add(Item(UIText.MenuToggle, actions.Toggle));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(Item(UIText.MenuCalibrate, actions.Calibrate));
        _menu.Items.Add(Item(UIText.MenuFullScreen, actions.CaptureFullScreen));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(Item(UIText.MenuOpenConfig, actions.OpenConfig));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(Item(UIText.MenuQuit, actions.Quit));

        _icon = new NotifyIcon
        {
            // #2578B0, the same blue as the Mac menu bar icon.
            Icon = AppIcon.Load(SystemInformation.SmallIconSize),
            Text = "GlanceHUD",
            ContextMenuStrip = _menu,
            Visible = true,
        };
    }

    private static ToolStripMenuItem Item(string title, Action action)
    {
        var item = new ToolStripMenuItem(title);
        item.Click += (_, _) =>
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                Log.Error($"Menu action '{title}' failed", e);
            }
        };
        return item;
    }

    public void Dispose()
    {
        // Hide first, or the icon lingers in the notification area until the mouse passes over it.
        _icon.Visible = false;
        _icon.Icon?.Dispose();
        _icon.Dispose();
        _menu.Dispose();
    }
}
