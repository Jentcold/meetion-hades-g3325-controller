using System;
using System.Collections.Generic;
using System.Linq;

namespace Hades.Tests;

public static class SwitchTests
{
    static readonly Dictionary<string, string> Rules = new() { ["valorant.exe"] = "fps", ["league of legends.exe"] = "moba" };

    static (SwitchState, List<string>) Run(IEnumerable<(string fg, double t)> seq, SwitchState st = null)
    {
        st ??= new SwitchState("normal");
        var applied = new List<string>();
        foreach (var (fg, t) in seq) { string a; (st, a) = AutoSwitch.Decide(st, fg, t, Rules, "normal"); applied.Add(a); }
        return (st, applied);
    }

    static string S(List<string> a) => string.Join(",", a.Select(x => x ?? "-"));

    public static void TestEnterGame() { var (st, a) = Run(new[] { ("explorer.exe", 0.0), ("VALORANT.exe", 1.0) }); T.Eq("-,fps", S(a), "enter"); T.Eq("fps", st.CurrentId, "current"); }
    public static void TestAltTabUnder2s() => T.Eq("fps,-,-,-", S(Run(new[] { ("valorant.exe", 0.0), ("discord.exe", 10.0), ("discord.exe", 11.5), ("valorant.exe", 11.9) }).Item2), "alt-tab");
    public static void TestLeaveAfter2s() => T.Eq("fps,-,-,normal", S(Run(new[] { ("valorant.exe", 0.0), ("discord.exe", 10.0), ("discord.exe", 11.0), ("discord.exe", 12.0) }).Item2), "leave");
    public static void TestBetweenGames() => T.Eq("fps,moba", S(Run(new[] { ("valorant.exe", 0.0), ("league of legends.exe", 5.0) }).Item2), "games");
    public static void TestUnknown()
    {
        T.Eq("-,-", S(Run(new[] { ((string)null, 0.0), (null, 10.0) }).Item2), "unknown");
        T.Eq("fps,-,normal", S(Run(new[] { ("valorant.exe", 0.0), (null, 1.0), (null, 3.1) }).Item2), "unknown leaves");
    }
    public static void TestManualHoldsOutsideGames() => T.Eq("-,-", S(Run(new[] { ("explorer.exe", 0.0), ("explorer.exe", 100.0) }, AutoSwitch.Manual(new SwitchState("normal"), "mmo")).Item2), "manual");
    public static void TestManualInGameUntilLeave()
    {
        var (st, _) = Run(new[] { ("valorant.exe", 0.0) });
        T.Eq("-,-,normal", S(Run(new[] { ("valorant.exe", 1.0), ("explorer.exe", 2.0), ("explorer.exe", 4.5) }, AutoSwitch.Manual(st, "mmo")).Item2), "manual in game");
    }
    public static void TestPaused() => T.Eq("-", S(Run(new[] { ("valorant.exe", 0.0) }, new SwitchState("normal", Paused: true)).Item2), "paused");
    public static void TestBrowserTabRules()
    {
        var keys = new[] { "brave.exe|old school runescape", "leagueclientux.exe" };
        T.Eq("brave.exe|old school runescape", AutoSwitch.MatchRule(keys, "brave.exe", "Old School RuneScape - Play Now - Brave"), "tab matches");
        T.Eq(null, AutoSwitch.MatchRule(keys, "brave.exe", "YouTube - Brave"), "other tabs don't");
        T.Eq("leagueclientux.exe", AutoSwitch.MatchRule(keys, "leagueclientux.exe", "League"), "plain rule");
        T.Eq("brave.exe", AutoSwitch.MatchRule(new[] { "brave.exe" }, "BRAVE.EXE", "x"), "whole browser");
    }
    public static void TestOwnWindowKeepsGameProfile()
    {
        var fg = ("game.exe", ""); bool own = false; var sw = new List<string>();
        var w = new Watcher(() => (new Dictionary<string, string> { ["game.exe"] = "g" }, "normal"), sw.Add, "normal", probe: () => fg, isOwn: () => own);
        w.Tick(0);
        fg = ("explorer.exe", ""); w.Tick(0.5);
        own = true; foreach (var t in new[] { 1.0, 3.0, 6.0, 10.0 }) w.Tick(t);
        own = false; fg = ("game.exe", ""); w.Tick(11);
        T.Eq("g", string.Join(",", sw), "only the first switch"); T.Eq("g", w.State.CurrentId, "still in game");
    }
    public static void TestHotkeyParse()
    {
        T.Eq((3, 'H'), HotkeyParse.Parse("ctrl+alt+h"), "ctrl+alt+h");
        T.Eq((4, 0x70), HotkeyParse.Parse("Shift + F1"), "shift+f1");
        T.Throws<ArgumentException>(() => HotkeyParse.Parse("ctrl"), "no key");
        T.Throws<ArgumentException>(() => HotkeyParse.Parse("h"), "no modifier");
        T.Throws<ArgumentException>(() => HotkeyParse.Parse("ctrl+space"), "unsupported key");
        T.Eq("Ctrl+Alt+H", HotkeyParse.Label("ctrl+alt+h"), "label");
    }
    public static void TestClassify()
    {
        T.Eq("game", Services.ClassifyProgram(@"D:\SteamLibrary\steamapps\common\Elden Ring\eldenring.exe"), "steam game");
        T.Eq("app", Services.ClassifyProgram(@"C:\Riot Games\Riot Client\RiotClientServices.exe"), "launcher");
        T.Eq("system", Services.ClassifyProgram(@"C:\Windows\explorer.exe"), "windows");
        T.Eq("app", Services.ClassifyProgram(@"C:\Program Files\BraveSoftware\brave.exe"), "app");
    }
    public static void TestPresence()
    {
        bool present = false; double wall = 0; int arrived = 0;
        var m = new PresenceMonitor(() => present, () => arrived++, 2, () => wall);
        m.Tick(); present = true; wall = 2; m.Tick(); wall = 4; m.Tick();
        T.Eq(1, arrived, "arrival once");
        wall = 100; m.Tick(); T.Eq(2, arrived, "resume after sleep re-sends");
        m.Rearm(); wall = 102; m.Tick(); T.Eq(3, arrived, "rearm re-sends");
    }
}
