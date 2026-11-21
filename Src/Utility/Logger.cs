namespace LedgerAndroid.Src.Utility;

public static class Logger
{
    private static readonly string LogFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LedgerAndroid",
        "logs",
        $"log_{DateTime.Now:yyyyMMdd}.txt");

    private static readonly object Lock = new();

    public static void Log(string message, string level = "INFO")
    {
        var entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{level}] {message}";
        Console.WriteLine(entry);
        WriteToFile(entry);
    }

    public static void Info(string message) => Log(message, "INFO");
    public static void Debug(string message) => Log(message, "DEBUG");
    public static void Warning(string message) => Log(message, "WARN");
    public static void Error(string message, Exception? ex = null)
    {
        var msg = ex != null ? $"{message} | {ex}" : message;
        Log(msg, "ERROR");
    }

    private static void WriteToFile(string entry)
    {
        try
        {
            var dir = Path.GetDirectoryName(LogFilePath);
            if (!Directory.Exists(dir))
                Directory.CreateDirectory(dir!);

            lock (Lock)
            {
                File.AppendAllText(LogFilePath, entry + Environment.NewLine);
            }
        }
        catch
        {
            // Ignore logging failures
        }
    }
}