using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media.Imaging;
using Chipher.Helpers;
using Chipher.Logging;
using Chipher.Resources;
using Chipher.Services;

namespace Chipher.Views;

public partial class SettingsView : UserControl
{
    private static readonly FileLogger Log = Logs.For("app");
    private bool _isInitializing;
    
    public SettingsView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        Loaded += (_, _) => SidebarIndicator.MoveTo(ApplicationTab, animate: false);
        Loaded += (_, _) => LoadSettingsToUi();
    }
    
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        LoadSettingsToUi();
        UpdateNativeHostCard();
        AutofillPipeServer.Changed += OnAutofillChanged;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        AutofillPipeServer.Changed -= OnAutofillChanged;
    }

    private void OnAutofillChanged()
    {
        // событие приходит из фонового потока
        Dispatcher.InvokeAsync(UpdateNativeHostCard);
    }
    
    private void LoadSettingsToUi()
    {
        _isInitializing = true;
        try
        {
            var s = SettingsService.Current;

            // Синхронизация флага с реальным состоянием реестра
            var inRegistry = StartupHelper.IsAutoStartEnabled();
            if (s.AutoStart != inRegistry)
            {
                s.AutoStart = inRegistry;
                SettingsService.Save();
            }

            AutofillToggle.IsChecked = AutofillPipeServer.IsRunning;
            AutoStartToggle.IsChecked = s.AutoStart;
            AutoUpdateToggle.IsChecked = s.AutoUpdateEnabled;
            VerboseLoggingToggle.IsChecked = s.VerboseLogging;
            StartMinimizedToggle.IsChecked = s.StartMinimized;
            MinimizeToTrayToggle.IsChecked = s.MinimizeToTray;
            

            WhiteThemeButton.IsChecked =
                string.Equals(s.Theme, "White", StringComparison.OrdinalIgnoreCase);
            MidnightThemeButton.IsChecked =
                string.Equals(s.Theme, "Midnight", StringComparison.OrdinalIgnoreCase);

            SelectComboByTag(ClipboardClearCombo, s.ClipboardClearSeconds);
            SelectComboByTag(AutoLockCombo, s.AutoLockSeconds);
        }
        finally
        {
            _isInitializing = false;
        }
    }

    private static void SelectComboByTag(ComboBox combo, int value)
    {
        foreach (var item in combo.Items)
        {
            if (item is ComboBoxItem { Tag: string tag } &&
                int.TryParse(tag, out var v) && v == value)
            {
                combo.SelectedItem = item;
                return;
            }
        }

        if (combo.Items.Count > 0 && combo.SelectedItem is null)
            combo.SelectedIndex = 0;
    }

    private static int? GetSelectedComboValue(ComboBox combo)
    {
        if (combo.SelectedItem is ComboBoxItem { Tag: string tag } &&
            int.TryParse(tag, out var value))
            return value;

        return null;
    }

    private void ThemeButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string theme }) return;

        SettingsService.Current.Theme = theme;
        SettingsService.Save();

        ThemeManager.Apply(theme);
        Logs.For("app").Info($"Theme changed to {theme}");
    }

    private void AutoUpdateToggle_Click(object sender, RoutedEventArgs e)
    {
        bool enabled = AutoUpdateToggle.IsChecked == true;
        try
        {
            SettingsService.Current.AutoUpdateEnabled = enabled;
            SettingsService.Save();
            Log.Info($"AutoUpdate = {enabled}");
        }
        catch (Exception ex)
        {
            Log.Error("Failed to change AutoUpdate", ex);
            
            AutoUpdateToggle.IsChecked = !enabled;
        }
    }
    
    private void AutoStartToggle_Click(object sender, RoutedEventArgs e)
    {
        bool enabled = AutoStartToggle.IsChecked == true;
        try
        {
            if (enabled) StartupHelper.EnableAutoStart();
            else StartupHelper.DisableAutoStart();

            SettingsService.Current.AutoStart = enabled;
            SettingsService.Save();
            Log.Info($"AutoStart = {enabled}");
        }
        catch (Exception ex)
        {
            Log.Error("Failed to change AutoStart", ex);

            // Откатываем UI, если реестр недоступен
            AutoStartToggle.IsChecked = !enabled;
        }
    }

    private void VerboseLoggingToggle_Click(object sender, RoutedEventArgs e)
    {
        bool enabled = VerboseLoggingToggle.IsChecked == true;

        SettingsService.Current.VerboseLogging = enabled;
        Logs.VerboseEnabled = enabled;
        SettingsService.Save();

        Log.Info($"VerboseLogging = {enabled}");
    }

    private void ClipboardClearCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;

        if (GetSelectedComboValue(ClipboardClearCombo) is int seconds)
        {
            SettingsService.Current.ClipboardClearSeconds = seconds;
            SettingsService.Save();
            ClipboardClearService.UpdateTimeout(seconds);
        }
    }

    private void AutoLockCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;

        if (GetSelectedComboValue(AutoLockCombo) is int seconds)
        {
            SettingsService.Current.AutoLockSeconds = seconds;
            SettingsService.Save();
            AutoLockService.UpdateTimeout(seconds);
        }
    }
    
    private void Category_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not string key) return;
        
        if (FindName(key + "Card") is FrameworkElement card)
        {
            var y = card.TransformToAncestor(SettingsStack)
                .Transform(new Point(0, 0)).Y;
            SettingsScroll.ScrollToVerticalOffset(y);
        }

        if (sender is UIElement el)
            SidebarIndicator.MoveTo(el, animate: true);
    }
    
    private void AutofillToggle_Click(object sender, RoutedEventArgs e)
    {
        bool enabled = AutofillToggle.IsChecked == true;

        SettingsService.Current.AutofillEnabled = enabled;
        SettingsService.Save();

        AutofillPipeServer.SetEnabled(enabled);
        UpdateNativeHostCard();
        Log.Info($"AutofillEnabled = {enabled}");
    }

    private void ResetSettingsButton_OnClick(object sender, RoutedEventArgs e)
    {
        var dialog = new ConfirmDialog(
            title: "Сбросить настройки?",
            message: "Будут сброшены настройки приложения: тема, автозапуск, запомненный email, " +
                     "таймеры, логирование и автозаполнение. Пароли, учётная запись и база данных " +
                     "не затрагиваются. Действие нельзя отменить.",
            confirmText: "Сбросить",
            cancelText: "Отменить")
        {
            Owner = Window.GetWindow(this)
        };

        if (dialog.ShowDialog() != true) return;

        try
        {
            SettingsService.ResetToDefaults();

            
            // NativeHostRegistration.Unregister();

            LoadSettingsToUi();      // обновить тумблеры/комбобоксы/тему в UI
            UpdateNativeHostCard();  // пересчитать статус Native Host

            Logs.For("app").Info("Settings reset to defaults");
        }
        catch (Exception ex)
        {
            Logs.For("app").Error("Failed to reset settings", ex);

            var alert = new Alert(
                "Ошибка",
                "Не удалось сбросить настройки:" + ex.Message,
                "Ок");
            
            alert.ShowDialog();
        }
    }

    // Открыть папку с логами (pipe/NativeHost)
    private void OpenLogFolderButton_OnClick(object sender, RoutedEventArgs e)
    {
        string pathFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Chipher", "Logs");

        if (Directory.Exists(pathFolder))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = pathFolder,
                UseShellExecute = true
            });
        }
        else
        {
           
            
            var alert = new Alert(
                "Ошибка",
                tb =>
                {
                    tb.Inlines.Add(new Run("Файл по пути: "));
                    InlineBadgeHelper.Append(tb, $" {pathFolder}");
                    tb.Inlines.Add(new Run("не найден"));
                },
                "Ок");
            
            alert.ShowDialog();
        }
    }
    
    private void UpdateNativeHostCard()
{
    var status = NativeHostRegistration.GetStatus(out var detail);
    var last = SettingsService.Current.LastAutofillUtc;

    string baseDesc = status switch
    {
        NativeHostStatus.Disabled =>
            "Автозаполнение отключено переключателем выше",
        NativeHostStatus.ExtensionNotSet =>
            "Укажите ID расширения Chrome, чтобы связать его с Chipher",
        NativeHostStatus.NotRegistered =>
            "Нажмите «Зарегистрировать» и перезапустите Chrome",
        NativeHostStatus.ManifestMissing =>
            "Файл манифеста не найден — требуется перерегистрация",
        NativeHostStatus.ExeMissing =>
            $"Chipher.NativeHost.exe не найден ({detail})",
        NativeHostStatus.OriginMismatch =>
            $"ID расширения не совпадает с allowed_origins ({detail})",
        NativeHostStatus.PipeStopped =>
            "Сервер автозаполнения не запущен",
        NativeHostStatus.Ready =>
            "Сервер запущен и готов к заполнению",
        _ => ""
    };

    if (status == NativeHostStatus.Ready && last.HasValue)
        baseDesc += $" · последнее заполнение: {FormatRelative(last.Value)}";

    NativeHostCard.Description = baseDesc;

    var (icon, title, buttonText, buttonVisible) = status switch
    {
        NativeHostStatus.Disabled =>
            ("settingsGrey.png", "Автозаполнение отключено", "", false),
        NativeHostStatus.ExtensionNotSet =>
            ("warning.png", "Расширение не привязано", "Указать ID", true),
        NativeHostStatus.NotRegistered =>
            ("warning.png", "Native Host не зарегистрирован", "Зарегистрировать", true),
        NativeHostStatus.ManifestMissing or NativeHostStatus.ExeMissing or NativeHostStatus.OriginMismatch =>
            ("error.png", "Native Host повреждён", "Перерегистрировать", true),
        NativeHostStatus.PipeStopped =>
            ("warning.png", "Сервер автозаполнения не запущен", "Перерегистрировать", true),
        NativeHostStatus.Ready =>
            ("successfully.png", "Native Host", "Перерегистрировать", true),
        _ => ("info.png", "Native Host", "Перерегистрировать", true)
    };

    NativeHostCard.Title = title;
    NativeHostCard.Icon = new BitmapImage(new Uri(
        $"pack://application:,,,/Chipher;component/Resources/Images/UI/{icon}"));

    NativeHostActionButton.Visibility = buttonVisible ? Visibility.Visible : Visibility.Collapsed;
    NativeHostActionText.Text = buttonText;
}

private static string FormatRelative(DateTime utc)
{
    var delta = DateTime.UtcNow - utc;
    if (delta.TotalMinutes < 1) return "только что";
    if (delta.TotalHours < 1) return $"{(int)delta.TotalMinutes} мин назад";
    if (delta.TotalDays < 1) return $"{(int)delta.TotalHours} ч назад";
    return $"{(int)delta.TotalDays} дн назад";
}

private void NativeHostActionButton_Click(object sender, RoutedEventArgs e)
{
    var extId = SettingsService.Current.ExtensionId;
    if (string.IsNullOrWhiteSpace(extId))
    {
        extId = PromptExtensionId();
        if (string.IsNullOrWhiteSpace(extId)) return;
        SettingsService.Current.ExtensionId = extId.Trim();
        SettingsService.Save();
    }

    try
    {
        NativeHostRegistration.Register(extId);
        Log.Info($"Native host registered for {extId}");
    }
    catch (Exception ex)
    {
        Log.Error("Native host registration failed", ex);
        var alert = new Alert("Ошибка регистрации Native Host", $"Не удалось зарегистрировать Native Host:  {ex} ", "Ок");
        alert.ShowDialog();
    }

    UpdateNativeHostCard();
}

private string? PromptExtensionId()
{
    var owner = Window.GetWindow(this);

    var dialog = new Input("ID расширения Chrome", "Сохранить")
    {
        Owner = owner,
        WindowStartupLocation = WindowStartupLocation.CenterOwner
    };

    // Подставить уже сохранённый ID, если он есть
    dialog.SetInitialText(SettingsService.Current.ExtensionId);

    if (dialog.ShowDialog() != true)
        return null;
    
    var extId = dialog.InputText.Trim();

    // Валидация формата: 32 символа a–p
    if (!Regex.IsMatch(extId, "^[a-p]{32}$"))
    {
        var alert = new Alert("Некорректный ID расширения", $"ID расширения должен состоять из 32 символов a–p.\nНайти его можно на chrome://extensions в режиме разработчика.", "Ок");
        alert.ShowDialog();
        return null;
    }

    return extId;
}

private void ChangeMasterPasswordButton_OnClick(object sender, RoutedEventArgs e)
{
    var dialog = new ChangeMasterPasswordView { Owner = Window.GetWindow(this) };
    if (dialog.ShowDialog() == true)
    {
        var alert = new Alert("Изменение мастер-пароля", "Мастер-пароль был успешно изменен", "Ок");
        alert.ShowDialog();
    }
}

private void MinimizeToTrayToggle_Click(object sender, RoutedEventArgs e)
{
    bool enabled = MinimizeToTrayToggle.IsChecked == true;

    SettingsService.Current.MinimizeToTray = enabled;
    SettingsService.Save();
    
    Log.Info($"MinimizeToTrayToggle = {enabled}");
}

private void StartMinimizedToggle_Click(object sender, RoutedEventArgs e)
{
    bool enabled = StartMinimizedToggle.IsChecked == true;

    SettingsService.Current.StartMinimized = enabled;
    SettingsService.Save();
    
    Log.Info($"StartMinimized = {enabled}");
}

private void GithubButton_Click(object sender, RoutedEventArgs e)
{
    const string url = "https://github.com/apsence/Chipher";
    OpenUrl(url);
}

private static void OpenUrl(string url)
{
    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
        (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
    {
        Logs.For("app").Warn($"Refused to open non-http(s) URL: {url}");
        return;
    }

    try
    {
        Process.Start(new ProcessStartInfo(uri.AbsoluteUri)
        {
            UseShellExecute = true
        });
    }
    catch (Exception ex)
    {
        Logs.For("app").Error($"Failed to open URL: {url}", ex);
    }
}
}
