using System.Windows;

namespace PenKit;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, ex) =>
        {
            Log.Write("UNHANDLED " + ex.Exception);
            MessageBox.Show(ex.Exception.Message, "PenKit error", MessageBoxButton.OK, MessageBoxImage.Error);
            ex.Handled = true;
        };
        base.OnStartup(e);
    }
}
