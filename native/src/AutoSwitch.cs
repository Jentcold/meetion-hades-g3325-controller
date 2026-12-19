// Per-game automatic profiles: a pure decision engine plus a foreground-window poller. Port of autoswitch.py.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Hades;

public sealed record SwitchState(string CurrentId, string ManualId = null, string GameExe = null, double? AwaySince = null, bool Paused = false);

public static class AutoSwitch
{
    public const double LeaveDelayS = 2.0;

    public static SwitchState Manual(SwitchState st, string pid) => st with { CurrentId = pid, ManualId = pid };

    /// <summary>rules: lower-case rule key -> profile id. Returns the new state and the profile to apply (or null).</summary>
    public static (SwitchState, string) Decide(SwitchState st, string fg, double now, IReadOnlyDictionary<string, string> rules, string normalId)
    {
        if (st.Paused) return (st, null);
        fg = fg?.ToLowerInvariant();
        var r = rules.ToDictionary(k => k.Key.ToLowerInvariant(), v => v.Value);
        string target;
        if (fg != null && r.ContainsKey(fg))
        {
            if (fg != st.GameExe) { st = st with { GameExe = fg, ManualId = null, AwaySince = null }; target = r[fg]; }
            else { st = st with { AwaySince = null }; target = st.ManualId ?? r[fg]; }
        }
        else if (st.GameExe == null) target = st.CurrentId;
        else if (st.AwaySince == null) { st = st with { AwaySince = now }; target = st.CurrentId; }
        else if (now - st.AwaySince.Value >= LeaveDelayS) { st = st with { GameExe = null, ManualId = null, AwaySince = null }; target = normalId; }
        else target = st.CurrentId;
        if (target != st.CurrentId) return (st with { CurrentId = target }, target);
        return (st, null);
    }

    /// <summary>A rule is "game.exe", or "browser.exe|words" to match only windows of that program whose title
    /// contains the words (a browser tab or an installed web app). Title rules win over a plain rule.</summary>
    public static string MatchRule(IEnumerable<string> ruleKeys, string exe, string title = "")
    {
        if (string.IsNullOrEmpty(exe)) return null;
        exe = exe.ToLowerInvariant(); title = (title ?? "").ToLowerInvariant();
        var keys = ruleKeys.Select(k => k.ToLowerInvariant()).ToList();
        foreach (var k in keys)
        {
            int bar = k.IndexOf('|');
            if (bar < 0) continue;
            var words = k.Substring(bar + 1).Trim();
            if (k.Substring(0, bar) == exe && words != "" && title.Contains(words)) return k;
        }
        return keys.Contains(exe) ? exe : null;
    }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();

    /// <summary>(exe name, window title) of the foreground window; exe is null if it can't be read.</summary>
    public static (string exe, string title) ForegroundWindow()
    {
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero) return (null, "");
        Services.GetWindowThreadProcessId(h, out uint pid);
        var path = Services.ExePath(pid);
        return (path == "" ? null : Path.GetFileName(path).ToLowerInvariant(), Services.WindowTitle(h));
    }

    static readonly uint OwnPid = (uint)Process.GetCurrentProcess().Id;

    /// <summary>True when one of Hades Control's own windows (tray panel, dashboard) is in front.</summary>
    public static bool ForegroundIsOwn()
    {
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero) return false;
        Services.GetWindowThreadProcessId(h, out uint pid);
        return pid == OwnPid;
    }
}

/// <summary>Polls the foreground window and calls onSwitch(profileId) when Decide says so.</summary>
public sealed class Watcher
{
    public SwitchState State;
    readonly Func<(Dictionary<string, string> rules, string normal)> _getRules;
    readonly Action<string> _onSwitch;
    readonly Func<(string exe, string title)> _probe;
    readonly Func<bool> _isOwn;
    readonly double _interval;
    readonly object _lock = new();
    readonly ManualResetEvent _stop = new(false);
    readonly Stopwatch _clock = Stopwatch.StartNew();

    public Watcher(Func<(Dictionary<string, string>, string)> getRules, Action<string> onSwitch, string initial, double interval = 0.5,
                   Func<(string, string)> probe = null, Func<bool> isOwn = null)
    {
        State = new SwitchState(initial);
        _getRules = getRules; _onSwitch = onSwitch; _interval = interval;
        _probe = probe ?? AutoSwitch.ForegroundWindow;
        _isOwn = isOwn ?? AutoSwitch.ForegroundIsOwn;
    }

    public void SetManual(string pid) { lock (_lock) State = AutoSwitch.Manual(State, pid); }
    public void SetPaused(bool paused) { lock (_lock) State = State with { Paused = paused }; }

    public void Tick(double? now = null)
    {
        if (_isOwn())                      // our own panel over a game: still "in" the game
        {
            lock (_lock) State = State with { AwaySince = null };
            return;
        }
        var (rules, normal) = _getRules();
        var (exe, title) = _probe();
        var key = AutoSwitch.MatchRule(rules.Keys, exe, title);
        string apply;
        lock (_lock)
        {
            var (st, a) = AutoSwitch.Decide(State, key, now ?? _clock.Elapsed.TotalSeconds, rules, normal);
            State = st; apply = a;
        }
        if (apply != null) _onSwitch(apply);
    }

    public void Start() => new Thread(() =>
    {
        while (!_stop.WaitOne(TimeSpan.FromSeconds(_interval)))
            try { Tick(); } catch (Exception) { }
    }) { IsBackground = true, Name = "hades-autoswitch" }.Start();

    public void Stop() => _stop.Set();
}
