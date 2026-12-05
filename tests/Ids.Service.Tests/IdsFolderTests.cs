using System.IO.Compression;
using Ids.Service.Setup;

namespace Ids.Service.Tests;

public sealed class IdsFolderTests : IDisposable
{
    private readonly TempDir _temp = new();
    private string Ids => Path.Combine(_temp.Path, "IDSWin");
    private string Backups => Path.Combine(_temp.Path, "backups");

    public void Dispose() => _temp.Dispose();

    /// <summary>A small stand-in for the carried IDS folder (lower-case private.V20, as in the client's zip).</summary>
    private static MemoryStream Zip()
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, text) in new[] { ("IdsWinV2.exe", "exe"), ("Shared/a.DB", "original a"), ("private.V20/b.DB", "original b") })
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open());
                w.Write(text);
            }
        }
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public void Absent_folder_is_unpacked()
    {
        Assert.Equal(IdsFolderState.Absent, IdsFolder.Inspect(Ids));
        IdsFolder.Unpack(Zip(), Ids);
        Assert.Equal(IdsFolderState.Ids, IdsFolder.Inspect(Ids));
        Assert.Equal("original a", File.ReadAllText(Path.Combine(Ids, "Shared", "a.DB")));
        Assert.False(Directory.Exists(Ids + ".unpacking"));
    }

    [Fact]
    public void Empty_folder_is_unpacked()
    {
        Directory.CreateDirectory(Ids);
        Assert.Equal(IdsFolderState.Empty, IdsFolder.Inspect(Ids));
        IdsFolder.Unpack(Zip(), Ids);
        Assert.True(File.Exists(Path.Combine(Ids, "IdsWinV2.exe")));
    }

    [Fact]
    public void Leftover_unpacking_folder_is_redone()
    {
        Directory.CreateDirectory(Ids + ".unpacking");
        File.WriteAllText(Path.Combine(Ids + ".unpacking", "junk.txt"), "half done");
        IdsFolder.Unpack(Zip(), Ids);
        Assert.False(File.Exists(Path.Combine(Ids, "junk.txt")));
        Assert.True(File.Exists(Path.Combine(Ids, "IdsWinV2.exe")));
    }

    [Fact]
    public void Folder_with_ids_is_never_unpacked_over()
    {
        Directory.CreateDirectory(Ids);
        File.WriteAllText(Path.Combine(Ids, "IdsWinV2.exe"), "theirs");
        File.WriteAllText(Path.Combine(Ids, "marker.txt"), "keep me");
        Assert.Equal(IdsFolderState.Ids, IdsFolder.Inspect(Ids));
        Assert.Throws<InvalidOperationException>(() => IdsFolder.Unpack(Zip(), Ids));
        Assert.Equal("theirs", File.ReadAllText(Path.Combine(Ids, "IdsWinV2.exe")));
        Assert.True(File.Exists(Path.Combine(Ids, "marker.txt")));
    }

    [Fact]
    public void Foreign_content_is_refused()
    {
        Directory.CreateDirectory(Path.Combine(Ids, "Shared"));
        File.WriteAllText(Path.Combine(Ids, "Shared", "a.DB"), "copied by hand");
        Assert.Equal(IdsFolderState.Foreign, IdsFolder.Inspect(Ids));
        Assert.Throws<InvalidOperationException>(() => IdsFolder.Unpack(Zip(), Ids));
        Assert.Equal("copied by hand", File.ReadAllText(Path.Combine(Ids, "Shared", "a.DB")));
    }

    [Fact]
    public void Start_again_with_a_broken_carried_copy_changes_nothing()
    {
        IdsFolder.Unpack(Zip(), Ids);
        File.WriteAllText(Path.Combine(Ids, "Shared", "a.DB"), "changed a");
        var broken = new MemoryStream();
        using (var zip = new ZipArchive(broken, ZipArchiveMode.Create, leaveOpen: true))
            using (var w = new StreamWriter(zip.CreateEntry("Shared/a.DB").Open())) w.Write("original a");   // no Private.V20
        broken.Position = 0;
        Assert.Throws<InvalidDataException>(() => IdsFolder.StartAgain(broken, Ids, Backups, DateTimeOffset.Now));
        Assert.Equal("changed a", File.ReadAllText(Path.Combine(Ids, "Shared", "a.DB")));
        Assert.Empty(Directory.EnumerateDirectories(Ids, "*.unpacking"));
    }

    [Fact]
    public void Start_again_backs_up_and_replaces_only_the_data_folders()
    {
        IdsFolder.Unpack(Zip(), Ids);
        File.WriteAllText(Path.Combine(Ids, "Shared", "a.DB"), "changed a");
        File.WriteAllText(Path.Combine(Ids, "Shared", "new.DB"), "added later");
        File.WriteAllText(Path.Combine(Ids, "root.txt"), "stays");

        var backup = IdsFolder.StartAgain(Zip(), Ids, Backups, new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));

        Assert.Equal("original a", File.ReadAllText(Path.Combine(Ids, "Shared", "a.DB")));
        Assert.False(File.Exists(Path.Combine(Ids, "Shared", "new.DB")));
        Assert.Equal("original b", File.ReadAllText(Path.Combine(Ids, "private.V20", "b.DB")));
        Assert.Equal("stays", File.ReadAllText(Path.Combine(Ids, "root.txt")));
        using var zip = ZipFile.OpenRead(backup);
        using var r = new StreamReader(zip.GetEntry("Shared/a.DB")!.Open());
        Assert.Equal("changed a", r.ReadToEnd());
        Assert.Empty(Directory.EnumerateDirectories(Ids, "*.unpacking"));
    }
}
