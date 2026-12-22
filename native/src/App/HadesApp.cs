// The app: tray icon and menu, the tray panel, the dashboard (made on first use and freed when closed),
// background services, the system-wide shortcut.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Hades.UI;

namespace Hades.App;

/// <summary>A registered system-wide shortcut. Ok is false if another program already uses it.</summary>
public sealed class HotkeyWindow : NativeWindow, IDisposable
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, int mods, int vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    const int WM_HOTKEY = 0x0312, MOD_NOREPEAT = 0x4000;
    readonly Action _press;
    public readonly bool Ok;
    public HotkeyWindow(string combo, Action press)
    {
        _press = press;
        var (mods, vk) = HotkeyParse.Parse(combo);
        CreateHandle(new CreateParams { Caption = "HadesHotkey", Parent = new IntPtr(-3) });   // message-only window
        Ok = RegisterHotKey(Handle, 1, mods | MOD_NOREPEAT, vk);
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY) _press();
        base.WndProc(ref m);
    }
    public void Dispose() { if (Handle != IntPtr.Zero) { UnregisterHotKey(Handle, 1); DestroyHandle(); } }
}

public sealed class HadesApp : ApplicationContext
{
    public const string AppName = "HadesControl";
    public readonly string Dir;
    public readonly Settings Settings;
    public readonly Core Core;
    public readonly MouseDevice Device;
    public readonly LightTiming Timing;
    public readonly Watcher Watcher;
    readonly PresenceMonitor _presence;
    public volatile bool Present;
    bool _vendorWas;
    readonly SynchronizationContext _ui;
    readonly NotifyIcon _icon;
    HotkeyWindow _hotkey;
    TrayPanel _panel;
    Dashboard _main;
    readonly StreamWriter _log;
    public string ExePath => Application.ExecutablePath;
    /// <summary>The app's state changed (profiles, settings, pause): open windows redraw.</summary>
    public event Action Changed;
    public event Action DpiFollowed;

    public readonly bool Headless;

    public HadesApp(string dataDir, bool dryRun, bool open, bool headless = false)
    {
        Headless = headless;
        if (SynchronizationContext.Current == null) SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        _ui = SynchronizationContext.Current;
        Dir = dataDir;
        Directory.CreateDirectory(Dir);
        try { _log = new StreamWriter(new FileStream(Path.Combine(Dir, "hades-native.log"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true }; } catch (IOException) { }
        Log("start");
        Settings = new Settings(Path.Combine(Dir, "settings.json"));
        Perf.Log = Log;
        ColourPicker.RecentFile = Path.Combine(Dir, "recent_colours.json");
        if (dryRun) Settings.DryRunThisRun = true;
        var store = new Store(Path.Combine(Dir, "profiles.json"), InitialState);
        Device = new MouseDevice(HidTransport.Open, dryRun: Settings.EffectiveDryRun, log: Log);
        var vendor = Services.VendorGuard();
        Device.WriteGuard = () =>
        {
            if (!Settings.FirstWriteOk) throw new NotAllowed("Open Hades Control and confirm before it changes the mouse");
            vendor();
        };
        Timing = new LightTiming(Path.Combine(Dir, "light_timing.json"));
        Core = new Core(store, Device, new MacroStore(Path.Combine(Dir, "macros.json")), Timing);
        if (!File.Exists(store.Path)) store.Save(Core.St);           // keep the first-run import
        Watcher = new Watcher(Core.GameRules, AutoSwitched, Core.St.ActiveId);
        Core.OnManualSelect = pid => Watcher.SetManual(pid);
        Core.OnPause = p => Watcher.SetPaused(p);
        Core.Changed += () => Post(Fire);
        _presence = new PresenceMonitor(Probe, ResendAll);
        Device.OnGone = _presence.Rearm;                              // a failed write is redone on the next check

        if (!headless) Device.ButtonHeld = () => new[] { 1, 2, 4, 5, 6 }.Any(k => (GetAsyncKeyState(k) & 0x8000) != 0);   // left, right, middle, side buttons

        if (headless) return;                                         // off-screen checks: no tray icon, no shortcut, no threads
        _icon = new NotifyIcon { Icon = Art.AppIcon(), Text = "Hades Control", Visible = true };
        _icon.MouseUp += (_, e) => { if (e.Button == MouseButtons.Left) TogglePanel(); };
        _icon.ContextMenuStrip = new ContextMenuStrip { Renderer = new DarkMenu(), ShowImageMargin = false, ShowCheckMargin = true };
        _icon.ContextMenuStrip.Opening += (_, _) => BuildMenu();
        BuildMenu();

        _presence.Start();
        Watcher.Start();
        WarmUp();
        StartHotkey(Settings.TrayHotkey);
        if (open) Post(OpenMain);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [System.Runtime.InteropServices.DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr process);

    void Fire() { Changed?.Invoke(); }

    /// <summary>Back to just the tray icon: drop the pictures the windows used and hand the memory back to Windows.</summary>
    void FreeMemory()
    {
        if (MainOpen || _panel is { Visible: true }) return;
        Art.DropAll(); Th.DropCards();
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        EmptyWorkingSet(GetCurrentProcess());
    }
    System.Windows.Forms.Timer _free;
    /// <summary>Free memory shortly after the last window closes.</summary>
    public void FreeMemorySoon()
    {
        if (Headless) { FreeMemory(); return; }
        if (_free == null) { _free = new System.Windows.Forms.Timer { Interval = 1500 }; _free.Tick += (_, _) => { _free.Stop(); FreeMemory(); }; }
        _free.Stop(); _free.Start();
    }

    /// <summary>.NET compiles each method on first use, which made the first menu or page open stall.
    /// A couple of seconds after start, compile everything on a low-priority thread instead.</summary>
    static void WarmUp() => new Thread(() =>
    {
        Thread.Sleep(2000);
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly;
        foreach (var t in typeof(HadesApp).Assembly.GetTypes())
        {
            if (t.ContainsGenericParameters) continue;
            foreach (var m in t.GetMethods(all).Cast<System.Reflection.MethodBase>().Concat(t.GetConstructors(all)))
            {
                if (m.IsAbstract || m.ContainsGenericParameters) continue;
                try { System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(m.MethodHandle); } catch (Exception) { }
            }
        }
    }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "hades-warmup" }.Start();
    public void Post(Action a) => _ui.Post(_ => { try { a(); } catch (Exception e) { Log("ui error: " + e); } }, null);

    public void Log(string s)
    {
        try { lock (this) _log?.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {s}"); } catch (Exception) { }
    }

    static State InitialState()
    {
        try
        {
            var vendor = @"C:\Program Files (x86)\MeeTionGaming\HadesG3325\modules\setting";   // read only
            var ps = ProfileData.ImportVendor(vendor);
            if (ps.Count > 0) return new State { Profiles = ps, NormalId = ps[0].Id, ActiveId = ps[0].Id };
        }
        catch (Exception) { }
        return ProfileData.DefaultState();
    }

    void ResendAll()
    {
        Log("mouse ready; sending the active profile and macros");
        if (!Settings.FirstWriteOk) return;
        Core.ApplyActive(everything: true);
        Core.UploadAllMacros();
    }

    bool Probe()
    {
        Present = HidTransport.IsPresent();
        bool vendor = Services.VendorRunning();
        if (_vendorWas && !vendor && Present) ResendAll();           // the MeeTion app closed: put our settings back
        _vendorWas = vendor;
        return Present;
    }

    void AutoSwitched(string pid)
    {
        Log("auto-switch to " + pid);
        Core.SelectProfile(pid, manual: false);
    }

    // -- settings that need the app ---------------------------------------------------------
    public Result SetSetting(string key, bool value)
    {
        switch (key)
        {
            case "autostart":
                try { Autostart.Set(value, ExePath); } catch (Exception e) { return Result.Bad("Couldn't change the Windows start-up list: " + e.Message); }
                Settings.Autostart = value; break;
            case "dry_run": Settings.DryRun = value; Device.DryRun = Settings.EffectiveDryRun; break;
            case "first_write_ok": Settings.FirstWriteOk = value; break;
            case "animate_bg": Settings.AnimateBg = value; break;
            default: return Result.Bad($"unknown setting '{key}'");
        }
        try { Settings.Save(); } catch (IOException e) { return Result.Bad("Couldn't save the settings: " + e.Message); }
        if (key == "first_write_ok" && value) Core.ApplyActive();
        Fire();
        return Result.Good();
    }

    public Result SetHotkey(string combo)
    {
        combo = HotkeyParse.Normalise(combo);
        try { HotkeyParse.Parse(combo); } catch (ArgumentException e) { return Result.Bad(e.Message); }
        var hk = new HotkeyWindow(combo, () => Post(TogglePanel));
        if (!hk.Ok) { hk.Dispose(); return Result.Bad("Another program already uses that shortcut. Try a different one."); }
        _hotkey?.Dispose();
        _hotkey = hk;
        Settings.TrayHotkey = combo;
        try { Settings.Save(); } catch (IOException) { }
        Fire();
        return Result.Good(combo);
    }

    void StartHotkey(string combo)
    {
        try
        {
            var hk = new HotkeyWindow(combo, () => Post(TogglePanel));
            if (hk.Ok) _hotkey = hk; else { hk.Dispose(); Log("shortcut " + combo + " is taken"); }
        }
        catch (ArgumentException e) { Log("bad shortcut: " + e.Message); }
    }

    public Result SaveTiming(int effect, int speed, IEnumerable<double> gaps)
    {
        var (ok, err, secs) = Timing.Save(effect, speed, gaps);
        if (ok) Fire();
        return ok ? Result.Good(secs) : Result.Bad(err);
    }

    /// <summary>Ask the mouse which DPI level it is on (the windows call this every 0.7 s while visible).</summary>
    public void FollowDpi()
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            var r = Core.ReadCurrentDpi();
            if (r is { changed: true }) Post(() => DpiFollowed?.Invoke());
        });
    }
    int _dpiBusy;
    public void FollowDpiOnce()
    {
        if (Interlocked.Exchange(ref _dpiBusy, 1) == 1) return;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { var r = Core.ReadCurrentDpi(); if (r is { changed: true }) Post(() => DpiFollowed?.Invoke()); }
            catch (Exception) { }
            finally { _dpiBusy = 0; }
        });
    }

    // -- windows ---------------------------------------------------------------------------
    public TrayPanel Panel => _panel ??= new TrayPanel(this);
    public Dashboard Main => _main;

    public void TogglePanel()
    {
        _panel ??= new TrayPanel(this);
        _panel.Toggle();
    }

    public void OpenMain()
    {
        _panel?.HideAnimated();
        if (_main == null || _main.IsDisposed)
        {
            _main = new Dashboard(this);
            _main.FormClosed += (_, _) => { _main = null; FreeMemorySoon(); };
            _main.Show();
        }
        if (_main.WindowState == FormWindowState.Minimized) _main.WindowState = FormWindowState.Normal;
        _main.Activate();
    }

    public bool MainOpen => _main != null && !_main.IsDisposed;

    // -- tray menu --------------------------------------------------------------------------
    void BuildMenu()
    {
        if (_icon == null) return;
        var m = _icon.ContextMenuStrip;
        m.Items.Clear();
        m.Items.Add(new ToolStripMenuItem("Open Hades Control", null, (_, _) => OpenMain()) { Font = new Font(m.Font, FontStyle.Bold) });
        m.Items.Add(new ToolStripMenuItem($"Quick panel ({HotkeyParse.Label(Settings.TrayHotkey)})", null, (_, _) => TogglePanel()));
        var prof = new ToolStripMenuItem("Profile");
        lock (Core.Lock)
            foreach (var p in Core.St.Profiles)
            {
                var pid = p.Id;
                prof.DropDownItems.Add(new ToolStripMenuItem(p.Name, null, (_, _) => Core.SelectProfile(pid)) { Checked = Core.St.ActiveId == pid });
            }
        if (prof.DropDown is ToolStripDropDownMenu dm) { dm.ShowImageMargin = false; dm.ShowCheckMargin = true; }
        prof.DropDown.Renderer = m.Renderer;
        m.Items.Add(prof);
        m.Items.Add(new ToolStripMenuItem("Pause automatic profiles", null, (_, _) => Core.SetPaused(!Core.Paused)) { Checked = Core.Paused });
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(new ToolStripMenuItem("Quit", null, (_, _) => Quit()));
    }

    public void Quit()
    {
        Log("quit");
        if (!Headless) { _presence.Stop(); Watcher.Stop(); }
        _hotkey?.Dispose();
        if (_icon != null) { _icon.Visible = false; _icon.Dispose(); }
        _main?.Close();
        _panel?.Close();
        Device.WaitIdle(2);
        ExitThread();
    }
}

/// <summary>Dark tray menu, like the rest of the app.</summary>
sealed class DarkMenu : ToolStripProfessionalRenderer
{
    public DarkMenu() : base(new Colors()) { RoundedEdges = false; }
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { e.TextColor = e.Item.Enabled ? Th.Text : Th.Muted; base.OnRenderItemText(e); }
    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = Th.Muted; base.OnRenderArrow(e); }
    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var r = e.ImageRectangle; r.Inflate(-1, -1);
        Glyph.Tick(g, r, Th.Accent);
    }
    sealed class Colors : ProfessionalColorTable
    {
        static readonly Color Bg = Color.FromArgb(24, 25, 28), Hi = Color.FromArgb(52, 36, 32), Line = Color.FromArgb(48, 50, 56);
        public override Color ToolStripDropDownBackground => Bg;
        public override Color ImageMarginGradientBegin => Bg;
        public override Color ImageMarginGradientMiddle => Bg;
        public override Color ImageMarginGradientEnd => Bg;
        public override Color MenuBorder => Line;
        public override Color MenuItemBorder => Hi;
        public override Color MenuItemSelected => Hi;
        public override Color MenuItemSelectedGradientBegin => Hi;
        public override Color MenuItemSelectedGradientEnd => Hi;
        public override Color SeparatorDark => Line;
        public override Color SeparatorLight => Bg;
        public override Color CheckBackground => Bg;
        public override Color CheckSelectedBackground => Hi;
        public override Color CheckPressedBackground => Hi;
    }
}
