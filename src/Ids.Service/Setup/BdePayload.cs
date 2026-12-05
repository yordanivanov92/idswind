using System.Reflection;
using System.Text.Json;

namespace Ids.Service.Setup;

/// <summary>One BDE registry value. <see cref="Key"/> is relative to HKLM\SOFTWARE\Borland (32-bit view);
/// <see cref="Value"/> may hold <c>{BDE}</c> for the BDE folder. <see cref="Kind"/> is "sz" or "dword".</summary>
public sealed record BdeRegistryValue(string Key, string Name, string Kind, string Value);

/// <summary>The carried BDE 5.2: its folder's files (a zip) and its registry values.</summary>
public sealed class BdePayload(Func<Stream> files, IReadOnlyList<BdeRegistryValue> registry)
{
    public const string FilesResource = "payload/bde.zip";
    public const string RegistryResource = "payload/bde-registry.json";

    public Func<Stream> Files { get; } = files;
    public IReadOnlyList<BdeRegistryValue> Registry { get; } = registry;

    /// <summary>The payload embedded in <paramref name="assembly"/>, or null in a build without it.</summary>
    public static BdePayload? FromResources(Assembly assembly)
    {
        if (assembly.GetManifestResourceInfo(FilesResource) is null) return null;
        using var json = assembly.GetManifestResourceStream(RegistryResource);
        if (json is null) return null;
        var values = JsonSerializer.Deserialize<List<BdeRegistryValue>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
        return new BdePayload(() => assembly.GetManifestResourceStream(FilesResource)!, values);
    }
}
