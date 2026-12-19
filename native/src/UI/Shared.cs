// Controls used by both the tray panel and the dashboard: the DPI slider (stops only at the profile's
// levels), the polling-rate slider, window helpers (rounded corners, shadow) and the app's labels.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Hades.UI;

public sealed class DpiControl
{
    readonly Core _core;
    public readonly Slider S;
    public readonly Label Val;
    List<int> _lv;
    int _cur;
    public Action<int> OnLevel;

    public DpiControl(Core core)
    {
        _core = core;
        S = new Slider(200, 10000, 1, 800) { Tip = "DPI" };
        Val = new Label("", Th.F(14)) { Align = StringAlignment.Far };
        Load();
        S.Input = v => { _cur = Nearest(v); Show(); };
        S.Change = _ => { Show(); _core.SetCurrentDpi(_cur); OnLevel?.Invoke(_cur); };
    }

    void Load()
    {
        var p = _core.Active;
        _lv = p.DpiLevels.Take(p.DpiActive).ToList();
        _cur = Math.Max(1, Math.Min(p.DpiCurrent, _lv.Count));
        Show();
    }

    int Nearest(double v)
    {
        int best = 0;
        for (int i = 1; i < _lv.Count; i++) if (Math.Abs(_lv[i] - v) < Math.Abs(_lv[best] - v)) best = i;
        return best + 1;
    }

    void Show()
    {
        S.Value = _lv[_cur - 1];
        Val.Text = $"{_lv[_cur - 1]} DPI";
        S.Invalidate(); Val.Invalidate();
    }

    /// <summary>The mouse's own DPI buttons changed the level: move the slider (unless it is being dragged).</summary>
    public void Follow() { if (!S.Dragging) Load(); }

    public float Place(W parent, RectangleF r)
    {
        parent.Add(S); parent.Add(Val);
        var row = new Row(new RectangleF(r.X, r.Y, r.Width, Th.D(24)));
        Val.B = row.Right(Th.D(84));
        S.B = row.Rest(Th.D(22));
        return Th.D(24);
    }
}

public sealed class PollingControl
{
    static readonly int[] Rates = { 125, 250, 500, 1000 };
    readonly Core _core;
    public readonly Slider S;
    public readonly Label Val;
    readonly List<Label> _stops = new();

    public PollingControl(Core core)
    {
        _core = core;
        var hz = core.Active.PollingHz;
        S = new Slider(0, 3, 1, Math.Max(0, Array.IndexOf(Rates, hz))) { Tip = "Polling rate" };
        Val = new Label($"{hz} Hz", Th.F(14)) { Align = StringAlignment.Far };
        S.Input = v => { Val.Text = $"{Rates[(int)v]} Hz"; Val.Invalidate(); };
        S.Change = v => _core.SetPolling(Rates[(int)v]);
        foreach (var r in Rates) _stops.Add(new Label(r.ToString(), Th.F(11), Th.Muted));
    }

    public float Place(W parent, RectangleF r)
    {
        parent.Add(S); parent.Add(Val);
        var row = new Row(new RectangleF(r.X, r.Y, r.Width, Th.D(24)));
        Val.B = row.Right(Th.D(84));
        S.B = row.Rest(Th.D(22));
        // labels under the stops (the slider's thumb travels inside 8 px of padding)
        float x0 = S.B.X + Th.D(8), x1 = S.B.Right - Th.D(8), y = r.Y + Th.D(24);
        for (int i = 0; i < _stops.Count; i++)
        {
            var l = _stops[i];
            float cx = x0 + (x1 - x0) * i / (_stops.Count - 1), w = Th.D(40);
            l.B = new RectangleF(cx - w / 2, y, w, Th.D(16));
            l.Align = i == 0 ? StringAlignment.Near : i == _stops.Count - 1 ? StringAlignment.Far : StringAlignment.Center;
            if (i == 0) l.B.X = cx - Th.D(4); else if (i == _stops.Count - 1) l.B.X = cx - w + Th.D(4);
            parent.Add(l);
        }
        return Th.D(42);
    }
}

public static class Win
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();

    /// <summary>Windows 11 rounded corners, a dark title area and a thin border colour.</summary>
    public static void Round(IntPtr h, bool small = false, Color? border = null)
    {
        int v = small ? 3 : 2;                    // DWMWCP_ROUNDSMALL / DWMWCP_ROUND
        DwmSetWindowAttribute(h, 33, ref v, 4);
        int dark = 1;
        DwmSetWindowAttribute(h, 20, ref dark, 4);
        if (border != null) { var c = border.Value; int bgr = c.R | (c.G << 8) | (c.B << 16); DwmSetWindowAttribute(h, 34, ref bgr, 4); }
    }

    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
    [DllImport("shcore.dll")] static extern int SetProcessDpiAwareness(int v);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr mon, int type, out uint x, out uint y);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point p, uint flags);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);

    /// <summary>Draw at each screen's real scale (per-monitor v2), like the browser-based version did.</summary>
    public static void MakeDpiAware()
    {
        try { if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return; } catch (Exception) { }
        try { if (SetProcessDpiAwareness(2) == 0) return; } catch (Exception) { }
        SetProcessDPIAware();
    }

    /// <summary>A forced scale for the off-screen checks (0 = use the screen's).</summary>
    public static float Forced;

    /// <summary>The scale of the screen under the mouse (1.25 at 125 %).</summary>
    public static float Scale()
    {
        if (Forced > 0) return Forced;
        try
        {
            var mon = MonitorFromPoint(Cursor.Position, 2);   // MONITOR_DEFAULTTONEAREST
            if (GetDpiForMonitor(mon, 0, out var x, out _) == 0 && x > 0) return x / 96f;
        }
        catch (Exception) { }
        using var g = Graphics.FromHwnd(IntPtr.Zero);
        return g.DpiX / 96f;
    }

    /// <summary>The scale of the screen a window is on.</summary>
    public static float ScaleOf(IntPtr h)
    {
        if (Forced > 0) return Forced;
        try { var d = GetDpiForWindow(h); if (d > 0) return d / 96f; } catch (Exception) { }
        return Scale();
    }

    public const int WM_DPICHANGED = 0x02E0;
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    /// <summary>The new scale and the window rectangle Windows suggests in WM_DPICHANGED.</summary>
    public static (float scale, Rectangle rect) DpiChanged(Message m)
    {
        float s = ((int)(long)m.WParam & 0xFFFF) / 96f;
        var r = (RECT)Marshal.PtrToStructure(m.LParam, typeof(RECT));
        return (Forced > 0 ? Forced : s, Rectangle.FromLTRB(r.L, r.T, r.R, r.B));
    }
}

public static class Words
{
    public static readonly Dictionary<string, string> ButtonLabels = new()
    {
        ["left"] = "Left click", ["right"] = "Right click", ["wheel_click"] = "Wheel click", ["side_back"] = "Side: back",
        ["side_forward"] = "Side: forward", ["side_third"] = "Side: third button", ["dpi_up"] = "DPI +", ["dpi_down"] = "DPI −",
    };
    public static readonly Dictionary<long, string> MouseActions = new() { [240] = "Left click", [241] = "Right click", [242] = "Middle click", [244] = "Back", [243] = "Forward" };
    public static readonly Dictionary<long, string> Media = new()
    {
        [387] = "Media player", [205] = "Play / pause", [183] = "Stop", [181] = "Next track", [182] = "Previous track",
        [226] = "Mute", [233] = "Volume up", [234] = "Volume down", [404] = "My PC", [545] = "Search", [547] = "Browser home",
    };
    public static readonly long[] MediaOrder = { 387, 205, 183, 181, 182, 226, 233, 234 };
    public static readonly long[] WinMedia = { 404, 545, 547 };
    public static readonly (string name, int mods, long key)[] Shortcuts =
    {
        ("Desktop", 8, 0x07), ("Run", 8, 0x15), ("Maximise", 8, 0x52), ("Minimise", 8, 0x51),
        ("New", 1, 0x11), ("Cut", 1, 0x1B), ("Copy", 1, 0x06), ("Paste", 1, 0x19), ("Save", 1, 0x16), ("Print", 1, 0x13),
        ("Find", 1, 0x09), ("Undo", 1, 0x1D), ("Redo", 1, 0x1C), ("Select all", 1, 0x04),
    };
    public static readonly Dictionary<long, string> DpiActions = new() { [1] = "DPI up", [2] = "DPI down", [3] = "DPI loop" };
    public static readonly (int mode, string name)[] MacroModes = { (0, "Runs once when pressed"), (2, "Loops until any button is pressed"), (1, "Loops until the button is released") };
    public static readonly (int bit, string name)[] Mods = { (1, "Ctrl"), (2, "Shift"), (4, "Alt"), (8, "Win") };

    static readonly (string name, int usage)[] Named =
    {
        ("Enter", 40), ("Escape", 41), ("Backspace", 42), ("Tab", 43), ("Space", 44), ("Minus", 45), ("Equal", 46), ("BracketLeft", 47),
        ("BracketRight", 48), ("Backslash", 49), ("Semicolon", 51), ("Quote", 52), ("Backquote", 53), ("Comma", 54), ("Period", 55), ("Slash", 56),
        ("CapsLock", 57), ("PrintScreen", 70), ("ScrollLock", 71), ("Pause", 72), ("Insert", 73), ("Home", 74), ("PageUp", 75), ("Delete", 76), ("End", 77),
        ("PageDown", 78), ("ArrowRight", 79), ("ArrowLeft", 80), ("ArrowDown", 81), ("ArrowUp", 82), ("ControlLeft", 224), ("ShiftLeft", 225),
        ("AltLeft", 226), ("MetaLeft", 227), ("ControlRight", 228), ("ShiftRight", 229), ("AltRight", 230), ("MetaRight", 231),
    };

    public static string KeyName(long usage)
    {
        if (usage >= 4 && usage <= 29) return ((char)(usage + 61)).ToString();
        if (usage >= 30 && usage <= 38) return (usage - 29).ToString();
        if (usage == 39) return "0";
        if (usage >= 58 && usage <= 69) return "F" + (usage - 57);
        var n = Named.FirstOrDefault(x => x.usage == usage);
        if (n.name == null) return $"key {usage}";
        // same wording as the web version (keyName in ui/js/sliders.js)
        return n.name.EndsWith("Left") ? n.name.Substring(0, n.name.Length - 4) : n.name.EndsWith("Right") ? n.name.Substring(0, n.name.Length - 5) + " (right)" : n.name;
    }

    /// <summary>Windows key (with the extended flag) -> HID usage id, or null.</summary>
    public static int? HidUsage(Keys k, bool rightSide = false)
    {
        if (k >= Keys.A && k <= Keys.Z) return k - Keys.A + 4;
        if (k >= Keys.D1 && k <= Keys.D9) return k - Keys.D1 + 30;
        if (k == Keys.D0) return 39;
        if (k >= Keys.F1 && k <= Keys.F12) return k - Keys.F1 + 58;
        return k switch
        {
            Keys.Enter => 40, Keys.Escape => 41, Keys.Back => 42, Keys.Tab => 43, Keys.Space => 44, Keys.OemMinus => 45, Keys.Oemplus => 46,
            Keys.OemOpenBrackets => 47, Keys.OemCloseBrackets => 48, Keys.OemPipe => 49, Keys.OemSemicolon => 51, Keys.OemQuotes => 52,
            Keys.Oemtilde => 53, Keys.Oemcomma => 54, Keys.OemPeriod => 55, Keys.OemQuestion => 56, Keys.CapsLock => 57,
            Keys.PrintScreen => 70, Keys.Scroll => 71, Keys.Pause => 72, Keys.Insert => 73, Keys.Home => 74, Keys.PageUp => 75,
            Keys.Delete => 76, Keys.End => 77, Keys.PageDown => 78, Keys.Right => 79, Keys.Left => 80, Keys.Down => 81, Keys.Up => 82,
            Keys.ControlKey or Keys.LControlKey => rightSide ? 228 : 224, Keys.RControlKey => 228,
            Keys.ShiftKey or Keys.LShiftKey => rightSide ? 229 : 225, Keys.RShiftKey => 229,
            Keys.Menu or Keys.LMenu => rightSide ? 230 : 226, Keys.RMenu => 230,
            Keys.LWin => 227, Keys.RWin => 231,
            _ => null,
        };
    }
    public static bool IsModifierUsage(int u) => u >= 224 && u <= 231;

    public static string Describe(Binding b, IList<Macro> macros)
    {
        if (b == null) return "Disabled";
        switch (b.Kind)
        {
            case "mouse": return MouseActions.TryGetValue(b.Value, out var m) ? m : "Mouse button";
            case "key":
            case "combo":
                var sc = Shortcuts.FirstOrDefault(s => s.mods == b.Mods && s.key == b.Value);
                if (sc.name != null) return sc.name;
                return string.Join(" + ", Mods.Where(x => (b.Mods & x.bit) != 0).Select(x => x.name).Append(KeyName(b.Value)));
            case "media": return Media.TryGetValue(b.Value, out var md) ? md : "Media key";
            case "dpi": return DpiActions.TryGetValue(b.Value, out var d) ? d : "DPI";
            case "macro": return "Macro: " + (macros?.FirstOrDefault(x => x.Slot == b.Value)?.Name ?? $"slot {b.Value}");
            case "disabled": return "Disabled";
            case "fire": return $"Fire: {(MouseActions.TryGetValue(b.Value, out var f) ? f : KeyName(b.Value))} {(b.Mode != 0 ? "×" + b.Mode : "nonstop")}";
            default: return "Kept from the MeeTion app";
        }
    }

    static readonly Dictionary<string, string> BrowserNames = new()
    { ["brave.exe"] = "Brave", ["chrome.exe"] = "Chrome", ["msedge.exe"] = "Edge", ["firefox.exe"] = "Firefox", ["opera.exe"] = "Opera", ["opera_gx.exe"] = "Opera GX", ["vivaldi.exe"] = "Vivaldi" };
    public static string BrowserName(string exe) => BrowserNames.TryGetValue(exe, out var n) ? n : exe;
    public static string GameLabel(string g)
    {
        int bar = g.IndexOf('|');
        return bar < 0 ? g : $"{BrowserName(g.Substring(0, bar))}: {g.Substring(bar + 1)}";
    }
    /// <summary>"Old School RuneScape - Play - Brave" -> "Old School RuneScape - Play".</summary>
    public static string CleanTitle(string t) => System.Text.RegularExpressions.Regex.Replace(t ?? "",
        @"\s+[-\u2013\u2014]\s+(Brave|Google Chrome|Microsoft\u200b? Edge|Mozilla Firefox|Opera|Vivaldi)(\s+[-\u2013\u2014].*)?$", "",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
}
