using Poe2Overlay.Features;

namespace Poe2Overlay.App;

internal static class Log
{
    private static readonly object Gate = new();
    public static string Directory => Path.Combine(AppSettings.AppDataDirectory, "logs");
    private static string FilePath => Path.Combine(Directory, "overlay.log");

    public static void Info(string message)
    {
        try
        {
            lock (Gate)
            {
                System.IO.Directory.CreateDirectory(Directory);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
        }
        catch (IOException) { }
    }

    public static void Error(string context, Exception ex) => Info($"ERRO {context}: {ex}");
}
