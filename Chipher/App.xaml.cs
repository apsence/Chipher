using System.Windows;
using Chipher.Data;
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

    [STAThread]
    public static void Main(string[] args)
    {
        // Обязательно первым: обрабатывает хуки установки/обновления/удаления.
        // При хуке Velopack сам завершит процесс внутри Run().
        // VelopackApp.Build().Run();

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
        
        bool startMinimized = s.StartMinimized && s.AutoStart;
        
        if(s.MinimizeToTray || s.StartMinimized) TrayIconService.Initialize();
        
        DatabaseService.Initialize();

        ClipboardClearService.Start(s.ClipboardClearSeconds);
        AutoLockService.Start(s.AutoLockSeconds);
        
        // Стартуем только если разрешено в настройках.
        // Дальше переключатель в SettingsView управляет этим в рантайме.
        if (s.AutofillEnabled)
            AutofillPipeServer.Start();

        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var login = new LoginView();
        if (login.ShowDialog() == true)
        {
            var mainWindow = new MainWindow();
            MainWindow = mainWindow;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            mainWindow.Show();
            if (startMinimized)
            {
                // После успешного входа скрываем главное окно в трей
                mainWindow.Loaded += (_, _) => mainWindow.Hide();
            }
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
        base.OnExit(e);
    }
}
