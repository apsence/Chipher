using System;
using System.Threading;
using System.Threading.Tasks;
using Chipher.Logging;
using Velopack;
using Velopack.Exceptions;
using Velopack.Sources;

namespace Chipher.Services;

public static class UpdateService
{
    private static readonly UpdateManager Manager = new(
        new GithubSource("https://github.com/apsence/Chipher", null, false));

    private static CancellationTokenSource? _cts;
    private static Task? _loop;

    /// <summary>Последнее найденное обновление (для UI при повторном открытии настроек).</summary>
    public static UpdateInfo? LastKnownUpdate { get; private set; }

    /// <summary>Событие приходит из фонового потока — UI должен использовать Dispatcher.</summary>
    public static event Action<UpdateInfo?>? UpdateAvailabilityChanged;

    public static void StartBackgroundChecks(bool autoUpdate)
    {
        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => CheckLoopAsync(autoUpdate, _cts.Token));
    }

    public static void Stop() => _cts?.Cancel();

    private static async Task CheckLoopAsync(bool autoUpdate, CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromSeconds(45), ct);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var info = await Manager.CheckForUpdatesAsync();
                SetLastKnownUpdate(info);

                if (info is not null && autoUpdate)
                {
                    await Manager.DownloadUpdatesAsync(info);
                    Manager.ApplyUpdatesAndRestart(info);
                }
            }
            catch (NotInstalledException)
            {
                // Запуск из bin/Debug — не ошибка, просто не проверяем
            }
            catch (Exception ex)
            {
                Logs.For("app").Error("Фоновая проверка обновлений не удалась", ex);
            }

            await Task.Delay(TimeSpan.FromHours(4), ct);
        }
    }

    /// <summary>Ручная проверка по кнопке — всегда свежая.</summary>
    public static async Task<UpdateInfo?> CheckNowAsync()
    {
        var info = await Manager.CheckForUpdatesAsync();
        LastKnownUpdate = info;   // без события — клик-обработчик сам управляет текстом
        return info;
    }

    public static async Task DownloadAndApplyAsync(UpdateInfo info)
    {
        await Manager.DownloadUpdatesAsync(info);
        Manager.ApplyUpdatesAndRestart(info);
    }

    private static void SetLastKnownUpdate(UpdateInfo? info)
    {
        LastKnownUpdate = info;
        UpdateAvailabilityChanged?.Invoke(info);
    }
}
