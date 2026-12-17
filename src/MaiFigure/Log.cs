namespace MaiFigure;

/// <summary>
/// A tiny local log at %APPDATA%\MaiFigure\maifigure.log: errors and why the ghost was hidden or shown.
/// It never records what you type or what's on screen, and it is capped at about 200 KB.
/// </summary>
internal static class Log
{
    private static readonly object Gate = new();
    private static readonly string PathName = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MaiFigure", "maifigure.log");

    public static string FilePath => PathName;

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PathName)!);
                var info = new FileInfo(PathName);
                if (info.Exists && info.Length > 200_000)
                    File.Move(PathName, PathName + ".old", overwrite: true);
                File.AppendAllText(PathName, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}");
            }
        }
        catch (Exception) { /* logging must never break the pet */ }
    }
}
