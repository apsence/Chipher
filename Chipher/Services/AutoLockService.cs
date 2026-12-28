using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Chipher.Logging;
using Chipher.Views;

namespace Chipher.Services;

public static class AutoLockService
{
    private static readonly FileLogger Log = Logs.For("app");

    private static CancellationTokenSource? _cts;
    private static Task? _loopTask;
    private static int _timeoutSeconds;
    private static int _isLocking; // 0/1 через Interlocked

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    public static void Start(int timeoutSeconds)
    {
        _timeoutSeconds = timeoutSeconds;
        if (_cts is not null) return;

        _cts = new CancellationTokenSource();
        _loopTask = Task.Run(() => RunLoopAsync(_cts.Token), _cts.Token);
        Log.Info($"AutoLockService started (timeout={timeoutSeconds}s)");
    }

    public static void UpdateTimeout(int timeoutSeconds)
    {
        _timeoutSeconds = timeoutSeconds;
        if (timeoutSeconds <= 0)
            Interlocked.Exchange(ref _isLocking, 0);
    }

    private static async Task RunLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
                CheckIdle();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log.Error("AutoLockService loop failed", ex);
        }
    }

    private static void CheckIdle()
    {
        int timeout = _timeoutSeconds;
        if (timeout <= 0) return;
        if (AuthService.CurrentUserId == 0) return; // не залогинен или уже на экране входа

        if (Interlocked.CompareExchange(ref _isLocking, 1, 0) != 0) return;

        try
        {
            uint idleMs = GetIdleMilliseconds();
            if ((long)idleMs < (long)timeout * 1000)
            {
                Interlocked.Exchange(ref _isLocking, 0);
                return;
            }

            var app = Application.Current;
            if (app?.MainWindow is null || !app.MainWindow.IsVisible)
            {
                Interlocked.Exchange(ref _isLocking, 0);
                return;
            }

            Log.Info($"Auto-lock triggered after {idleMs / 1000}s idle");
            app.Dispatcher.InvokeAsync(LockApplication);
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref _isLocking, 0);
            Log.Error("Auto-lock check failed", ex);
        }
    }

    private static uint GetIdleMilliseconds()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return 0;
        return unchecked((uint)Environment.TickCount - info.dwTime);
    }

    private static void LockApplication()
    {
        try
        {
            var app = Application.Current;
            var main = app?.MainWindow;
            if (app is null || main is null) return;

            // Закрываем модальные окна поверх MainWindow (редактирование/подтверждение)
            var ownedDialogs = app.Windows.OfType<Window>()
                .Where(w => w != main && w.Owner == main && w.IsVisible)
                .ToList();
            foreach (var dialog in ownedDialogs)
                dialog.Close();

            if (main.WindowState == WindowState.Minimized)
                main.WindowState = WindowState.Normal;
            main.Activate();

            AuthService.ClearSession();

            var login = new LoginView
            {
                Owner = main,
                ShowInTaskbar = false
            };

            if (login.ShowDialog() != true)
            {
                Log.Info("Lock dialog cancelled — shutting down");
                app.Shutdown();
                return;
            }

            Log.Info("Unlocked after idle lock");
            Interlocked.Exchange(ref _isLocking, 0);
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref _isLocking, 0);
            Log.Error("LockApplication failed", ex);
        }
    }

    public static void Stop()
    {
        var cts = _cts;
        _cts = null;
        _loopTask = null;
        if (cts is null) return;

        cts.Cancel();
        cts.Dispose();
    }
}
