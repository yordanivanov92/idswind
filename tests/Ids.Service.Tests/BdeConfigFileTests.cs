using System.Text;
using Ids.Classic.Bde;

namespace Ids.Service.Tests;

public class BdeConfigFileTests
{
    private static readonly string[] NetDir = ["DRIVERS", "PARADOX", "INIT", "NET DIR"];

    /// <summary>BDE's own default IDAPI32.CFG (NET DIR = C:\), as installed by BDE 5.2.</summary>
    internal static byte[] BdeDefault(string netDir = @"C:\")
    {
        var b = new List<byte>();
        void Folder(string name) { b.AddRange([3, 0, 0, 0]); b.AddRange(Encoding.ASCII.GetBytes(name)); b.AddRange([0, 1, 0]); }
        void Close() => b.AddRange([2, 0]);
        Folder("DRIVERS"); Folder("PARADOX"); Folder("INIT");
        b.AddRange([3, 0, 1, 0]); b.AddRange(Encoding.ASCII.GetBytes("NET DIR")); b.AddRange([0, 4, 0]);
        b.AddRange(Encoding.ASCII.GetBytes(netDir)); b.Add(0);
        Close(); Close(); Close();
        Folder("DATABASES"); Close();
        return b.ToArray();
    }

    [Fact]
    public void Reads_net_dir_from_the_bde_default_file()
    {
        Assert.Equal(81, BdeDefault().Length);
        Assert.Equal(@"C:\", BdeConfigFile.Get(BdeDefault(), NetDir));
    }

    [Fact]
    public void Setting_net_dir_changes_only_that_value()
    {
        var changed = BdeConfigFile.Set(BdeDefault(), @"C:\IDSWin\NetDir", NetDir);
        Assert.NotNull(changed);
        Assert.Equal(94, changed!.Length);
        Assert.Equal(BdeDefault(@"C:\IDSWin\NetDir"), changed);
        Assert.Equal(@"C:\IDSWin\NetDir", BdeConfigFile.Get(changed, NetDir));
    }

    [Fact]
    public void Unknown_layout_is_refused()
    {
        var file = BdeDefault();
        Assert.Null(BdeConfigFile.Get(file[..40], NetDir));
        Assert.Null(BdeConfigFile.Set(file[..40], "x", NetDir));
        file[0] = 5;
        Assert.Null(BdeConfigFile.Get(file, NetDir));
        Assert.Null(BdeConfigFile.Set(file, "x", NetDir));
    }

    [Fact]
    public void Missing_path_gives_null()
    {
        Assert.Null(BdeConfigFile.Get(BdeDefault(), "DRIVERS", "DBASE", "INIT", "NET DIR"));
        Assert.Null(BdeConfigFile.Set(BdeDefault(), "x", "DRIVERS", "PARADOX", "INIT", "LANGDRIVER"));
    }

    [Fact]
    public void Default_has_the_ids_net_dir() =>
        Assert.Equal(@"C:\IDSWin\NetDir", BdeConfigFile.Get(BdeConfigFile.Default(), NetDir));
}
