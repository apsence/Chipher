using System.IO;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace Chipher.Data;

public static class DatabaseService
{
    private static string _connectionString = "";

    public static void Initialize()
    {
        // Регистрирует native-провайдер (SQLite3MC). Безопасно вызывать повторно.
        SQLitePCL.Batteries_V2.Init();

        var appDataPath = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var folder = Path.Combine(appDataPath, "Chipher");
        Directory.CreateDirectory(folder);

        var dbPath = Path.Combine(folder, "ChipherDB.db");
        var keyPath = Path.Combine(folder, "db.key");

        bool keyExisted = File.Exists(keyPath);
        string dbPassword = GetOrCreateDbPassword(keyPath);

        // Пустой файл (0 байт) считаем отсутствующим — SQLite создаст зашифрованный заново
        if (File.Exists(dbPath) && new FileInfo(dbPath).Length == 0)
            File.Delete(dbPath);

        bool isEncrypted = File.Exists(dbPath) && IsEncrypted(dbPath);

        // БД зашифрована, а ключа нет — восстановить нельзя
        if (isEncrypted && !keyExisted)
            throw new InvalidOperationException(
                "База данных зашифрована, но файл db.key отсутствует. Восстановление невозможно.");

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Password = dbPassword,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true
        }.ToString();

        // Существующая незашифрованная БД — шифруем на месте
        if (File.Exists(dbPath) && !isEncrypted)
            EncryptPlainDatabase(dbPath, dbPassword);

        using var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS Users (
                Id                      INTEGER PRIMARY KEY AUTOINCREMENT,
                Email                   TEXT NOT NULL UNIQUE,
                PasswordHash            TEXT NOT NULL,
                KeySalt                 TEXT NOT NULL,
                CreatedAt               TEXT NOT NULL,
                RecoverySalt            TEXT NULL,
                VaultKeyPasswordWrapped TEXT NULL,
                VaultKeyRecoveryWrapped TEXT NULL
            );

            CREATE TABLE IF NOT EXISTS VaultItems (
                Id                INTEGER PRIMARY KEY AUTOINCREMENT,
                UserId            INTEGER NOT NULL,
                SiteName          TEXT NOT NULL,
                Url               TEXT NOT NULL,
                Login             TEXT NOT NULL,
                PasswordEncrypted TEXT NOT NULL,
                Icon              BLOB,
                IsFavorite        INTEGER NOT NULL DEFAULT 0,
                CreatedAt         TEXT NOT NULL,
                UpdatedAt         TEXT NOT NULL,
                FOREIGN KEY (UserId) REFERENCES Users(Id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_VaultItems_UserId ON VaultItems(UserId);
            """;
        command.ExecuteNonQuery();
    }
    
    private static void EnsureColumnExists(SqliteConnection conn, string table, string column, string definition)
    {
        using (var check = conn.CreateCommand())
        {
            check.CommandText = $"PRAGMA table_info({table});";
            using var reader = check.ExecuteReader();
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                    return;
            }
        }

        using var alter = conn.CreateCommand();
        alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition};";
        alter.ExecuteNonQuery();
    }

    public static SqliteConnection GetConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private static string GetOrCreateDbPassword(string keyPath)
    {
        if (File.Exists(keyPath))
        {
            try
            {
                var protectedBytes = Convert.FromBase64String(File.ReadAllText(keyPath));
                var raw = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
                return Convert.ToBase64String(raw);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "Не удалось расшифровать ключ БД (db.key). Файл повреждён или создан под другой учётной записью Windows.", ex);
            }
        }

        var key = RandomNumberGenerator.GetBytes(32);
        var protectedKey = ProtectedData.Protect(key, null, DataProtectionScope.CurrentUser);
        File.WriteAllText(keyPath, Convert.ToBase64String(protectedKey));
        return Convert.ToBase64String(key);
    }

    private static bool IsEncrypted(string dbPath)
    {
        try
        {
            var plain = new SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                Mode = SqliteOpenMode.ReadOnly
            }.ToString();

            using var conn = new SqliteConnection(plain);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT count(*) FROM sqlite_master;";
            cmd.ExecuteScalar();
            return false; // открылась без пароля — не зашифрована
        }
        catch (SqliteException)
        {
            return true; // «file is not a database» и подобное — зашифрована
        }
    }

    private static void EncryptPlainDatabase(string dbPath, string password)
    {
        var plain = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWrite
        }.ToString();

        using var conn = new SqliteConnection(plain);
        conn.Open();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA rekey = '{password.Replace("'", "''")}';";
        cmd.ExecuteNonQuery();
    }
}
