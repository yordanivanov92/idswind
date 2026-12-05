using Ids.Service.Setup;

namespace Ids.Service.Tests;

public class SetupReportTests
{
    [Fact]
    public void Machine_problems_are_kept_in_the_final_report()
    {
        var report = SetupReport.Final([MachineSetup.SetNetDirByHand], [MachineNeed.NetDirSetting], ["Shortcuts: denied"]);
        Assert.Equal([MachineSetup.SetNetDirByHand, "Shortcuts: denied"], report);
    }

    [Fact]
    public void Repair_hint_only_when_nothing_explains_the_missing_settings()
    {
        Assert.Equal([SetupReport.RunRepair], SetupReport.Final([], [MachineNeed.SharedMemory], []));
        Assert.Empty(SetupReport.Final([], [], []));
    }

    [Fact]
    public void A_missing_price_helper_is_reported_too()
    {
        var helper = "The live-price helper (ReutersPriceServer.exe) could not be registered: daily prices still work, but not today's bar.";
        Assert.Equal([helper], SetupReport.Final([helper], [MachineNeed.PriceHelper], []));
    }

    [Theory]
    [InlineData("anna", "anna", true)]
    [InlineData("Anna", "ANNA", true)]
    [InlineData("admin", "anna", false)]
    [InlineData("anna", null, true)]   // the session's user is unknown: carry on
    public void Settings_go_to_the_signed_in_account(string processUser, string? sessionUser, bool same) =>
        Assert.Equal(same, SetupReport.SameAccount(processUser, sessionUser));

    [Fact]
    public void Replacing_a_file_goes_through_a_new_copy()
    {
        using var temp = new TempDir();
        var src = Path.Combine(temp.Path, "new.exe");
        var dest = Path.Combine(temp.Path, "IdsPriceService.exe");
        File.WriteAllText(src, "v2");
        File.WriteAllText(dest, "v1");
        SetupReport.ReplaceFile(src, dest);
        Assert.Equal("v2", File.ReadAllText(dest));
        Assert.False(File.Exists(dest + ".new"));
    }

    [Fact]
    public void A_failed_copy_leaves_the_installed_file_as_it_was()
    {
        using var temp = new TempDir();
        var dest = Path.Combine(temp.Path, "IdsPriceService.exe");
        File.WriteAllText(dest, "v1");
        Assert.ThrowsAny<IOException>(() => SetupReport.ReplaceFile(Path.Combine(temp.Path, "missing.exe"), dest));
        Assert.Equal("v1", File.ReadAllText(dest));
        Assert.False(File.Exists(dest + ".new"));
    }
}
