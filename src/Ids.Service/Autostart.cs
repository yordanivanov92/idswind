namespace Ids.Service;

/// <summary>Starts the tray app when the user signs in (HKCU Run key).</summary>
public static class Autostart
{
    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string Name = "IDS Price Service";

    public static void Enable(IRegistryKey run, string exePath) => run.SetValue(Name, $"\"{exePath}\"");
    public static void Disable(IRegistryKey run) => run.DeleteValue(Name);
    public static bool IsEnabled(IRegistryKey run, string exePath) => Equals(run.GetValue(Name), $"\"{exePath}\"");
}
