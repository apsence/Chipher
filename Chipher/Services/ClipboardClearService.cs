using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Chipher.Logging;

namespace Chipher.Services;

public static class ClipboardClearService
{
    private static readonly FileLogger Log = Logs.For("app");
    private static readonly object Sync = new();

    private static CancellationTokenSource? _cts;
    private static Task? _loopTask;

    private static int _clearAfterSeconds;
    private static string? _pendingText;
    private static long _copiedTimestamp;
    private static int _retryCount;

    public static void Start(int clearAfterSeconds)
    {
        UpdateTimeout(clearAfterSeconds);
        if (_cts is not null) return;

        _cts = new CancellationTokenSource();
        _loopTask = Task.Run(() => RunLoopAsync(_cts.Token), _cts.Token);
        Log.Info($"ClipboardClearService started (timeout={clearAfterSeconds}s)");
    }

    public static void UpdateTimeout(int clearAfterSeconds)
    {
        lock (Sync)
        {
            _clearAfterSeconds = clearAfterSeconds;
            if (clearAfterSeconds <= 0)
            {
                _pendingText = null;
                _retryCount = 0;
            }
        }
    }

    /// <summary>Вызывать в UI-потоке сразу после Clipboard.SetText(password).</summary>
    public static void NotifyCopied(string text)
    {
        if (string.IsNullOrEmpty(text)) return;

        lock (Sync)
        {
            if (_clearAfterSeconds <= 0) return;
            _pendingText = text;
            _copiedTimestamp = Stopwatch.GetTimestamp();
            _retryCount = 0;
        }
    }

    private static async Task RunLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
                await CheckAndClearAsync();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log.Error("ClipboardClearService loop failed", ex);
        }
    }

    private static async Task CheckAndClearAsync()
    {
        string? textToClear;

        lock (Sync)
        {
            if (_clearAfterSeconds <= 0 || _pendingText is null) return;

            var elapsed = Stopwatch.GetElapsedTime(_copiedTimestamp);
            if (elapsed.TotalSeconds < _clearAfterSeconds) return;

            textToClear = _pendingText;
        }

        var app = Application.Current;
        if (app is null) return;

        bool done;
        try
        {
            done = await app.Dispatcher.InvokeAsync(
                () => TryClearOnUiThread(textToClear),
                DispatcherPriority.Background);
        }
        catch (Exception ex)
        {
            Log.Warn($"ClipboardClear dispatcher error: {ex.Message}");
            done = false;
        }

        lock (Sync)
        {
            if (done && ReferenceEquals(_pendingText, textToClear))
            {
                _pendingText = null;
                _retryCount = 0;
            }
            else if (!done)
            {
                // Буфер занят другим процессом — пробуем ещё ~10 секунд
                if (++_retryCount > 20)
                {
                    _pendingText = null;
                    _retryCount = 0;
                    Log.Warn("Clipboard could not be cleared after retries");
                }
            }
        }
    }

    private static bool TryClearOnUiThread(string expectedText)
    {
        try
        {
            if (Clipboard.ContainsText() && Clipboard.GetText() == expectedText)
            {
                Clipboard.Clear();
                Log.Info("Clipboard cleared by timeout");
            }
            return true;
        }
        catch (COMException ex)
        {
            Log.Warn($"Clipboard locked (COMException 0x{ex.HResult:X8}), will retry");
            return false;
        }
        catch (Exception ex)
        {
            Log.Warn($"Clipboard clear failed: {ex.Message}");
            return false;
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
        lock (Sync) { _pendingText = null; _retryCount = 0; }
    }
}
