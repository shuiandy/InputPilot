using InputPilot.Core.Admin;
using InputPilot.Core.Config;

namespace InputPilot.Services;

public static class Log
{
    private static readonly Lock Gate = new();
    private static string? _lastText;

    public static void Write(string source, Exception? error)
    {
        try
        {
            lock (Gate)
            {
                string text = $"[{source}] {error}";
                if (text == _lastText) return; // the engine loop could otherwise repeat one failure forever
                _lastText = text;
                string path = Path.Combine(ConfigStore.DefaultDirectory, "error.log");
                UserFiles.Run(() =>
                {
                    Directory.CreateDirectory(ConfigStore.DefaultDirectory);
                    if (File.Exists(path) && new FileInfo(path).Length > 1_000_000) File.Move(path, path + ".old", true);
                    File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}{Environment.NewLine}");
                });
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
