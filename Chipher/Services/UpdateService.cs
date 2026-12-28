using System;
using System.Threading.Tasks;
using Velopack;
using Velopack.Exceptions;
using Velopack.Sources;

namespace Chipher.Services;

public static class UpdateService
{
    private static UpdateManager? _manager;

    private static UpdateManager Manager => _manager ??= new UpdateManager(
        new GithubSource("https://github.com/apsence/Chipher", accessToken: null, prerelease: false));

    /// <summary>Проверить наличие обновления. Возвращает null, если обновлений нет.</summary>
    public static async Task<UpdateInfo?> CheckAsync()
    {
        try
        {
            return await Manager.CheckForUpdatesAsync();
        }
        catch (NotInstalledException)
        {
            // Приложение запущено из bin/Debug, а не из установленной копии.
            // Проверка обновлений в этом режиме невозможна — это нормально.
            return null;
        }
    }

    public static async Task DownloadAsync(UpdateInfo info, Action<int>? progress = null)
    {
        await Manager.DownloadUpdatesAsync(info, progress);
    }

    public static void ApplyAndRestart(UpdateInfo info)
    {
        Manager.ApplyUpdatesAndRestart(info);
    }
}
