using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Chipher.Helpers;
using Chipher.Logging;
using Chipher.Services;
using FluentValidation;

namespace Chipher.Views;

public partial class ChangeMasterPasswordView : Window
{
    private static readonly PasswordValidator Validator = new();

    public ChangeMasterPasswordView() => InitializeComponent();

    private void Header_DragMove(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    private void CancelButton_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private async void ChangeButton_Click(object sender, RoutedEventArgs e)
    {
        var current = CurrentInput.Password;
        var newPwd = NewInput.Password;
        var confirm = ConfirmInput.Password;

        if (string.IsNullOrEmpty(current)) { ShowError("Введите текущий мастер-пароль"); return; }

        var result = Validator.Validate(newPwd);
        if (!result.IsValid) { ShowError(result.Errors[0].ErrorMessage); return; }

        if (newPwd != confirm) { ShowError("Пароли не совпадают"); return; }
        if (newPwd == current) { ShowError("Новый пароль совпадает с текущим"); return; }

        var userId = AuthService.CurrentUserId;
        if (userId == 0) { ShowError("Сессия не активна"); return; }

        SetBusy(true);
        try
        {
            await Task.Run(() => MasterPasswordService.ChangeMasterPassword(userId, current, newPwd));
            DialogResult = true;
        }
        catch (Exception ex)
        {
            Logs.For("app").Error("ChangeMasterPassword failed", ex);
            ShowError(ex is InvalidOperationException ? ex.Message : "Не удалось изменить пароль");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void ShowError(string message)
    {
        HintTextBlock.Text = message;
        HintTextBlock.Foreground = (System.Windows.Media.Brush)FindResource("DangerBrush");
    }

    private void SetBusy(bool busy)
    {
        ChangeButton.IsEnabled = !busy;
        ChangeButton.Content = busy ? "Сохранение..." : "Изменить пароль";
        CurrentInput.IsEnabled = NewInput.IsEnabled = ConfirmInput.IsEnabled = !busy;
    }
}
