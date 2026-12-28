using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Chipher.Logging;

namespace Chipher.NativeHost;

internal static class NativeHost
{    
    private static readonly FileLogger Log = Logs.For("nativehost");
    
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private const string PipeName = "ChipherAutofillPipe";

    private static int Main()
    {
        Log.Info("Nativehost started", FileLogger.LogStyle.Section);
        try
        {
            // 1. Читаем сообщение от Chrome (stdin)
            var requestJson = ReadMessage();
            if (string.IsNullOrWhiteSpace(requestJson))
            {
                SendMessage(JsonSerializer.Serialize(new { error = "Ошибка расширения. Перезагрузите расширение." }));
                return 0;
            }

            var req = JsonSerializer.Deserialize<Request>(requestJson, JsonOptions);
            if (req?.Domain is null)
            {
                SendMessage(JsonSerializer.Serialize(new { error = "Не удалось определить сайт" }));
                return 0;
            }

            // 2. Пробуем связаться с Chipher по Named Pipe (таймаут 2 с)
            var response = QueryChipher(req.Domain);
            SendMessage(response);
            return 0;
        }
        catch (Exception ex)
        {
            // Никаких Console.WriteLine в stdout! Только stderr + JSON-ответ.
            Console.Error.WriteLine(ex);
            SendMessage(JsonSerializer.Serialize(new { error = ex.Message }));
            return 0;
        }
    }

    private static string QueryChipher(string domain)
    {
        Logs.VerboseEnabled = ReadVerboseFlag();
        Log.Verbose($"Query for {domain}");
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName,
                PipeDirection.InOut, PipeOptions.None, System.Security.Principal.TokenImpersonationLevel.None);
            pipe.Connect(2000);
            Log.Verbose("Connected");

            using var writer = new StreamWriter(pipe, Utf8NoBom, bufferSize: 1024, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(pipe, Utf8NoBom, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
            
            writer.WriteLine(JsonSerializer.Serialize(new { domain }));
            
            var line = reader.ReadLine();
            Log.Verbose($"Got response: {(string.IsNullOrWhiteSpace(line) ? "empty" : $"{line.Length} chars")}");

            if (string.IsNullOrWhiteSpace(line))
            {
                return JsonSerializer.Serialize(new { error = "Chipher не ответил" });
            }

            try
            {
                using var _ = JsonDocument.Parse(line);   // проверить, что это JSON
            }
            catch
            {
                Log.Warn($"Chipher returned non-JSON: {line}");
                return JsonSerializer.Serialize(new { error = "Chipher вернул некорректный ответ" });
            }

            return line;
        }
        catch (TimeoutException)
        {
            Log.Warn("TIMEOUT in Connect");
            return JsonSerializer.Serialize(new { error = "Превышено время ожидания" });
        }
        catch (Exception ex)
        {
            Log.Error($"EXCEPTION: {ex}");
            return JsonSerializer.Serialize(new { error = "Не удалось связаться с Chipher" });
        }
    }

    private static bool ReadVerboseFlag()
    {
        try
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Chipher", "settings.json");
            if (!File.Exists(path)) return false;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.TryGetProperty("VerboseLogging", out var v)
                   && v.ValueKind == JsonValueKind.True;
        }
        catch { return false; }
    }
    
    // Чтение сообщения от Chrome
    static string ReadMessage()
    {
        var stdin = Console.OpenStandardInput();
        byte[] lenBytes = new byte[4];
        stdin.Read(lenBytes, 0, 4);
        int len = BitConverter.ToInt32(lenBytes, 0);
        byte[] msgBytes = new byte[len];
        int read = 0;
        while (read < len) read += stdin.Read(msgBytes, read, len - read);
        return Encoding.UTF8.GetString(msgBytes);
    }

    // Отправка ответа
    static void SendMessage(string json)
    {
        var stdout = Console.OpenStandardOutput();
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        stdout.Write(BitConverter.GetBytes(bytes.Length), 0, 4);
        stdout.Write(bytes, 0, bytes.Length);
        stdout.Flush();
    }

    private sealed record Request(string? Domain);
}
