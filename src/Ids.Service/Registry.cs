using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Ids.Service;

/// <summary>The registry calls the service needs, so the rules can be tested without Windows.
/// Values are strings or ints (REG_SZ / REG_DWORD).</summary>
public interface IRegistryKey
{
    object? GetValue(string name);
    void SetValue(string name, object value);
    void DeleteValue(string name);
    IReadOnlyList<string> ValueNames { get; }
    IRegistryKey? OpenSubKey(string name);
    IRegistryKey CreateSubKey(string name);
    void DeleteSubKey(string name);
}

[SupportedOSPlatform("windows")]
public sealed class WindowsRegistryKey(RegistryKey key) : IRegistryKey, IDisposable
{
    /// <summary>HKCU\path, created if missing, writable.</summary>
    public static WindowsRegistryKey CurrentUser(string path) => new(Registry.CurrentUser.CreateSubKey(path, writable: true));

    public object? GetValue(string name) => key.GetValue(name);

    public void SetValue(string name, object value) =>
        key.SetValue(name, value, value is int ? RegistryValueKind.DWord : RegistryValueKind.String);

    public void DeleteValue(string name) => key.DeleteValue(name, throwOnMissingValue: false);
    public IReadOnlyList<string> ValueNames => key.GetValueNames();
    public IRegistryKey? OpenSubKey(string name) => key.OpenSubKey(name, writable: true) is { } k ? new WindowsRegistryKey(k) : null;
    public IRegistryKey CreateSubKey(string name) => new WindowsRegistryKey(key.CreateSubKey(name, writable: true));
    public void DeleteSubKey(string name) => key.DeleteSubKeyTree(name, throwOnMissingSubKey: false);
    public void Dispose() => key.Dispose();
}
