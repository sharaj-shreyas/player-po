using System.Windows;
using System.Windows.Threading;

namespace PlayerPo;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUnhandledException;
        UI.ThemeManager.Apply(UI.ThemeManager.Find(Core.AppSettings.Load().Theme));
        base.OnStartup(e);
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(e.Exception.Message, "Player Po", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
