using System.IO;
using System.Text.Json;
using Chipher.Helpers;
using Chipher.Logging;
using Chipher.Services;

namespace Chipher.Resources;

public sealed class AppSettings
{
    public string Theme { get; set; } = "Midnight";        // "White" | "Midnight"
    public bool AutoStart { get; set; }
    public bool RememberEmail { get; set; }
    public string? LastEmail { get; set; } = string.Empty;
    public int ClipboardClearSeconds { get; set; } = 30;   // 0 = никогда
    public int AutoLockSeconds { get; set; } = 300;        // 0 = никогда
    public bool VerboseLogging { get; set; }
    public bool AutofillEnabled { get; set; }
    public bool AutoUpdateEnabled { get; set; }
    public bool MinimizeToTray { get; set; } = true;
    public bool StartMinimized { get; set; }
    public string? ExtensionId { get; set; } = string.Empty;
    public DateTime? LastAutofillUtc { get; set; }
}

public static class SettingsService
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Chipher", "settings.json");

    private static AppSettings? _current;
    public static AppSettings Current => _current ??= Load();

    private static AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new AppSettings();
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath))
                   ?? new AppSettings();
        }
        catch (Exception ex)
        {
            Logs.For("app").Error("Ошибка загрузки настроек", ex);
            return new AppSettings();
        }
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath,
                JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            Logs.For("app").Error("Ошибка сохранения настроек", ex);
        }
    }
    
    public static void ResetToDefaults()
    {
        _current = new AppSettings();
        Save();
        ApplyAllSettings();
    }
    
    private static void ApplyAllSettings()
    {
        // Реестр автозапуска
        if (Current.AutoStart) StartupHelper.EnableAutoStart();
        else StartupHelper.DisableAutoStart();

        // Сервисы
        ClipboardClearService.UpdateTimeout(Current.ClipboardClearSeconds);
        AutoLockService.UpdateTimeout(Current.AutoLockSeconds);
        Logs.VerboseEnabled = Current.VerboseLogging;
        AutofillPipeServer.SetEnabled(Current.AutofillEnabled);

        // Тема
        ThemeManager.Apply(Current.Theme);
    }
}
