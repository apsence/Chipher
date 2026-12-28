using System;
using System.IO;
using System.Text;
using System.Text.Json;
using Chipher.Resources;
using Microsoft.Win32;

namespace Chipher.Services;

public enum NativeHostStatus
{
    Disabled,            // AutofillEnabled = false
    ExtensionNotSet,     // нет ExtensionId в settings
    NotRegistered,       // нет ключа реестра
    ManifestMissing,     // ключ есть, файла нет
    ExeMissing,          // manifest есть, exe по пути нет
    OriginMismatch,      // allowed_origins не содержит extension id
    PipeStopped,         // всё ок, но AutofillPipeServer не запущен
    Ready
}

public static class NativeHostRegistration
{
    private const string HostName = "com.chipher.autofill";
    private const string RegistryPath =
        @"Software\Google\Chrome\NativeMessagingHosts\" + HostName;

    public static string ManifestPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Chipher", "com.chipher.autofill.json");

    public static string NativeHostExePath => Path.Combine(
        AppContext.BaseDirectory, "Chipher.NativeHost.exe");

    public static NativeHostStatus GetStatus(out string? detail)
    {
        detail = null;

        if (!SettingsService.Current.AutofillEnabled)
            return NativeHostStatus.Disabled;

        var extId = SettingsService.Current.ExtensionId;
        if (string.IsNullOrWhiteSpace(extId))
            return NativeHostStatus.ExtensionNotSet;

        string? manifestPath;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RegistryPath, writable: false);
            manifestPath = key?.GetValue(null) as string;
        }
        catch (Exception ex)
        {
            detail = ex.Message;
            return NativeHostStatus.NotRegistered;
        }

        if (string.IsNullOrWhiteSpace(manifestPath) || !File.Exists(manifestPath))
            return NativeHostStatus.NotRegistered;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
            var root = doc.RootElement;

            var exePath = root.TryGetProperty("path", out var p) ? p.GetString() : null;
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            {
                detail = exePath;
                return NativeHostStatus.ExeMissing;
            }

            var origin = $"chrome-extension://{extId}/";
            var hasOrigin = false;
            if (root.TryGetProperty("allowed_origins", out var origins) &&
                origins.ValueKind == JsonValueKind.Array)
            {
                foreach (var o in origins.EnumerateArray())
                {
                    if (string.Equals(o.GetString(), origin, StringComparison.OrdinalIgnoreCase))
                    {
                        hasOrigin = true;
                        break;
                    }
                }
            }

            if (!hasOrigin)
            {
                detail = origin;
                return NativeHostStatus.OriginMismatch;
            }
        }
        catch (Exception ex)
        {
            detail = ex.Message;
            return NativeHostStatus.ManifestMissing;
        }

        if (!AutofillPipeServer.IsRunning)
            return NativeHostStatus.PipeStopped;

        return NativeHostStatus.Ready;
    }

    /// <summary>Записать manifest и ключ реестра.</summary>
    public static void Register(string extensionId)
    {
        if (string.IsNullOrWhiteSpace(extensionId))
            throw new ArgumentException("Extension ID is required", nameof(extensionId));

        var exePath = NativeHostExePath;
        if (!File.Exists(exePath))
            throw new FileNotFoundException("Chipher.NativeHost.exe not found", exePath);

        Directory.CreateDirectory(Path.GetDirectoryName(ManifestPath)!);

        var manifest = new
        {
            name = HostName,
            description = "Chipher Native Messaging Host",
            path = exePath,
            type = "stdio",
            allowed_origins = new[] { $"chrome-extension://{extensionId}/" }
        };

        var json = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(ManifestPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        using var key = Registry.CurrentUser.CreateSubKey(RegistryPath);
        key.SetValue(null, ManifestPath, RegistryValueKind.String);
    }

    public static void Unregister()
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(RegistryPath, throwOnMissingSubKey: false); }
        catch { }
        try { if (File.Exists(ManifestPath)) File.Delete(ManifestPath); }
        catch { }
    }
}
