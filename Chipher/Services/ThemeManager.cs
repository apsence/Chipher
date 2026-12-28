using System;
using System.Linq;
using System.Windows;

namespace Chipher.Services;

public static class ThemeManager
{
    private const string ThemesRoot = "pack://application:,,,/Chipher;component/Resources/Themes/";

    public static string CurrentTheme { get; private set; } = "Midnight";

    public static void Apply(string? theme)
    {
        theme = string.Equals(theme, "White", StringComparison.OrdinalIgnoreCase)
            ? "White"
            : "Midnight";

        var app = Application.Current;
        if (app is null) return;

        var merged = app.Resources.MergedDictionaries;

        // Удаляем ВСЕ ранее подключённые словари тем
        for (int i = merged.Count - 1; i >= 0; i--)
        {
            var src = merged[i].Source?.OriginalString ?? string.Empty;

            if (src.EndsWith("/Midnight.xaml", StringComparison.OrdinalIgnoreCase) ||
                src.EndsWith("/White.xaml", StringComparison.OrdinalIgnoreCase) ||
                src.Contains("/Resources/Themes/", StringComparison.OrdinalIgnoreCase))
            {
                merged.RemoveAt(i);
            }
        }

        var dict = new ResourceDictionary
        {
            Source = new Uri(ThemesRoot + theme + ".xaml", UriKind.Absolute)
        };

        // Добавляем в конец — словарь темы получает высший приоритет
        // и не перекрывается оставшимися словарями стилей.
        merged.Add(dict);

        CurrentTheme = theme;
    }
}
