using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Chipher.Data;
using Chipher.Logging;
using Chipher.Resources;

namespace Chipher.Services;

public static class AutofillPipeServer
{
    public static DateTime? LastSuccessUtc { get; private set; }
    public static event Action? Changed;
    
    private const string PipeName = "ChipherAutofillPipe";
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly FileLogger Log = Logs.For("pipe");
    private static readonly VaultRepository Repo = new();
    private static readonly object StateLock = new();

    private static CancellationTokenSource? _cts;
    private static Task? _runTask;

    public static bool IsRunning
    {
        get { lock (StateLock) { return _cts is not null; } }
    }

    /// <summary>Запуск (идемпотентный). Если уже запущен — ничего не делает.</summary>
    public static void Start()
    {
        lock (StateLock)
        {
            if (_cts is not null) return;

            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _runTask = Task.Run(() => RunAsync(ct), ct);
            Log.Info("Pipe server started", FileLogger.LogStyle.Section);
        }
    }

    /// <summary>Остановка с ожиданием завершения текущей обработки.</summary>
    public static void Stop()
    {
        CancellationTokenSource? cts;
        Task? task;

        lock (StateLock)
        {
            cts = _cts;
            task = _runTask;
            _cts = null;
            _runTask = null;
        }

        if (cts is null) return;

        try
        {
            cts.Cancel();
            try { task?.Wait(TimeSpan.FromSeconds(2)); }
            catch (AggregateException) { /* OperationCanceledException внутри — норма */ }
        }
        finally
        {
            cts.Dispose();
        }

        Log.Info("Pipe server stopped", FileLogger.LogStyle.Section);
    }

    public static void SetEnabled(bool enabled)
    {
        if (enabled) Start();
        else Stop();
    }

    private static async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    PipeName, PipeDirection.InOut, 5,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

                Log.Verbose("Waiting for connection...");

                try
                {
                    await server.WaitForConnectionAsync(ct);
                }
                catch (OperationCanceledException)
                {
                    break; // Stop() вызван, выходим
                }

                Log.Verbose("Client connected");
                await HandleClientAsync(server, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Log.Error($"EXCEPTION: {ex}");
            }
        }
    }

    private static async Task HandleClientAsync(NamedPipeServerStream server, CancellationToken ct)
    {
        try
        {
            using var reader = new StreamReader(server, Utf8NoBom, false, 1024, leaveOpen: true);
            using var writer = new StreamWriter(server, Utf8NoBom, 1024, leaveOpen: true) { AutoFlush = true };

            string? line;
            using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                readCts.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    line = await reader.ReadLineAsync(readCts.Token);
                }
                catch (OperationCanceledException)
                {
                    if (ct.IsCancellationRequested)
                        return; // сервер останавливают — не считаем это таймаутом
                    Log.Warn("Readline timeout — closing connection");
                    return;
                }
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                Log.Warn("Empty request, closing");
                return;
            }

            Log.Verbose($"Request: {line}");

            var req = JsonSerializer.Deserialize<AutofillRequest>(line, JsonOptions);
            if (req?.Domain is null)
            {
                await writer.WriteLineAsync(JsonSerializer.Serialize(new { error = "Не удалось определить сайт" }));
                return;
            }

            var response = Handle(req);
            await writer.WriteLineAsync(response);
        }
        catch (OperationCanceledException)
        {
            // Stop() посреди обработки — тихо выходим
        }
        catch (Exception ex)
        {
            Log.Error($"EXCEPTION in HandleClient: {ex}");
        }
    }

    private static string Handle(AutofillRequest req)
    {
        var userId = AuthService.CurrentUserId;
        var key = AuthService.CurrentEncryptionKey;

        if (userId == 0 || key is null || key.Length == 0)
        {
            Log.Info($"Handled domain={req.Domain}: not signed in");
            return JsonSerializer.Serialize(new { error = "Войдите в Chipher" });
        }

        var items = Repo.FindByHost(userId, req.Domain!);
        if (items.Count == 0)
        {
            Log.Info($"Handled domain={req.Domain}: no items");
            return JsonSerializer.Serialize(new { error = "Пароль для этого сайта не найден" });
        }

        LastSuccessUtc = DateTime.UtcNow;
        SettingsService.Current.LastAutofillUtc = LastSuccessUtc;
        SettingsService.Save();
        Changed?.Invoke();
        
        var result = items.Select(item => new
        {
            id = item.Id,
            siteName = item.SiteName,
            login = item.Login,
            password = CryptoService.DecryptVaultPassword(item.PasswordEncrypted, key)
        }).ToArray();

        Log.Info($"Handled domain={req.Domain}: {result.Length} item(s)");
        return JsonSerializer.Serialize(new { items = result });
    }

    private sealed record AutofillRequest(string? Domain);
}
