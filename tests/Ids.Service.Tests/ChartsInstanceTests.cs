namespace Ids.Service.Tests;

public sealed class ChartsInstanceTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private string File => Path.Combine(_dir.Path, "charts.json");

    [Fact]
    public void A_port_set_in_settings_is_the_only_one_tried()
    {
        Assert.Equal([18800], ChartsInstance.Candidates(18800, new ChartsInstance(18735, "x")));
    }

    [Fact]
    public void Otherwise_last_time_s_port_first_then_the_range()
    {
        var ports = ChartsInstance.Candidates(null, new ChartsInstance(18735, "x"));
        Assert.Equal(18735, ports[0]);
        Assert.Equal(ChartsInstance.Count, ports.Count);
        Assert.Equal(Enumerable.Range(ChartsInstance.FirstPort, ChartsInstance.Count).Order(), ports.Order());
    }

    [Fact]
    public void A_first_run_or_an_odd_last_port_starts_at_the_first_port()
    {
        Assert.Equal(ChartsInstance.FirstPort, ChartsInstance.Candidates(null, null)[0]);
        Assert.Equal(ChartsInstance.FirstPort, ChartsInstance.Candidates(null, new ChartsInstance(80, "x"))[0]);
    }

    [Fact]
    public void Saved_and_read_back()
    {
        new ChartsInstance(18733, "abc").Save(File);
        Assert.Equal(new ChartsInstance(18733, "abc"), ChartsInstance.Load(File));
    }

    [Fact]
    public void A_missing_or_broken_file_is_no_instance()
    {
        Assert.Null(ChartsInstance.Load(File));
        System.IO.File.WriteAllText(File, "{ not json");
        Assert.Null(ChartsInstance.Load(File));
        System.IO.File.WriteAllText(File, """{"Port":0,"Id":""}""");
        Assert.Null(ChartsInstance.Load(File));
    }
}
