using System.Windows;
using System.Windows.Threading;

namespace SteamIdle.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;
    }

    static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show("Ocurrió un error inesperado:\n\n" + e.Exception.Message,
            "Steam Idle Manager", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
