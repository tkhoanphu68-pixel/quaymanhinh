namespace ScreenRec;
public partial class App : Microsoft.UI.Xaml.Application
{
    MainWindow window;
    public App() => InitializeComponent();
    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args) { window = new MainWindow(); window.Activate(); }
}
