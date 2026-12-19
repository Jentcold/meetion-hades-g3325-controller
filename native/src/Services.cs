// Background services: re-send on plug-in / resume, the vendor-app guard, and the game picker's list
// of open programs. Port of services.py.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Hades;

public class VendorRunning : NotAllowed { public VendorRunning() : base("Close the MeeTion app first") { } }

public sealed class PresenceMonitor
{
    public const double ResumeJumpS = 30;
    readonly Func<bool> _isPresent;
    readonly Action _onArrive;
    readonly Func<double> _wall;
    public readonly double Interval;
    bool _was;
    double? _lastWall;
    readonly ManualResetEvent _stop = new(false);

    public PresenceMonitor(Func<bool> isPresent, Action onArrive, double interval = 2, Func<double> wall = null)
    {
        _isPresent = isPresent; _onArrive = onArrive; Interval = interval;
        _wall = wall ?? (() => (DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds);
    }

    public void Tick()
    {
        double now = _wall();
        bool jumped = _lastWall.HasValue && now - _lastWall.Value > Interval + ResumeJumpS;
        _lastWall = now;
        bool present = _isPresent();
        if (present && (!_was || jumped)) _onArrive();
        _was = present;
    }

    /// <summary>Treat the next sighting as an arrival (a write failed while the mouse stayed plugged in).</summary>
    public void Rearm() => _was = false;

    public void Start() => new Thread(() =>
    {
        do { try { Tick(); } catch (Exception) { } } while (!_stop.WaitOne(TimeSpan.FromSeconds(Interval)));
    }) { IsBackground = true, Name = "hades-presence" }.Start();

    public void Stop() => _stop.Set();
}

public static class Services
{
    public const string VendorProcess = "MeeTion Hades Gaming Mouse";   // exe name without .exe

    public static bool VendorRunning()
    {
        try
        {
            var ps = Process.GetProcessesByName(VendorProcess);
            foreach (var p in ps) p.Dispose();
            return ps.Length > 0;
        }
        catch (Exception) { return false; }
    }

    /// <summary>Throws while the vendor app runs; asks Windows at most every cacheS seconds.</summary>
    public static Action VendorGuard(Func<bool> check = null, double cacheS = 2)
    {
        check ??= VendorRunning;
        var sw = Stopwatch.StartNew();
        double last = -1; bool running = false;
        return () =>
        {
            double now = sw.Elapsed.TotalSeconds;
            if (cacheS <= 0 || last < 0 || now - last > cacheS) { last = now; running = check(); }
            if (running) throw new VendorRunning();
        };
    }

    /// <summary>Only called when the user clicks "Close MeeTion app".</summary>
    public static bool CloseVendor()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("taskkill", $"/IM \"{VendorProcess}.exe\"")
                { CreateNoWindow = true, UseShellExecute = false });
            p.WaitForExit(5000);
            return p.ExitCode == 0;
        }
        catch (Exception) { return false; }
    }

    // -- the game picker -------------------------------------------------------------------------
    static readonly string[] GameDirs = { "\\steamapps\\common\\", "\\epic games\\", "\\riot games\\", "\\gog galaxy\\games\\", "\\gog games\\",
        "\\ubisoft game launcher\\games\\", "\\ea games\\", "\\xboxgames\\", "\\battle.net\\games\\", "\\games\\" };
    static readonly string[] LauncherParts = { "\\epic games\\launcher\\", "\\riot games\\riot client\\", "\\epic games\\epic online services\\" };
    public static readonly HashSet<string> Browsers = new() { "brave.exe", "chrome.exe", "msedge.exe", "firefox.exe", "opera.exe", "opera_gx.exe", "vivaldi.exe" };

    /// <summary>"game", "system" (part of Windows) or "app", from where the exe lives.</summary>
    public static string ClassifyProgram(string path)
    {
        var p = path.ToLowerInvariant();
        if (p.StartsWith("c:\\windows\\") || p.StartsWith("\\\\?\\c:\\windows\\") || p.Contains("\\windowsapps\\microsoft.")) return "system";
        if (LauncherParts.Any(p.Contains)) return "app";
        return GameDirs.Any(p.Contains) ? "game" : "app";
    }

    public sealed record OpenProgram(string Exe, string Title, string Kind, string Path);

    delegate bool EnumProc(IntPtr hwnd, IntPtr lp);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr lp);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int GetWindowTextLengthW(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr h, int flags, StringBuilder sb, ref int n);

    public static string ExePath(uint pid)
    {
        var h = OpenProcess(0x1000, false, pid);          // PROCESS_QUERY_LIMITED_INFORMATION
        if (h == IntPtr.Zero) return "";
        try
        {
            var sb = new StringBuilder(1024); int n = 1024;
            return QueryFullProcessImageNameW(h, 0, sb, ref n) ? sb.ToString() : "";
        }
        finally { CloseHandle(h); }
    }

    public static string WindowTitle(IntPtr h)
    {
        int n = GetWindowTextLengthW(h);
        if (n <= 0) return "";
        var sb = new StringBuilder(n + 1);
        GetWindowTextW(h, sb, n + 1);
        return sb.ToString();
    }

    /// <summary>Programs with a visible window right now, one entry per exe (every browser window on its own).</summary>
    public static List<OpenProgram> WindowedPrograms()
    {
        var found = new Dictionary<string, OpenProgram>();
        uint own = (uint)Process.GetCurrentProcess().Id;
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || GetWindow(hwnd, 4) != IntPtr.Zero) return true;     // hidden or owned
            if ((GetWindowLongW(hwnd, -20) & 0x80) != 0) return true;                          // WS_EX_TOOLWINDOW
            var title = WindowTitle(hwnd);
            if (title == "") return true;
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == own) return true;
            var path = ExePath(pid);
            if (path == "") return true;
            var exe = System.IO.Path.GetFileName(path).ToLowerInvariant();
            if (Browsers.Contains(exe))
            {
                var key = exe + "|" + title;
                if (!found.ContainsKey(key)) found[key] = new OpenProgram(exe, title, "browser", path);
            }
            else if (!found.ContainsKey(exe)) found[exe] = new OpenProgram(exe, title, ClassifyProgram(path), path);
            return true;
        }, IntPtr.Zero);
        return found.Values.Where(p => p.Kind != "system")
            .OrderBy(p => p.Kind != "game").ThenBy(p => p.Title.ToLowerInvariant()).ToList();
    }
}
