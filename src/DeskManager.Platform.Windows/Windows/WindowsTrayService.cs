using DeskManager.Core.Windows;
using System.Drawing;
using System.Windows.Forms;

namespace DeskManager.Platform.Windows.Windows;

public sealed class WindowsTrayService : ITrayService
{
    private readonly NotifyIcon _notifyIcon;

    public WindowsTrayService()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("打开 DeskManager", null, (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add("暂停/恢复灵动岛", null, (_, _) => ToggleIslandRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty));
        _notifyIcon = new NotifyIcon
        {
            Text = "DeskManager",
            Icon = SystemIcons.Application,
            ContextMenuStrip = menu,
        };
        _notifyIcon.DoubleClick += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? OpenRequested;
    public event EventHandler? ToggleIslandRequested;
    public event EventHandler? ExitRequested;

    public void Show() => _notifyIcon.Visible = true;

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
    }
}
