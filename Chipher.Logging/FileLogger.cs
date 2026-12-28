using System.Text;

namespace Chipher.Logging;

public sealed class FileLogger
{
    private const long MaxBytes = 512 * 1024;
    private readonly string _filePath;
    private readonly object _lock = new();
    
    public enum LogStyle
    {
        Normal,
        Section
    }
    
    private static readonly string LogsFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Chipher", "Logs");
    
    public FileLogger(string name) => _filePath = Path.Combine(LogsFolder, $"{name}.log");
    
    public void Info(string message) => Info(message, LogStyle.Normal);
    public void Info(string message, LogStyle style) => WriteToFile("INFO", style ==  LogStyle.Section ? $"=== {message} ===" :  message);
    
    public void Debug(string message) => WriteToFile("DEBUG", message);
    public void Warn(string message) => WriteToFile("WARN", message);
    public void Error(string message, Exception? ex = null)
        => WriteToFile("ERROR", ex is null ? message : $"{message}\n{ex}");
    
    public void Verbose(string message) => WriteToFile("VERBOSE", message);
    
    private void WriteToFile(string level, string message)
    {
        if (level == "VERBOSE" && !Logs.VerboseEnabled) return;

        lock (_lock)
        {
            try
            {
                Directory.CreateDirectory(LogsFolder);
                RotateIfNeeded();

                string line = $"{DateTime.Now:HH:mm:ss.fff} [{level}] {message}";
                using var fs = new FileStream(_filePath, FileMode.Append, FileAccess.Write,
                    FileShare.ReadWrite, 4096, FileOptions.None);
                using var sw = new StreamWriter(fs, new UTF8Encoding(false));
                sw.WriteLine(line);
            }
            catch { }
        }
    }

    private void RotateIfNeeded()
    {
        if (!File.Exists(_filePath)) return;
        if (new FileInfo(_filePath).Length < MaxBytes) return;

        var backup = _filePath + ".1";
        try
        {
            if (File.Exists(backup)) File.Delete(backup);
            File.Move(_filePath, backup);
        }
        catch
        {
            // файл может держать читатель без FileShare.Delete — не критично,
            // допишем в текущий, следующий вызов попробует снова
        }
    }
}
