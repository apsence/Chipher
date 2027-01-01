using System.Security.Cryptography;
using System.Text;

namespace Chipher.Services;

public static class CryptoService
{
    // Количество итераций для PBKDF2. 100_000+ — современный стандарт.
    // Чем больше, тем медленнее брутфорс, но и дольше вход.
    private const int Pbkdf2Iterations = 100_000; 
    private const int AesKeySize = 32; // 256 бит
    private const int NonceSize = 12;  // 96 бит (стандарт для AES-GCM)
    private const int TagSize = 16;    // 128 бит (тег аутентификации)
    
    // ==========================================
    // 1. РАБОТА С МАСТЕР-ПАРОЛЕМ (ХЕШИРОВАНИЕ)
    // ==========================================

    /// <summary>
    /// Создает хеш мастер-пароля для сохранения в БД.
    /// </summary>
    public static string HashMasterPassword(string password)
    {
        // BCrypt сам генерирует соль и "замедляет" вычисление
        return BCrypt.Net.BCrypt.HashPassword(password, workFactor: 12);
    }

    /// <summary>
    /// Проверяет, совпадает ли введенный мастер-пароль с хешем из БД.
    /// </summary>
    public static bool VerifyMasterPassword(string password, string storedHash)
    {
        return BCrypt.Net.BCrypt.Verify(password, storedHash);
    }
    
    // ==========================================
    // 2. ВЫВОД КЛЮЧА ШИФРОВАНИЯ (PBKDF2)
    // ==========================================

    /// <summary>
    /// Превращает мастер-пароль в ключ шифрования (AES) с использованием соли.
    /// </summary>
    public static byte[] DeriveKey(string masterPassword, byte[] salt)
    {
        return Rfc2898DeriveBytes.Pbkdf2(
            password: Encoding.UTF8.GetBytes(masterPassword),
            salt: salt,
            iterations: Pbkdf2Iterations,
            hashAlgorithm: HashAlgorithmName.SHA256,
            outputLength: AesKeySize
        );
    }
    
    // ==========================================
    // 3. ШИФРОВАНИЕ ПАРОЛЕЙ ОТ САЙТОВ (AES-GCM)
    // ==========================================

    /// <summary>
    /// Шифрует пароль от сайта. Возвращает строку в формате Base64, 
    /// которая содержит Nonce + Тег + Зашифрованные данные.
    /// </summary>
    public static string EncryptVaultPassword(string plainPassword, byte[] encryptionKey)
    {
        using var aes = new AesGcm(encryptionKey, TagSize);

        // 1. Генерируем уникальный Nonce (одноразовый номер) для этого пароля
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
        byte[] plainBytes = Encoding.UTF8.GetBytes(plainPassword);
        
        byte[] ciphertext = new byte[plainBytes.Length];
        byte[] tag = new byte[TagSize];

        // 2. Шифруем
        aes.Encrypt(nonce, plainBytes, ciphertext, tag);

        // 3. Склеиваем всё в один массив: [Nonce][Tag][Ciphertext]
        // Nonce нужен для расшифровки, Tag — для проверки, что данные не подменили.
        byte[] result = new byte[NonceSize + TagSize + ciphertext.Length];
        Buffer.BlockCopy(nonce, 0, result, 0, NonceSize);
        Buffer.BlockCopy(tag, 0, result, NonceSize, TagSize);
        Buffer.BlockCopy(ciphertext, 0, result, NonceSize + TagSize, ciphertext.Length);

        return Convert.ToBase64String(result);
    }

    /// <summary>
    /// Расшифровывает пароль от сайта.
    /// </summary>
    public static string DecryptVaultPassword(string encryptedBase64, byte[] encryptionKey)
    {
        byte[] fullData = Convert.FromBase64String(encryptedBase64);
        
        // 1. Разделяем склеенные данные
        ReadOnlySpan<byte> nonce = fullData.AsSpan(0, NonceSize);
        ReadOnlySpan<byte> tag = fullData.AsSpan(NonceSize, TagSize);
        ReadOnlySpan<byte> ciphertext = fullData.AsSpan(NonceSize + TagSize);

        using var aes = new AesGcm(encryptionKey, TagSize);
        byte[] plainBytes = new byte[ciphertext.Length];

        // 2. Расшифровываем (если данные повреждены, здесь будет CryptographicException)
        aes.Decrypt(nonce, ciphertext, tag, plainBytes);

        return Encoding.UTF8.GetString(plainBytes);
    }
    
    /// <summary>Шифрует vaultKey ключом KEK (AES-GCM, существующий формат).</summary>
    public static string WrapVaultKey(byte[] vaultKey, byte[] kek)
        => EncryptVaultPassword(Convert.ToBase64String(vaultKey), kek);

    public static byte[] UnwrapVaultKey(string wrapped, byte[] kek)
        => Convert.FromBase64String(DecryptVaultPassword(wrapped, kek));

    /// <summary>Генерирует recovery-код вида XXXX-XXXX-... (32 base32-символа).</summary>
    public static string GenerateRecoveryCode()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // без I, O, 0, 1
        var bytes = RandomNumberGenerator.GetBytes(20); // 160 бит
        var chars = new char[32];

        // base32-энкодинг 20 байт → 32 символа
        int bitBuffer = 0, bitsInBuffer = 0, ci = 0;
        foreach (var b in bytes)
        {
            bitBuffer = (bitBuffer << 8) | b;
            bitsInBuffer += 8;
            while (bitsInBuffer >= 5)
            {
                bitsInBuffer -= 5;
                chars[ci++] = alphabet[(bitBuffer >> bitsInBuffer) & 31];
            }
        }
        if (bitsInBuffer > 0)
            chars[ci] = alphabet[(bitBuffer << (5 - bitsInBuffer)) & 31];

        // группировка по 4
        return string.Join("-",
            Enumerable.Range(0, 8).Select(i => new string(chars, i * 4, 4)));
    }
}
