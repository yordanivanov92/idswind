using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Ids.Bridge;
using Ids.Classic.Bde;
using Ids.Classic.Db;
using Ids.Core.Mapping;
using Ids.Core.Providers;
using Ids.Core.Store;
using Ids.Core.Time;
using Ids.Core.Universe;
using Ids.Service;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace IdsPriceService;

/// <summary>
/// The tray icon and everything behind it:
/// <list type="bullet">
/// <item>the daily update (17:30 London on weekdays, catch-up at start-up), finished once IDS Charting is closed;</item>
/// <item>the Price Tails bridge, and ticking "Enable DCOM Price Server" once per IDS Charting session;</item>
/// <item>IDS Charts, the modern charts page, on 127.0.0.1 (Open charts, or double-click the dot);</item>
/// <item>the menu: Open charts, Update now, Self-test, Export logs, Edit ETF list, Manual, Open log, Exit;</item>
/// <item>exiting when setup or uninstall asks (<see cref="AppSignal"/>).</item>
/// </list>
/// </summary>
internal sealed class TrayApp : ApplicationContext
{
    private static readonly TimeSpan RetryAfterFailure = Scheduler.RetryAfter;
    private static readonly TimeSpan TailsSettle = TimeSpan.FromSeconds(10);
    private const string PriceServerClsid = "{040EB72F-A3CA-494E-ACA3-BC17525358A6}";

    private readonly ServicePaths _paths;
    private readonly ServiceSettings _settings;
    private readonly FileLoggerProvider _logs;
    private readonly ILogger _log;
    private readonly PriceStore _store;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly YahooProvider _live;
    private readonly IClassicOpener? _classic;
    private readonly UpdateRunner? _runner;
    private readonly string? _setupProblem;
    private readonly LiveQuoteCache _cache;
    private readonly PriceTailsServer _server;
    private readonly string? _bridgeProblem;
    private readonly NotifyIcon _icon;
    private readonly Dictionary<StatusLevel, Icon> _icons;
    private readonly System.Windows.Forms.Timer _scheduleTimer = new() { Interval = 60_000 };
    private readonly System.Windows.Forms.Timer _tailsTimer = new() { Interval = 5_000 };
    private readonly CancellationTokenSource _stop = new();
    private static readonly TimeSpan StopWaitOnExit = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan StopWaitOnShutdown = TimeSpan.FromSeconds(20);
    private bool _running;
    private bool _selfTesting;
    private Task<RunRecord>? _runTask;
    private nint _tailsWindow;
    private DateTime _tailsSeen;
    private bool _tailsHandled;
    private bool _exiting;
    private bool _rewriteDue;
    private EventWaitHandle? _exitSignal;

    public TrayApp(ServicePaths paths, ServiceSettings settings, FileLoggerProvider logs, ILogger log)
    {
        _paths = paths;
        _settings = settings;
        _logs = logs;
        _log = log;
        _log.LogInformation("IDS Price Service starting (IDS folder {Folder}, Price Tails port {Port})", settings.IdsFolder, settings.Port);
        if (settings.LoadError is not null) _log.LogWarning("settings.json not read ({Reason}); using the defaults", settings.LoadError);

        _store = new PriceStore(paths.Store);
        // Live quotes get their own provider (and rate limit), so charts do not wait behind a long update.
        _live = new YahooProvider(_http, TimeProvider.System, TimeSpan.FromSeconds(1));

        if (Directory.Exists(Path.Combine(settings.IdsFolder, "Shared")))
            _classic = new BdeClassicOpener(settings.IdsFolder, paths.Backups);
        else
            _log.LogWarning("No IDS Charting data in {Folder}: only the price store is updated", settings.IdsFolder);

        try
        {
            var mapping = MappingFile.Load(settings.Mapping);
            var universe = new UniverseProvider(_http, _store, paths.Etfs, TimeProvider.System, log);
            _runner = new UpdateRunner(_store, new YahooProvider(_http, TimeProvider.System, TimeSpan.FromSeconds(1)),
                universe.GetAsync, mapping, _classic, TimeProvider.System, log);
        }
        catch (Exception e)
        {
            // Without the mapping, linked instruments would be registered again as new ones: update nothing.
            _setupProblem = $"cannot read the instrument list {settings.Mapping} ({e.Message}); reinstall IDS Price Service";
            _log.LogError(e, "Cannot read the mapping {Path}", settings.Mapping);
        }

        _cache = new LiveQuoteCache(_live, _store, TimeProvider.System, TimeSpan.FromMinutes(5), log);
        _ = StartChartsAsync();
        var tails = new TailQuotes(LoadResolver, _cache, _store, TimeProvider.System, log);
        _server = new PriceTailsServer(tails.ForRequestAsync, IPAddress.Loopback, settings.Port, log);
        try
        {
            _server.StartAsync(_stop.Token).GetAwaiter().GetResult();
        }
        catch (SocketException e)
        {
            _bridgeProblem = $"port {settings.Port} is in use, so IDS Charting gets no live prices ({e.Message})";
            _log.LogError("Price Tails: {Problem}", _bridgeProblem);
        }

        _icons = new()
        {
            [StatusLevel.Green] = Dot(Color.FromArgb(0x2e, 0x9e, 0x44)),
            [StatusLevel.Amber] = Dot(Color.FromArgb(0xe8, 0x9b, 0x0c)),
            [StatusLevel.Red] = Dot(Color.FromArgb(0xd0, 0x2b, 0x2b)),
        };
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open charts", null, (_, _) => OpenCharts());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Update now", null, (_, _) => StartRun());
        menu.Items.Add("Self-test", null, async (_, _) => await SelfTestAsync());
        menu.Items.Add("Export logs", null, (_, _) => ExportLogs());
        menu.Items.Add("Edit ETF list", null, (_, _) => EditEtfs());
        menu.Items.Add("Manual", null, (_, _) => OpenManual());
        menu.Items.Add("Open log", null, (_, _) => OpenLog());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => Exit());
        _icon = new NotifyIcon { ContextMenuStrip = menu, Visible = true };
        _icon.DoubleClick += (_, _) => OpenCharts();

        SystemEvents.SessionEnding += OnSessionEnding;
        var ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _exitSignal = AppSignal.Listen(() => ui.Post(_ =>
        {
            _log.LogInformation("Asked to exit by setup or uninstall");
            Exit();
        }, null));
        _scheduleTimer.Tick += (_, _) => CheckSchedule();
        _tailsTimer.Tick += async (_, _) => await WatchTailsAsync();
        _scheduleTimer.Start();
        _tailsTimer.Start();
        UpdateStatus();
        if (_setupProblem is not null) Balloon("IDS Price Service cannot update", _setupProblem, ToolTipIcon.Error);
        else if (_bridgeProblem is not null) Balloon("No live prices", _bridgeProblem, ToolTipIcon.Warning);
        // The start-up catch-up, once the message loop runs.
        var once = new System.Windows.Forms.Timer { Interval = 3_000 };
        once.Tick += (_, _) => { once.Dispose(); _rewriteDue = ClassicRewriteDue(); CheckSchedule(); };
        once.Start();
    }

    /// <summary>A new or restored IDS folder while the store already has prices: write it now (see Scheduler).</summary>
    private bool ClassicRewriteDue()
    {
        if (_classic is null) return false;
        try
        {
            var storeHasPrices = _store.GetInstruments().Any(i => _store.GetLastDailyDate(i.Symbol) is not null);
            var due = Scheduler.IsClassicRewriteDue(storeHasPrices,
                new FileClassicDatabase(_settings.IdsFolder).AllHistory().Select(h => h.Updated));
            if (due) _log.LogInformation("The IDS folder holds only the original data: writing the downloaded prices to it now");
            return due;
        }
        catch (Exception e)
        {
            _log.LogWarning("Cannot tell whether the IDS folder needs writing ({Reason})", e.Message);
            return false;
        }
    }

    private SymbolResolver LoadResolver() => new(_store.GetInstruments(),
        _classic is null ? [] : new FileClassicDatabase(_settings.IdsFolder).AllSymbols());

    // ---- the daily update ----

    private void CheckSchedule()
    {
        if (_running || _selfTesting || _runner is null) return;
        var now = DateTimeOffset.UtcNow;
        var last = _runner.LastRun;
        var due = Scheduler.IsDailyDue(now, _runner.LastSession);
        var classicWaiting = last is { ClassicPending: true } && _classic is not null && !_classic.IsProgramRunning();
        var retry = Scheduler.IsRetryDue(now, last);
        var resting = last is { Problem: not null } && now - last.Finished < RetryAfterFailure;
        var rewrite = _rewriteDue && _classic is not null && !_classic.IsProgramRunning();
        if (rewrite) _rewriteDue = false;
        if ((due || classicWaiting || retry || rewrite) && !resting) StartRun();
        else UpdateStatus();
    }

    private async void StartRun()
    {
        if (_running || _selfTesting || _runner is null || _stop.IsCancellationRequested) return;
        _running = true;
        UpdateStatus();
        var first = _runner.LastSession is null;
        if (first)
            Balloon("Downloading price history",
                "The first update fetches about 360 instruments and takes 10 to 20 minutes. The icon turns green when it is done.");
        RunRecord? run = null;
        try
        {
            _runTask = Task.Run(() => _runner.RunAsync(_stop.Token));
            run = await _runTask;
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            return;
        }
        catch (Exception e)
        {
            _log.LogError(e, "Update stopped unexpectedly");
        }
        finally
        {
            _running = false;
            if (!_stop.IsCancellationRequested) UpdateStatus();
        }
        if (run is null || _stop.IsCancellationRequested) return;
        if (run.Problem is not null)
            Balloon("Price update failed", run.Problem, ToolTipIcon.Error);
        else if (run.ClassicPending)
            Balloon("Prices downloaded", "Close IDS Charting to finish the update: it carries on by itself once IDS Charting is closed.");
        else if (first)
            Balloon("Price history ready", "Open IDS Charting: the charts now run to the last trading day.");
    }

    // ---- Price Tails: tick "Enable DCOM Price Server" once per IDS Charting session ----

    private async Task WatchTailsAsync()
    {
        if (_bridgeProblem is not null) return;
        var window = PriceServerSwitch.ProgramWindow();
        if (window != _tailsWindow)
        {
            _tailsWindow = window;
            _tailsSeen = DateTime.UtcNow;
            _tailsHandled = false;
            return;
        }
        if (window == 0 || _tailsHandled || DateTime.UtcNow - _tailsSeen < TailsSettle) return;
        _tailsHandled = true;
        var result = await Task.Run(() => PriceServerSwitch.Enable(menuId: _settings.DdeSetupMenuId));
        _log.LogInformation("Live prices in IDS Charting: {Result}", result);
        if (result is not (PriceServerSwitch.Result.TurnedOn or PriceServerSwitch.Result.AlreadyOn or PriceServerSwitch.Result.ProgramNotRunning))
            Balloon("Live prices", "To see today's prices in IDS Charting, tick View > DDE Setup > Enable DCOM Price Server.");
    }

    // ---- menu ----

    private async Task SelfTestAsync()
    {
        if (_selfTesting) return;
        _selfTesting = true;   // no update starts meanwhile: the BDE check must not share the engine with one
        IReadOnlyList<string> lines;
        try
        {
            lines = await RunSelfTestAsync();
        }
        finally
        {
            _selfTesting = false;
        }
        if (_setupProblem is not null) lines = [.. lines, "FAIL  Setup: " + _setupProblem];
        _log.LogInformation("Self-test:{Lines}", string.Concat(lines.Select(l => Environment.NewLine + "    " + l)));
        MessageBox.Show(string.Join(Environment.NewLine, lines), "IDS Price Service self-test", MessageBoxButtons.OK,
            lines.Any(l => l.StartsWith("FAIL", StringComparison.Ordinal)) ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
    }

    private Task<IReadOnlyList<string>> RunSelfTestAsync() =>
        SelfTest.RunAsync([
            new("Price store", _ => Task.FromResult(
                $"{_store.GetInstruments().Count} instruments, prices to {_runner?.LastSession?.ToString("d MMM yyyy", CultureInfo.GetCultureInfo("en-GB")) ?? "none yet"}")),
            new("Yahoo", async ct =>
            {
                var q = await _live.GetQuoteAsync("^FTSE", ct);
                return $"FTSE 100 {q.Last.ToString("0.00", CultureInfo.InvariantCulture)} at {LondonCalendar.ToLondonTime(q.Time):dd/MM HH:mm}";
            }),
            new("IDS tables (BDE)", _ =>
            {
                if (_classic is null) throw new DirectoryNotFoundException($"no IDS Charting data in {_settings.IdsFolder}");
                if (_running) return Task.FromResult("not checked now: the update is using them");
                using var db = new BdeClassicDatabase(_settings.IdsFolder);
                return Task.FromResult($"{db.AllHistory().Count} charts in History.DB");
            }),
            new("Price Tails bridge", async ct =>
            {
                if (_bridgeProblem is not null) throw new InvalidOperationException(_bridgeProblem);
                using var c = new TcpClient();
                await c.ConnectAsync(IPAddress.Loopback, _server.Port, ct);
                return $"listening on 127.0.0.1:{_server.Port}";
            }),
            new("Price Tails settings", _ =>
            {
                using var key = Registry.CurrentUser.OpenSubKey(PriceTailsSettings.KeyPath, writable: false);
                var problems = PriceTailsSettings.Check(key is null ? null : new WindowsRegistryKey(key), _settings.Port);
                if (problems.Count > 0) throw new InvalidOperationException(string.Join("; ", problems) + " (run IDS Setup.exe again and click Repair)");
                return Task.FromResult($"IDS Charting asks 127.0.0.1:{_settings.Port}");
            }),
            new("IDS price server", _ =>
            {
                using var key = Registry.ClassesRoot.OpenSubKey($@"CLSID\{PriceServerClsid}\LocalServer32");
                return key?.GetValue(null) is string path
                    ? Task.FromResult(path)
                    : throw new InvalidOperationException("ReutersPriceServer.exe is not registered (run IDS Setup.exe again and click Repair)");
            }),
            new("Live prices in IDS Charting", _ => PriceServerSwitch.IsOn() switch
            {
                null => Task.FromResult("IDS Charting is not running"),
                true => Task.FromResult("Enable DCOM Price Server is ticked"),
                false => throw new InvalidOperationException("Enable DCOM Price Server is not ticked (View > DDE Setup)"),
            }),
        ], TimeSpan.FromSeconds(20));

    private void ExportLogs()
    {
        try
        {
            var zip = LogExport.Create(_paths, _store, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                DateTimeOffset.Now, _settings.IdsFolder);
            Process.Start("explorer.exe", $"/select,\"{zip}\"");
        }
        catch (Exception e)
        {
            MessageBox.Show(e.Message, "Export logs", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void EditEtfs()
    {
        EtfList.Load(_paths.Etfs);   // writes the default list if there is none
        Process.Start("notepad.exe", $"\"{_paths.Etfs}\"");
        Balloon("ETF list", "Save the file; the next update adds new ETFs with 12 months of history.");
    }

    // ---- IDS Charts ----

    private Microsoft.AspNetCore.Builder.WebApplication? _web;
    private int _webPort;
    private bool _chartsFailed;

    /// <summary>IDS Charts (phase B) on 127.0.0.1, on the first free port (another Windows user on this PC may have
    /// the usual one), recorded in charts.json for the IDS Charts shortcut. A failure is logged and the rest of the
    /// service carries on.</summary>
    private async Task StartChartsAsync()
    {
        var record = ChartsInstance.PathIn(_paths);
        var ports = ChartsInstance.Candidates(_settings.WebPort, ChartsInstance.Load(record));
        var id = Guid.NewGuid().ToString("N");
        try
        {
            (_web, _webPort) = await Ids.Web.IdsWebHost.StartOnFirstFreeAsync(new Ids.Web.WebOptions(_paths.Store,
                _settings.IdsFolder, LiveQuote: (symbol, ct) => _cache.GetAsync(symbol, ct), Log: _log, InstanceId: id),
                ports, _stop.Token);
            new ChartsInstance(_webPort, id).Save(record);
            _log.LogInformation("IDS Charts on {Url}", ChartsUrl);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _chartsFailed = true;
            _log.LogError(e, "IDS Charts could not start on port {Ports}", string.Join(", ", ports.Take(3)) + (ports.Count > 3 ? ", …" : ""));
        }
    }

    private string ChartsUrl => $"http://127.0.0.1:{_webPort}/";

    private void OpenCharts()
    {
        if (_web is null)
        {
            Balloon("IDS Charts", _chartsFailed
                ? "IDS Charts could not start (its ports may be in use). Open the log for details."
                : "IDS Charts is still starting: try again in a moment.", ToolTipIcon.Warning);
            return;
        }
        Process.Start(new ProcessStartInfo(ChartsUrl) { UseShellExecute = true });
    }

    private void OpenManual()
    {
        var manual = Path.Combine(AppContext.BaseDirectory, "manual.html");
        try
        {
            if (!File.Exists(manual)) File.WriteAllText(manual, UserSetup.ManualHtml());
            Process.Start(new ProcessStartInfo(manual) { UseShellExecute = true });
        }
        catch (Exception e)
        {
            _log.LogWarning("Cannot open the manual {Path} ({Reason})", manual, e.Message);
            Balloon("Manual", $"The manual could not be opened: {e.Message}", ToolTipIcon.Warning);
        }
    }

    private void OpenLog()
    {
        var file = _logs.TodaysFile;
        if (File.Exists(file)) Process.Start("notepad.exe", $"\"{file}\"");
        else Process.Start("explorer.exe", $"\"{_paths.Logs}\"");
    }

    private void Exit()
    {
        if (_exiting) return;
        _exiting = true;
        _log.LogInformation("IDS Price Service stopping");
        StopUpdate(StopWaitOnExit);
        _scheduleTimer.Stop();
        _tailsTimer.Stop();
        _server.StopAsync().Wait(TimeSpan.FromSeconds(2));
        try { _web?.StopAsync().Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
        _icon.Visible = false;
        ExitThread();
    }

    private void OnSessionEnding(object? sender, SessionEndingEventArgs e)
    {
        _log.LogInformation("Windows is {What}", e.Reason == SessionEndReasons.Logoff ? "signing out" : "shutting down");
        StopUpdate(StopWaitOnShutdown);
    }

    /// <summary>Asks a running update to stop and waits for it: it stops between two instruments, never in the
    /// middle of a write to the IDS tables, which a killed process could leave half done.</summary>
    private void StopUpdate(TimeSpan wait)
    {
        _stop.Cancel();
        if (_runTask is not { IsCompleted: false } run) return;
        _log.LogInformation("Waiting for the update to stop after the current instrument");
        try
        {
            if (!run.Wait(wait)) _log.LogWarning("The update did not stop within {Seconds} s", wait.TotalSeconds);
        }
        catch (AggregateException) { }   // cancelled or failed: either way it has stopped
    }

    // ---- icon ----

    private void UpdateStatus()
    {
        var status = _setupProblem is not null
            ? new ServiceStatus(StatusLevel.Red, _setupProblem)
            : StatusRules.Evaluate(_running, _runner?.LastRun, _runner?.LastSession, DateTimeOffset.UtcNow);
        _icon.Icon = _icons[status.Level];
        var text = "IDS Price Service: " + status.Text;
        _icon.Text = text.Length <= 127 ? text : text[..126] + "…";
    }

    private void Balloon(string title, string text, ToolTipIcon icon = ToolTipIcon.Info) => _icon.ShowBalloonTip(10_000, title, text, icon);

    /// <summary>A filled circle in the status colour.</summary>
    private static Icon Dot(Color color)
    {
        using var bmp = new Bitmap(16, 16);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var fill = new SolidBrush(color);
            g.FillEllipse(fill, 1, 1, 14, 14);
            using var edge = new Pen(Color.White, 1.5f);
            g.DrawEllipse(edge, 1, 1, 14, 14);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            SystemEvents.SessionEnding -= OnSessionEnding;
            _exitSignal?.Dispose();
            try { _web?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
            _stop.Cancel();
            _icon.Dispose();
            _scheduleTimer.Dispose();
            _tailsTimer.Dispose();
            _cache.Dispose();
            _store.Dispose();
            _http.Dispose();
        }
        base.Dispose(disposing);
    }
}
