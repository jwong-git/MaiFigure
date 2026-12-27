using Microsoft.Win32;

namespace MaiFigure;

/// <summary>
/// "Start with Windows": a value under HKCU\...\Run pointing at this exe (current user only, no admin).
/// </summary>
internal static class Startup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "MaiFigure";

    private static string Command => $"\"{Environment.ProcessPath}\"";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(Name) is string;
    }

    /// <summary>Turns it on or off. When on, also fixes the path if the exe was moved.</summary>
    public static void Apply(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            // A dev build (tools/dev.ps1, version "-dev.") never takes over the sign-in entry from the installed app.
            bool dev = Updater.Current().Contains("-dev.");
            if (enabled)
            {
                if (dev && key.GetValue(Name) is string) return;
                if (key.GetValue(Name) as string != Command)
                {
                    key.SetValue(Name, Command);
                    Log.Write($"Start with Windows: on ({Command})");
                }
            }
            else if (key.GetValue(Name) != null)
            {
                key.DeleteValue(Name, throwOnMissingValue: false);
                Log.Write("Start with Windows: off");
            }
        }
        catch (Exception ex)
        {
            Log.Write("Could not change Start with Windows: " + ex.Message);
        }
    }
}
