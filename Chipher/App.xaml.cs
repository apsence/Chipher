using System.Windows;
using Chipher.Data;
using Chipher.Helpers;
using Chipher.Logging;
using Chipher.Resources;
using Chipher.Services;
using Chipher.Views;
using Velopack;

namespace Chipher;

/// <summary>
///     Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    private static string[] _startupArgs = Array.Empty<string>();

    [STAThread]
    public static void Main(string[] args)
    {
        _startupArgs = args;
        
        // Обязательно первым: обрабатывает хуки установки/обновления/удаления.
        // При хуке Velopack сам завершит процесс внутри Run().
        VelopackApp.Build().Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
    
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var s = SettingsService.Current;
        ThemeManager.Apply(s.Theme);
        Logs.VerboseEnabled = s.VerboseLogging;
        
        // Фактический запуск Windows + оба флага настройки
        bool isAutostartLaunch = IsAutostartLaunch;
        bool startMinimized = isAutostartLaunch && s.AutoStart && s.StartMinimized;
        
        if(s.MinimizeToTray || s.StartMinimized) TrayIconService.Initialize();
        
        DatabaseService.Initialize();

        ClipboardClearService.Start(s.ClipboardClearSeconds);
        AutoLockService.Start(s.AutoLockSeconds);
        
        // Стартуем только если разрешено в настройках.
        // Дальше переключатель в SettingsView управляет этим в рантайме.
        if (s.AutofillEnabled)
            AutofillPipeServer.Start();

        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        if (startMinimized)
        {
            // Старт в трее: никаких окон. Вход и MainWindow — по «Показать» из трея.
            return;
        }
        
        var login = new LoginView();
        if (login.ShowDialog() == true)
        {
            var mainWindow = new MainWindow();
            MainWindow = mainWindow;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            mainWindow.Show();
            UpdateService.StartBackgroundChecks(SettingsService.Current.AutoUpdateEnabled);
        }
        else
        {
            Shutdown();
        }
        
    }
    
    protected override void OnExit(ExitEventArgs e)
    {
        ClipboardClearService.Stop();
        AutoLockService.Stop();
        AutofillPipeServer.Stop();
        UpdateService.Stop();
        base.OnExit(e);
    }
    
    private static bool IsAutostartLaunch =>
        _startupArgs.Any(a => string.Equals(a, "--autostart", StringComparison.OrdinalIgnoreCase));
}
