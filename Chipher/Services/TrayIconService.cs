using System.Windows;
using H.NotifyIcon;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Chipher.Views;

namespace Chipher.Services;

public static class TrayIconService
{
    private static TaskbarIcon? _trayIcon;

    public static void Initialize()
    {
        if (_trayIcon is not null) return;

        _trayIcon = new TaskbarIcon
        {
            ToolTipText = "Chipher — менеджер паролей",
            IconSource = new BitmapImage(new Uri(
                "pack://application:,,,/Chipher;component/Resources/Images/Window/app.ico"))
        };

        var menu = new ContextMenu();

        var showItem = new MenuItem { Header = "Показать Chipher" };
        showItem.Click += (_, _) => ShowMainWindow();

        var exitItem = new MenuItem { Header = "Выход" };
        exitItem.Click += (_, _) => ExitApplication();

        menu.Items.Add(showItem);
        menu.Items.Add(exitItem);

        _trayIcon.ContextMenu = menu;
        _trayIcon.TrayMouseDoubleClick += (_, _) => ShowMainWindow();

        _trayIcon.ForceCreate();
    }

    public static void ShowMainWindow()
    {
        var app = Application.Current;
        if (app is null) return;

        // Если ещё не вошли — сначала просим мастер-пароль
        if (AuthService.CurrentUserId == 0)
        {
            var login = new LoginView();
            if (login.ShowDialog() != true)
                return;
        }

        var main = app.MainWindow;
        if (main is null)
        {
            main = new MainWindow();
            app.MainWindow = main;
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
        }

        if (!main.IsVisible)
            main.Show();

        if (main.WindowState == WindowState.Minimized)
            main.WindowState = WindowState.Normal;

        main.Activate();
        main.Topmost = true;
        main.Topmost = false;
    }

    public static void ExitApplication()
    {
        MainWindow.RequestExit();
        _trayIcon?.Dispose();
        Application.Current.Shutdown();
    }
}
