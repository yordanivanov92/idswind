using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Ids.Bridge;

/// <summary>
/// Ticks View → DDE Setup → "Enable DCOM Price Server" in a running IdsWinV2. The program does not save
/// the tick, and without it there are no Price Tails.
/// <list type="bullet">
/// <item>The DDE Setup form (window class TDDEForm) exists, hidden, from startup, but VCL creates the
/// check box's window only when the form is first shown. Until then the form is opened through its menu
/// command (WM_COMMAND with the "DDE Setup" item's id to the main form), ticked, and closed again.</item>
/// <item>The tick is made the way a click reaches a VCL check box: a BN_CLICKED WM_COMMAND to the box's
/// parent, which hands it to the box (CN_COMMAND → Toggle → OnClick, which starts ReutersPriceServer).</item>
/// <item>Messages are posted, not sent, so an error box the program might show cannot block the caller.</item>
/// </list>
/// Proven under Wine (docs/spikes/S3-price-tails.md); Wine cannot read another process's menu, so there the
/// menu id has to be given.
/// </summary>
[SupportedOSPlatform("windows")]
public static class PriceServerSwitch
{
    public enum Result { ProgramNotRunning, AlreadyOn, TurnedOn, MenuNotFound, CheckboxNotFound, DidNotTurnOn }

    private const string MainClass = "TIDSMainForm";
    private const string FormClass = "TDDEForm";
    private const string MenuText = "DDE Setup";
    private const string BoxText = "Enable DCOM Price Server";
    private const string CloseText = "Close";

    /// <param name="menuId">The "DDE Setup" command id, when the main menu cannot be read (Wine).</param>
    public static Result Enable(TimeSpan? wait = null, int? menuId = null)
    {
        var timeout = wait ?? TimeSpan.FromSeconds(10);
        var form = FindWindowW(FormClass, null);
        if (form == 0) return Result.ProgramNotRunning;

        var box = Child(form, "TCheckBox", BoxText);
        var openedHere = false;
        if (box == 0)
        {
            var main = FindWindowW(MainClass, null);
            var id = menuId ?? (main == 0 ? null : FindMenuId(GetMenu(main), MenuText));
            if (id is null) return Result.MenuNotFound;
            PostMessageW(main, WM_COMMAND, id.Value & 0xFFFF, 0);
            openedHere = true;
            box = WaitFor(() => Child(form, "TCheckBox", BoxText), timeout);
            if (box == 0) return Result.CheckboxNotFound;
        }

        var result = Result.AlreadyOn;
        if (!IsChecked(box))
        {
            Click(box);
            result = WaitFor(() => IsChecked(box) ? 1 : 0, timeout) == 1 ? Result.TurnedOn : Result.DidNotTurnOn;
        }
        if (openedHere && Child(form, "TBitBtn", CloseText) is var close && close != 0)
        {
            Click(close);
            WaitFor(() => IsWindowVisible(form) ? 0 : 1, timeout);
        }
        return result;
    }

    /// <summary>The DDE Setup form's window, 0 when IdsWinV2 is not running. A new value means a new program session.</summary>
    public static nint ProgramWindow() => FindWindowW(FormClass, null);

    /// <summary>True when IdsWinV2 runs and the box is ticked; null when the program is not running.</summary>
    public static bool? IsOn()
    {
        var form = FindWindowW(FormClass, null);
        if (form == 0) return null;
        var box = Child(form, "TCheckBox", BoxText);
        return box != 0 && IsChecked(box);
    }

    /// <summary>Diagnostics for the Windows test: the DDE Setup form's windows and the main menu.</summary>
    public static IReadOnlyList<string> Describe()
    {
        var lines = new List<string>();
        var form = FindWindowW(FormClass, null);
        if (form == 0) return ["IDS Charting is not running (no TDDEForm window)"];
        lines.Add($"{FormClass} 0x{form:x} visible={IsWindowVisible(form)}");
        EnumChildWindows(form, (hwnd, _) =>
        {
            lines.Add($"  {ClassName(hwnd)} 0x{hwnd:x} \"{WindowText(hwnd)}\" visible={IsWindowVisible(hwnd)} check={SendMessageW(hwnd, BM_GETCHECK, 0, 0)}");
            return true;
        }, 0);
        var main = FindWindowW(MainClass, null);
        var menu = main == 0 ? 0 : GetMenu(main);
        lines.Add($"{MainClass} 0x{main:x} menu 0x{menu:x} ({GetMenuItemCount(menu)} items; -1: unreadable)");
        lines.Add($"\"{MenuText}\" command id: {FindMenuId(menu, MenuText)?.ToString() ?? "not found"}");
        return lines;
    }

    private static T WaitFor<T>(Func<T> probe, TimeSpan timeout) where T : IEquatable<T>
    {
        var until = DateTime.UtcNow + timeout;
        var value = probe();
        while (value.Equals(default(T)!) && DateTime.UtcNow < until)
        {
            Thread.Sleep(100);
            value = probe();
        }
        return value;
    }

    private static void Click(nint button) =>
        PostMessageW(GetParent(button), WM_COMMAND, (GetDlgCtrlID(button) & 0xFFFF) | (BN_CLICKED << 16), button);

    private static bool IsChecked(nint box) => SendMessageW(box, BM_GETCHECK, 0, 0) == BST_CHECKED;

    /// <summary>The first descendant window of that class whose text, without '&amp;', is the given text.</summary>
    private static nint Child(nint parent, string className, string text)
    {
        nint found = 0;
        EnumChildWindows(parent, (hwnd, _) =>
        {
            if (ClassName(hwnd) != className || !WindowText(hwnd).Replace("&", "").Trim().Equals(text, StringComparison.OrdinalIgnoreCase))
                return true;
            found = hwnd;
            return false;
        }, 0);
        return found;
    }

    /// <summary>The command id of the menu item with that text (without '&amp;' and any shortcut after a tab).</summary>
    internal static int? FindMenuId(nint menu, string text)
    {
        if (menu == 0) return null;
        var n = GetMenuItemCount(menu);
        for (var i = 0; i < n; i++)
        {
            if (GetSubMenu(menu, i) is var sub && sub != 0)
            {
                if (FindMenuId(sub, text) is { } id) return id;
                continue;
            }
            var sb = new StringBuilder(256);
            GetMenuStringW(menu, (uint)i, sb, sb.Capacity, MF_BYPOSITION);
            if (sb.ToString().Split('\t')[0].Replace("&", "").Trim().Equals(text, StringComparison.OrdinalIgnoreCase))
                return (int)GetMenuItemID(menu, i);
        }
        return null;
    }

    private static string ClassName(nint hwnd)
    {
        var sb = new StringBuilder(256);
        GetClassNameW(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    private static string WindowText(nint hwnd)
    {
        var sb = new StringBuilder(256);
        GetWindowTextW(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    private const uint WM_COMMAND = 0x0111;
    private const uint BM_GETCHECK = 0x00F0;
    private const int BN_CLICKED = 0;
    private const nint BST_CHECKED = 1;
    private const uint MF_BYPOSITION = 0x400;

    private delegate bool EnumProc(nint hwnd, nint lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowW(string? className, string? windowName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumChildWindows(nint parent, EnumProc callback, nint lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint hwnd, StringBuilder name, int max);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(nint hwnd, StringBuilder text, int max);

    [DllImport("user32.dll")]
    private static extern nint SendMessageW(nint hwnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(nint hwnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern nint GetParent(nint hwnd);

    [DllImport("user32.dll")]
    private static extern int GetDlgCtrlID(nint hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint hwnd);

    [DllImport("user32.dll")]
    private static extern nint GetMenu(nint hwnd);

    [DllImport("user32.dll")]
    private static extern int GetMenuItemCount(nint menu);

    [DllImport("user32.dll")]
    private static extern nint GetSubMenu(nint menu, int pos);

    [DllImport("user32.dll")]
    private static extern uint GetMenuItemID(nint menu, int pos);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetMenuStringW(nint menu, uint item, StringBuilder text, int max, uint flags);
}
