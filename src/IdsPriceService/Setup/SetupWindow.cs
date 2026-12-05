using System.Diagnostics;
using System.Runtime.InteropServices;
using Ids.Service;
using Ids.Service.Setup;
using Microsoft.Extensions.Logging;

namespace IdsPriceService;

/// <summary>The setup window (setup spec 6.4): Install, Repair, Start again from the original IDS data.</summary>
internal sealed class SetupWindow : Form
{
    private readonly LaunchMode _mode;
    private readonly ServicePaths _paths;
    private readonly ServiceSettings _settings;
    private readonly ILogger _log;
    private readonly Label _ids = Line(), _bde = Line(), _service = Line(), _note = new() { AutoSize = false, Width = 520, Height = 90 };
    private readonly Button _install = new() { AutoSize = true }, _startAgain = new() { Text = "Start again from the original IDS data", AutoSize = true },
        _close = new() { Text = "Close", AutoSize = true };
    private bool _busy, _wrongAccount;
    private readonly LinkLabel _manual = new() { Text = "How to use it", AutoSize = true };

    public SetupWindow(LaunchMode mode, ServicePaths paths, ServiceSettings settings, ILogger log, Version? installed)
    {
        _mode = mode;
        _paths = paths;
        _settings = settings;
        _log = log;
        Text = "IDS Charting and IDS Price Service";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16);
        Font = new Font("Segoe UI", 10f);

        var layout = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, Margin = new Padding(0, 12, 0, 0) };
        var title = new Label { AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 0, 0, 8) };
        layout.Controls.AddRange([title, _ids, _bde, _service, _note, _manual, buttons]);
        Controls.Add(layout);
        _manual.LinkClicked += (_, _) => OpenManual();
        _close.Click += (_, _) => Close();
        _install.Click += async (_, _) => await InstallAsync();
        _startAgain.Click += async (_, _) => await StartAgainAsync();

        switch (mode)
        {
            case LaunchMode.NewerInstalled:
                title.Text = "A newer IDS Price Service is already installed";
                _note.Text = $"The installed version is {installed?.ToString(3)}; this file is version {Program.Version.ToString(3)}. Nothing was changed.";
                _ids.Visible = _bde.Visible = _service.Visible = false;
                buttons.Controls.Add(_close);
                break;
            case LaunchMode.Repair:
                title.Text = "IDS Price Service is already installed";
                _install.Text = "Repair";
                buttons.Controls.AddRange([_install, _startAgain, _close]);
                break;
            default:
                title.Text = "This sets up:";
                _install.Text = "Install";
                buttons.Controls.AddRange([_install, _close]);
                break;
        }
        AcceptButton = mode == LaunchMode.NewerInstalled ? _close : _install;
        CancelButton = _close;
        Shown += (_, _) => ActiveControl = mode == LaunchMode.NewerInstalled ? _close : _install;
        FormClosing += (_, e) => { if (_busy) e.Cancel = true; };   // never stop half way through copying the program
        if (mode != LaunchMode.NewerInstalled)
        {
            try { ShowPlan(); }
            catch (Exception e)
            {
                _log.LogError(e, "Setup: cannot look at this computer");
                _note.Text = $"Setup cannot look at this computer: {e.Message}";
            }
        }
    }

    private static Label Line() => new() { AutoSize = true, Margin = new Padding(8, 2, 0, 2) };

    private void ShowPlan()
    {
        _ids.Text = IdsFolder.Inspect(MachinePaths.Default.IdsFolder) switch
        {
            IdsFolderState.Ids => "√ IDS Charting in C:\\IDSWin (already there: your data is kept)",
            IdsFolderState.Foreign => "× C:\\IDSWin holds something other than IDS Charting: move it away first",
            _ => Payload.Ids() is null ? "× IDS Charting: " + MachineSetup.NoIds : "• IDS Charting in C:\\IDSWin",
        };
        _bde.Text = "• the database engine IDS Charting needs";
        _service.Text = "• IDS Price Service, which keeps the charts up to date";
        var needs = Needs();
        var notes = new List<string>();
        if (needs.Count > 0) notes.Add("Windows will ask once for permission to change the computer.");
        if (!SetupReport.SameAccount(Environment.UserName, SessionUser()))
        {
            // "Run as administrator" with another account's password: everything would go to that account.
            notes.Add($"IDS Setup is running as \"{Environment.UserName}\", not as the account signed in to Windows. " +
                "Close this and double-click IDS Setup instead (not Run as administrator).");
            _install.Enabled = _startAgain.Enabled = false;
            _wrongAccount = true;
        }
        if (MachineSetup.IdsRunning()) notes.Add("Close IDS Charting first.");
        _note.Text = string.Join("\n", notes);
    }

    private IReadOnlyList<MachineNeed> Needs()
    {
        try
        {
            using var hklm = WindowsRegistryKey.LocalMachine32(writable: false);
            return MachineSetup.Check(MachinePaths.Default, hklm);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            _log.LogWarning("Setup: cannot check the computer's settings ({Reason})", e.Message);
            return [MachineNeed.BdeMissing];
        }
    }

    private async Task InstallAsync()
    {
        try { await InstallStepsAsync(); }
        catch (Exception e)
        {
            _log.LogError(e, "Setup stopped");
            Done(false, $"Setup stopped: {e.Message}\nPress {_install.Text} to try again, or send the logs in {_paths.Logs}.");
        }
    }

    private async Task InstallStepsAsync()
    {
        if (MachineSetup.IdsRunning())
        {
            _note.Text = "Close IDS Charting first, then press " + _install.Text + " again.";
            return;
        }
        SetBusy(true);
        _note.Text = "Setting up…";
        IReadOnlyList<string> machineProblems = [];
        var needs = Needs();
        if (needs.Contains(MachineNeed.IdsForeign))
        {
            Done(false, $"{MachinePaths.Default.IdsFolder} holds something other than IDS Charting. Move it away first, then run IDS Setup again.");
            return;
        }
        if (needs.Count > 0)
        {
            _log.LogInformation("Setup: the computer needs {Needs}", string.Join(", ", needs));
            var machine = await Task.Run(() => Elevation.RunMachinePart(_paths.Logs));
            if (machine is null)
            {
                Done(false, "Windows did not give permission. Nothing on the computer was changed. Press " + _install.Text + " to try again.");
                return;
            }
            var left = Needs();
            _ids.Text = (left.Contains(MachineNeed.IdsMissing) ? "× " : "√ ") + "IDS Charting in C:\\IDSWin";
            _bde.Text = (left.Any(n => n is MachineNeed.BdeMissing or MachineNeed.NetDirSetting or MachineNeed.SharedMemory) ? "× " : "√ ")
                + "the database engine IDS Charting needs";
            if (left.Contains(MachineNeed.IdsMissing))
            {
                Done(false, string.Join("\n", machine));
                return;
            }
            machineProblems = machine;
        }
        else
        {
            _ids.Text = "√ IDS Charting in C:\\IDSWin";
            _bde.Text = "√ the database engine IDS Charting needs";
        }

        var user = await Task.Run(() => InstallSteps.Run(new UserSetup(_log), Environment.ProcessPath!, InstallPaths.Default, _settings, _log));
        _service.Text = (user.Count == 0 ? "√ " : "× ") + "IDS Price Service, which keeps the charts up to date";
        var problems = SetupReport.Final(machineProblems, Needs(), user);
        Done(problems.Count == 0, problems.Count == 0
            ? "Done. The first price update is running (10–20 minutes). Keep IDS Charting closed until the dot by the clock turns green."
            : string.Join("\n", problems));
    }

    private async Task StartAgainAsync()
    {
        if (Payload.Ids() is not { } ids)
        {
            _note.Text = MachineSetup.NoIds;
            return;
        }
        if (MachineSetup.IdsRunning())
        {
            _note.Text = "Close IDS Charting first, then try again.";
            return;
        }
        if (MessageBox.Show(this,
                "This replaces IDS Charting's data with the original from 2003. Anything saved in IDS Charting since the install, " +
                "such as new analyses, is lost. A backup is made first.\n\nStart again from the original IDS data?",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        SetBusy(true);
        _note.Text = "Putting the original IDS data back…";
        try
        {
            var backup = await Task.Run(() =>
            {
                AppSignal.StopAndWait(TimeSpan.FromSeconds(60));
                using var zip = ids();
                return IdsFolder.StartAgain(zip, MachinePaths.Default.IdsFolder, _paths.Backups, DateTimeOffset.Now);
            });
            _log.LogInformation("Setup: IDS data replaced by the original; backup {Backup}", backup);
            new UserSetup(_log).StartApp(InstallPaths.Default);
            Done(true, $"Done. The original IDS data is back, and all prices are being written again (keep IDS Charting closed until the dot turns green).\nThe data you had is in {backup}.");
        }
        catch (Exception e)
        {
            _log.LogError(e, "Start again from the original IDS data failed");
            Done(false, $"Putting the original data back did not finish: {e.Message}\nNothing was changed if the message says so; your data is also in the backups folder.");
            try { new UserSetup(_log).StartApp(InstallPaths.Default); } catch (Exception) { }
        }
    }

    private void Done(bool ok, string text)
    {
        _note.Text = text;
        _note.ForeColor = ok ? SystemColors.ControlText : Color.DarkRed;
        SetBusy(false);
        if (ok) _install.Visible = _startAgain.Visible = false;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _install.Enabled = _startAgain.Enabled = !busy && !_wrongAccount;
        _close.Enabled = !busy;
        UseWaitCursor = busy;
    }

    private void OpenManual()
    {
        try
        {
            var file = Path.Combine(Path.GetTempPath(), "IDS manual.html");
            File.WriteAllText(file, UserSetup.ManualHtml());
            Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
        }
        catch (Exception e) { _note.Text = $"The manual could not be opened: {e.Message}"; }
    }

    /// <summary>The user signed in to this Windows session (null if Windows does not say).</summary>
    private static string? SessionUser()
    {
        try
        {
            if (!WTSQuerySessionInformationW(IntPtr.Zero, -1, 5 /* WTSUserName */, out var buffer, out _)) return null;
            try { return Marshal.PtrToStringUni(buffer) is { Length: > 0 } name ? name : null; }
            finally { WTSFreeMemory(buffer); }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WTSQuerySessionInformationW(IntPtr server, int sessionId, int infoClass, out IntPtr buffer, out int bytes);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr memory);
}
