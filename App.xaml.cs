using System.IO;
using System.Windows;

namespace LolWpfApp;

public partial class App : Application
{
    private const string InstanceName = "LeagueHelper.SingleInstance";
    private EventWaitHandle? _showSignal;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Druga kopia podwajałaby automatyczne akcje - zamiast tego pokazujemy już działające okno
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName, out bool isFirst);
        if (!isFirst)
        {
            _showSignal.Set();
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            LogError(args.Exception);
            MessageBox.Show($"Unexpected error: {args.Exception.Message}\n\nDetails: {LogPath}",
                "League Helper", MessageBoxButton.OK, MessageBoxImage.Error);
        };

        var window = new MainWindow();
        MainWindow = window;
        ThreadPool.RegisterWaitForSingleObject(_showSignal,
            (_, _) => Dispatcher.BeginInvoke(window.ShowFromTray), null, Timeout.Infinite, executeOnlyOnce: false);
        window.Show();
    }

    private static string LogPath => Path.Combine(AppStorage.Folder, "error.log");

    private static void LogError(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(AppStorage.Folder);
            File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch { /* logowanie nie może wywrócić aplikacji */ }
    }
}
