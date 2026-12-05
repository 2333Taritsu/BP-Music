using System.Windows;

namespace BPMusic;

public partial class App : Application
{
    private Mutex? _instance;

    protected override void OnStartup(StartupEventArgs e)
    {
        _instance = new Mutex(false, @"Local\BPMusic.Playlists", out bool firstInstance);
        if (!firstInstance)
        {
            MessageBox.Show("BP Music已在运行。", "BP Music");
            Shutdown();
            return;
        }

        base.OnStartup(e);
        var (settings, library) = PlayerSettings.Load();
        MainWindow = new MainWindow(settings, library);
        MainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _instance?.Dispose();
        base.OnExit(e);
    }
}
