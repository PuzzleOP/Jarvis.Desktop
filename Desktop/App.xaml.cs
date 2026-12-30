using System.Windows;

namespace Jarvis.Desktop;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (MainWindow != null) return;
        try { new MainWindow().Show(); }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, "Jarvis could not start", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }
}
