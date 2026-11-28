using System.Drawing;
using System.Windows.Forms;

namespace SteamIdle.App;

/// <summary>
/// Icono en la bandeja del sistema (al lado del reloj). El programa sigue idleando
/// aunque la ventana este escondida ahi.
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    readonly NotifyIcon icon;
    readonly Action open;
    readonly Action exit;

    public TrayIcon(Action open, Action exit)
    {
        this.open = open;
        this.exit = exit;
        icon = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "Steam Idle Manager",
            Visible = true,
        };
        icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                open();
        };
        BuildMenu();
    }

    /// <summary>Rehace el menu con los textos del idioma actual.</summary>
    public void BuildMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(Loc.T("Tray_Open"), null, (_, _) => open());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Loc.T("Tray_Exit"), null, (_, _) => exit());
        var old = icon.ContextMenuStrip;
        icon.ContextMenuStrip = menu;
        old?.Dispose();
    }

    /// <summary>Texto al pasar el mouse por el icono (Windows corta en 127 caracteres).</summary>
    public void SetStatus(string status)
    {
        var text = "Steam Idle Manager\n" + status;
        icon.Text = text.Length > 127 ? text[..126] + "…" : text;
    }

    static Icon LoadIcon()
    {
        try
        {
            // El icono del propio .exe (app.ico).
            if (Environment.ProcessPath is { } exe && Icon.ExtractAssociatedIcon(exe) is { } fromExe)
                return fromExe;
        }
        catch (Exception) { }
        return SystemIcons.Application;
    }

    public void Dispose()
    {
        icon.Visible = false;
        icon.ContextMenuStrip?.Dispose();
        icon.Dispose();
    }
}
