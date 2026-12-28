using System;
using System.Security.Cryptography;
using System.Text;
using Chipher.Data;
using Microsoft.Data.Sqlite;
using Chipher.Logging;

namespace Chipher.Services;

public static class MasterPasswordService
{
    private static readonly FileLogger Log = Logs.For("app");

    /// <summary>Меняет мастер-пароль. Бросает InvalidOperationException при ошибке.</summary>
    public static void ChangeMasterPassword(int userId, string currentPassword, string newPassword)
    {
        using var conn = DatabaseService.GetConnection();

        // 1. Данные пользователя
        string? hash, saltBase64;
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT PasswordHash, KeySalt FROM Users WHERE Id = @id";
            cmd.Parameters.AddWithValue("@id", userId);
            using var r = cmd.ExecuteReader();
            if (!r.Read())
                throw new InvalidOperationException("Пользователь не найден");
            hash = r.GetString(0);
            saltBase64 = r.GetString(1);
        }

        if (!CryptoService.VerifyMasterPassword(currentPassword, hash))
            throw new InvalidOperationException("Неверный текущий мастер-пароль");

        // 2. Новые соль, ключ, хеш — тяжёлое до транзакции
        var newSalt = RandomNumberGenerator.GetBytes(16);
        var newKey = CryptoService.DeriveKey(newPassword, newSalt);
        var newHash = CryptoService.HashMasterPassword(newPassword);

        var oldKey = AuthService.CurrentEncryptionKey;
        if (oldKey is null || oldKey.Length == 0)
            oldKey = CryptoService.DeriveKey(currentPassword, Convert.FromBase64String(saltBase64));

        // 3. Перешифровка всех записей + обновление пользователя в одной транзакции
        using var tx = conn.BeginTransaction();

        using (var select = conn.CreateCommand())
        {
            select.Transaction = tx;
            select.CommandText = "SELECT Id, PasswordEncrypted FROM VaultItems WHERE UserId = @u";
            select.Parameters.AddWithValue("@u", userId);

            using var update = conn.CreateCommand();
            update.Transaction = tx;
            update.CommandText =
                "UPDATE VaultItems SET PasswordEncrypted = @p, UpdatedAt = @now WHERE Id = @id AND UserId = @u";
            update.Parameters.AddWithValue("@u", userId);
            var pParam = update.Parameters.Add("@p", SqliteType.Text);
            var nowParam = update.Parameters.Add("@now", SqliteType.Text);
            var idParam = update.Parameters.Add("@id", SqliteType.Integer);

            var now = DateTime.UtcNow.ToString("O");
            using var reader = select.ExecuteReader();
            while (reader.Read())
            {
                var id = reader.GetInt64(0);
                var encrypted = reader.GetString(1);

                string plain;
                try
                {
                    plain = CryptoService.DecryptVaultPassword(encrypted, oldKey);
                }
                catch (CryptographicException ex)
                {
                    throw new InvalidOperationException(
                        $"Не удалось расшифровать запись Id={id}. Пароль не изменён.", ex);
                }

                pParam.Value = CryptoService.EncryptVaultPassword(plain, newKey);
                nowParam.Value = now;
                idParam.Value = id;
                update.ExecuteNonQuery();
            }
        }

        using (var updUser = conn.CreateCommand())
        {
            updUser.Transaction = tx;
            updUser.CommandText =
                "UPDATE Users SET PasswordHash = @h, KeySalt = @s WHERE Id = @u";
            updUser.Parameters.AddWithValue("@h", newHash);
            updUser.Parameters.AddWithValue("@s", Convert.ToBase64String(newSalt));
            updUser.Parameters.AddWithValue("@u", userId);
            updUser.ExecuteNonQuery();
        }

        tx.Commit();

        // 4. Обновляем ключ в памяти сессии
        AuthService.SetSession(userId, newKey);
        Log.Info($"Master password changed for userId={userId}");
    }
}
