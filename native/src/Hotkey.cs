// System-wide shortcut (default Ctrl+Alt+H) for the tray panel, autostart, and the one-copy lock.
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace Hades;

public static class HotkeyParse
{
    static readonly (string name, int flag)[] Mods = { ("ctrl", 0x2), ("alt", 0x1), ("shift", 0x4), ("win", 0x8) };

    /// <summary>"ctrl+alt+h" -> (modifier flags, virtual-key code). Same rules as hotkey.py.</summary>
    public static (int mods, int vk) Parse(string combo)
    {
        var parts = (combo ?? "").Split('+').Select(p => p.Trim().ToLowerInvariant()).Where(p => p != "").ToList();
        if (parts.Count == 0 || Mods.Any(m => m.name == parts[parts.Count - 1])) throw new ArgumentException("a shortcut needs a key, e.g. ctrl+alt+h");
        int mods = 0;
        foreach (var p in parts.Take(parts.Count - 1))
        {
            var m = Mods.FirstOrDefault(x => x.name == p);
            if (m.name == null) throw new ArgumentException($"unknown modifier '{p}'");
            mods |= m.flag;
        }
        var key = parts[parts.Count - 1];
        int vk;
        if (key.Length == 1 && char.IsLetterOrDigit(key[0]) && key[0] < 128) vk = char.ToUpperInvariant(key[0]);
        else if (key.StartsWith("f") && int.TryParse(key.Substring(1), out int f) && f >= 1 && f <= 12) vk = 0x6F + f;
        else throw new ArgumentException($"unsupported key '{key}'");
        if (mods == 0) throw new ArgumentException("a shortcut needs at least one of ctrl, alt, shift or win");
        return (mods, vk);
    }

    public static string Label(string combo) =>
        string.Join("+", combo.Split('+').Select(p => p.Trim()).Select(p => p.Length > 1 ? char.ToUpperInvariant(p[0]) + p.Substring(1) : p.ToUpperInvariant()));

    public static string Normalise(string combo) =>
        string.Join("+", (combo ?? "").Split('+').Select(p => p.Trim().ToLowerInvariant()).Where(p => p != ""));
}

public static class Autostart
{
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ValueName = "HadesControl";

    public static string Command(string exe) => $"\"{exe}\" --tray";

    /// <summary>The command Windows runs at sign-in, or null.</summary>
    public static string Current()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(ValueName) as string;
    }

    /// <summary>Only called from the Settings switch (the owner's click).</summary>
    public static void Set(bool enabled, string exe)
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) k.SetValue(ValueName, Command(exe));
        else if (k.GetValue(ValueName) != null) k.DeleteValue(ValueName);
    }

    /// <summary>On only if Windows starts this copy (the Python app may still own the entry).</summary>
    public static bool PointsAt(string exe) => (Current() ?? "").IndexOf(exe, StringComparison.OrdinalIgnoreCase) >= 0;
}

public static class OneCopy
{
    /// <summary>Same lock name as the Python app, so the two never run at the same time.</summary>
    public const string MutexName = @"Local\HadesControlSingleInstance";
    static Mutex _m;

    public static bool Claim()
    {
        _m = new Mutex(false, MutexName, out bool created);
        return created;
    }
}
