using System;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Input;
using Chipher.Data;
using Chipher.Helpers;
using Chipher.Logging;
using Chipher.Resources;
using Chipher.Services;

namespace Chipher.Views;

public partial class RecoveryView : Window
{
    private enum Step { Email, Recovery, NewPassword }

    private readonly VaultRepository _repo = new();
    private readonly PasswordValidator _passwordValidator = new();

    private UserRecord? _user;
    private byte[]? _vaultKey;
    private Step _step = Step.Email;

    public RecoveryView(string? email = null)
    {
        InitializeComponent();

        if (!string.IsNullOrWhiteSpace(email))
            EmailBox.Text = email;

        UpdateStepUi();
        Loaded += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(EmailBox.Text)) EmailBox.Focus();
            else EmailBox.SelectAll();
        };
    }

    private void Header_DragMove(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void PrimaryButton_Click(object sender, RoutedEventArgs e)
    {
        ErrorTextBlock.Text = string.Empty;

        switch (_step)
        {
            case Step.Email:        TryLoadUser();             break;
            case Step.Recovery:     TryVerifyRecoveryCode();    break;
            case Step.NewPassword:  TrySaveNewPassword();       break;
        }
    }

    private void TryLoadUser()
    {
        var email = EmailBox.Text.Trim();
        if (string.IsNullOrEmpty(email))
        {
            ErrorTextBlock.Text = "Введите email";
            return;
        }

        _user = _repo.FindUserByEmail(email);
        if (_user is null)
        {
            ErrorTextBlock.Text = "Аккаунт с таким email не найден";
            return;
        }

        bool hasRecovery =
            !string.IsNullOrEmpty(_user.VaultKeyRecoveryWrapped) &&
            !string.IsNullOrEmpty(_user.RecoverySalt);

        RecoveryCodePanel.Visibility = hasRecovery ? Visibility.Visible : Visibility.Collapsed;

        _step = Step.Recovery;
        UpdateStepUi();

        if (hasRecovery) RecoveryCodeBox.Focus();
    }

    private void TryVerifyRecoveryCode()
    {
        if (_user is null || string.IsNullOrEmpty(_user.VaultKeyRecoveryWrapped) ||
            string.IsNullOrEmpty(_user.RecoverySalt))
            return;

        var code = NormalizeRecoveryCode(RecoveryCodeBox.Text);
        if (string.IsNullOrEmpty(code))
        {
            ErrorTextBlock.Text = "Введите код восстановления";
            return;
        }

        try
        {
            var recoveryKey = CryptoService.DeriveKey(code,
                Convert.FromBase64String(_user.RecoverySalt));

            _vaultKey = CryptoService.UnwrapVaultKey(_user.VaultKeyRecoveryWrapped, recoveryKey);
        }
        catch (CryptographicException)
        {
            ErrorTextBlock.Text = "Неверный код восстановления";
            return;
        }
        catch (FormatException)
        {
            ErrorTextBlock.Text = "Неверный код восстановления";
            return;
        }

        _step = Step.NewPassword;
        UpdateStepUi();
        NewPasswordInput.Focus();
    }

    private void TrySaveNewPassword()
    {
        if (_user is null || _vaultKey is null) return;

        var newPassword = NewPasswordInput.Password;
        var confirm = ConfirmNewPasswordInput.Password;

        var result = _passwordValidator.Validate(newPassword);
        if (!result.IsValid)
        {
            ErrorTextBlock.Text = result.Errors[0].ErrorMessage;
            return;
        }

        if (newPassword != confirm)
        {
            ErrorTextBlock.Text = "Пароли не совпадают";
            return;
        }

        try
        {
            var newSalt = RandomNumberGenerator.GetBytes(16);
            var newPasswordKey = CryptoService.DeriveKey(newPassword, newSalt);
            var newHash = CryptoService.HashMasterPassword(newPassword);
            var newWrapped = CryptoService.WrapVaultKey(_vaultKey, newPasswordKey);

            _repo.UpdateUserPasswordAndVaultKey(
                _user.Id,
                newHash,
                Convert.ToBase64String(newSalt),
                newWrapped);

            AuthService.SetSession(_user.Id, _vaultKey);

            Logs.For("app").Info($"Password recovered for userId={_user.Id}");
            DialogResult = true;
        }
        catch (Exception ex)
        {
            Logs.For("app").Error("Recovery failed", ex);
            ErrorTextBlock.Text = "Не удалось сохранить новый пароль";
        }
        finally
        {
            // по желанию: Array.Clear(_vaultKey, 0, _vaultKey.Length);
        }
    }

    private void ResetAccountLink_Click(object sender, RoutedEventArgs e)
    {
        if (_user is null) return;

        var dialog = new ConfirmDialog(
            "Сбросить аккаунт?",
            $"Аккаунт {_user.Email} и все сохранённые в нём пароли будут удалены навсегда. " +
            "Это действие нельзя отменить.",
            "Удалить",
            "Отмена")
        {
            Owner = this
        };

        if (dialog.ShowDialog() != true) return;

        try
        {
            using (var conn = DatabaseService.GetConnection())
            using (var cmd = conn.CreateCommand())
            {
                // ForeignKeys=true в строке подключения → VaultItems удалятся по ON DELETE CASCADE
                cmd.CommandText = "DELETE FROM Users WHERE Id = @id;";
                cmd.Parameters.AddWithValue("@id", _user.Id);
                cmd.ExecuteNonQuery();
            }

            if (AuthService.CurrentUserId == _user.Id)
                AuthService.ClearSession();

            var s = SettingsService.Current;
            if (string.Equals(s.LastEmail, _user.Email, StringComparison.OrdinalIgnoreCase))
            {
                s.RememberEmail = false;
                s.LastEmail = null;
                SettingsService.Save();
            }

            Logs.For("app").Info($"Account deleted by user request: userId={_user.Id}");

            new Alert("Аккаунт удалён",
                      "Учётная запись и сохранённые пароли удалены. Вы можете зарегистрироваться заново.",
                      "Ок") { Owner = this }.ShowDialog();

            DialogResult = false;
        }
        catch (Exception ex)
        {
            Logs.For("app").Error("Account reset failed", ex);
            ErrorTextBlock.Text = "Не удалось удалить аккаунт";
        }
    }

    private void UpdateStepUi()
    {
        StepEmailPanel.Visibility = _step == Step.Email ? Visibility.Visible : Visibility.Collapsed;
        StepRecoveryPanel.Visibility = _step == Step.Recovery ? Visibility.Visible : Visibility.Collapsed;
        StepNewPasswordPanel.Visibility = _step == Step.NewPassword ? Visibility.Visible : Visibility.Collapsed;

        PrimaryButton.Content = _step switch
        {
            Step.Email => "Продолжить",
            Step.Recovery => "Восстановить по коду",
            Step.NewPassword => "Сохранить пароль",
            _ => "Далее"
        };

        PrimaryButton.Visibility = _step == Step.Recovery &&
                                   RecoveryCodePanel.Visibility != Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private static string NormalizeRecoveryCode(string code)
        => code.Replace("-", string.Empty).Trim().ToUpperInvariant();
}
