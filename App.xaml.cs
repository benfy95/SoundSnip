using System.Windows;
using SoundSnip.Views;

namespace SoundSnip;

public partial class App : System.Windows.Application
{
    private FloatingBarWindow? _mainBar;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mainBar = new FloatingBarWindow();
        MainWindow = _mainBar;
        _mainBar.Show();
    }
}
