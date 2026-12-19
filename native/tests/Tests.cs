// A tiny test runner (no NuGet needed). Run: native/build.ps1 -Test
// Byte tests compare against native/fixtures/packets.json, written by the (now removed) Python version's own code.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Hades.Tests;

public static class T
{
    public static int Passed, Failed;
    public static readonly List<string> Failures = new();

    public static void Eq<TV>(TV expected, TV actual, string what)
    {
        if (EqualityComparer<TV>.Default.Equals(expected, actual)) { Passed++; return; }
        Failed++;
        Failures.Add($"{what}\n    expected: {expected}\n    actual:   {actual}");
    }

    public static void True(bool cond, string what) => Eq(true, cond, what);

    public static void Throws<TE>(Action a, string what) where TE : Exception
    {
        try { a(); Failed++; Failures.Add($"{what}: no {typeof(TE).Name} thrown"); }
        catch (TE) { Passed++; }
        catch (Exception e) { Failed++; Failures.Add($"{what}: threw {e.GetType().Name} instead of {typeof(TE).Name}"); }
    }

    public static string Pk(IEnumerable<Packet> ps) => string.Join(" | ", ps.Select(p => p.Kind + ":" + p.Hex));
    public static string Pk(object[] ps) => string.Join(" | ", ps.Select(x => { var a = Json.Arr(x); return Json.Str(a[0]) + ":" + Json.Str(a[1]); }));
}

public static class Runner
{
    public static string Root;

    public static int Main(string[] args)
    {
        Root = args.Length > 0 ? args[0] : Directory.GetCurrentDirectory();
        var tests = typeof(Runner).Assembly.GetTypes()
            .Where(t => t.Namespace == "Hades.Tests" && t.IsClass)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Where(m => m.Name.StartsWith("Test") && m.GetParameters().Length == 0)
            .OrderBy(m => m.DeclaringType.Name).ThenBy(m => m.Name).ToList();
        foreach (var m in tests)
        {
            int before = T.Failed;
            try { m.Invoke(null, null); }
            catch (TargetInvocationException e) { T.Failed++; T.Failures.Add($"{m.Name} crashed: {e.InnerException}"); }
            if (T.Failed > before) Console.WriteLine($"FAIL {m.DeclaringType.Name}.{m.Name}");
        }
        foreach (var f in T.Failures.Take(40)) Console.WriteLine("  - " + f);
        Console.WriteLine($"{tests.Count} tests, {T.Passed} checks passed, {T.Failed} failed");
        return T.Failed == 0 ? 0 : 1;
    }
}

public static class ByteTests
{
    static Dictionary<string, object> _fx;
    static Dictionary<string, object> Fx => _fx ??= Json.Obj(Json.Parse(File.ReadAllText(Path.Combine(Runner.Root, "native", "fixtures", "packets.json"))));
    static object[] A(string k) => Json.Arr(Fx[k]);

    public static void TestScramble()
    {
        foreach (var c in A("scramble"))
        {
            var a = Json.Arr(c);
            var plain = Protocol.FromHex(Json.Str(a[0]));
            T.Eq(Json.Str(a[1]), Protocol.Hex(Protocol.Scramble(plain)), "scramble " + Json.Str(a[0]));
            T.Eq(Json.Str(a[0]), Protocol.Hex(Protocol.Descramble(Protocol.Scramble(plain))), "descramble round trip");
        }
    }

    public static void TestBuildAndRate()
    {
        foreach (var c in A("build"))
        {
            var a = Json.Arr(c);
            var nums = Json.Arr(a[0]).Select(Json.Int).ToArray();
            T.Eq(Json.Str(a[1]), Protocol.Hex(Protocol.Build(nums[0], nums.Skip(1).ToArray())), "build");
        }
        foreach (var kv in Json.Obj(Fx["rate"]))
            T.Eq(Json.Str(kv.Value), Protocol.Hex(Protocol.ReportRateCmd(int.Parse(kv.Key))), "rate " + kv.Key);
        T.Throws<ArgumentException>(() => Protocol.ReportRateCmd(333), "bad rate");
    }

    public static void TestDpi()
    {
        foreach (var c in A("dpi"))
        {
            var a = Json.Arr(c);
            var lv = Json.Arr(a[0]).Select(Json.Int).ToList();
            T.Eq(T.Pk(Json.Arr(a[2])), T.Pk(Protocol.DpiCmds(lv, Json.Int(a[1]))), "dpi " + string.Join(",", lv));
        }
        foreach (var kv in Json.Obj(Fx["dpi_byte"])) T.Eq(Json.Int(kv.Value), Protocol.DpiByte(int.Parse(kv.Key)), "dpi byte " + kv.Key);
        foreach (var kv in Json.Obj(Fx["current_dpi"]))
            T.Eq(T.Pk(Json.Arr(kv.Value)), T.Pk(new[] { Protocol.CurrentDpiCmd(int.Parse(kv.Key)) }), "current dpi " + kv.Key);
        foreach (var c in A("parse_current_dpi"))
        {
            var a = Json.Arr(c);
            int? want = a[2] == null ? null : Json.Int(a[2]);
            T.Eq(want, Protocol.ParseCurrentDpi(Protocol.FromHex(Json.Str(a[0])), Json.Int(a[1])), "parse 8B " + Json.Str(a[0]));
        }
        T.Throws<ArgumentException>(() => Protocol.DpiByte(5100), "5100 is not a valid DPI");
    }

    public static void TestColorsAndEffects()
    {
        foreach (var c in A("colors"))
        {
            var a = Json.Arr(c);
            var cols = Json.Arr(a[0]).Select(x => Json.Arr(x).Select(Json.Int).ToArray()).ToList();
            T.Eq(T.Pk(Json.Arr(a[1])), T.Pk(Protocol.ColorsCmds(cols)), "colours");
        }
        var table = A("effects_table").Select(Json.Obj).ToList();
        T.Eq(table.Count, Effects.Default.Count, "effect count");
        for (int i = 0; i < table.Count; i++)
        {
            var e = Effects.Default[i];
            T.Eq(Json.Str(table[i]["name"]), e.Name, "effect name " + i);
            T.Eq(Json.Int(table[i]["effect"]), e.Wire, "effect wire " + e.Name);
            T.Eq(Json.Bool(table[i]["uses_colors"]), e.UsesColors, "uses colours " + e.Name);
            T.Eq(string.Join(",", Json.Arr(table[i]["speed_values"]).Select(Json.Int)), string.Join(",", e.SpeedValues), "speeds " + e.Name);
        }
        foreach (var c in A("effect"))
        {
            var a = Json.Arr(c);
            T.Eq(T.Pk(Json.Arr(a[3])), T.Pk(new[] { Effects.EffectPacket(Effects.Default, Json.Int(a[0]), Json.Int(a[1]), Json.Int(a[2])) }),
                 $"effect m{a[0]} s{a[1]} b{a[2]}");
        }
    }

    public static void TestMacros()
    {
        foreach (var c in A("macro"))
        {
            var a = Json.Arr(c);
            var steps = Json.Arr(a[0]).Select(s => { var x = Json.Arr(s); return (Json.Int(x[0]), Json.Int(x[1])); }).ToList();
            string got;
            try { got = Protocol.Hex(Protocol.EncodeMacro(steps, Json.Int(a[1]))); }
            catch (MacroTooLong) { got = "too_long"; }
            T.Eq(Json.Str(a[2]), got, $"macro of {steps.Count} steps x{a[1]}");
        }
        foreach (var c in A("macro_upload"))
        {
            var a = Json.Arr(c);
            var m = new Macro { Slot = Json.Int(a[0]), Repeat = Json.Int(a[2]),
                Steps = Json.Arr(a[1]).Select(s => { var x = Json.Arr(s); return (Json.Int(x[0]), Json.Int(x[1])); }).ToList() };
            T.Eq(T.Pk(Json.Arr(a[3])), T.Pk(m.UploadPackets()), "macro upload");
        }
    }

    public static void TestBindings()
    {
        foreach (var c in A("matrix"))
        {
            var a = Json.Arr(c);
            var b = Json.Obj(a[0]).ToDictionary(kv => int.Parse(kv.Key), kv => ProfileData.BindingFrom(Json.Obj(kv.Value)));
            T.Eq(T.Pk(Json.Arr(a[1])), T.Pk(Bindings.MatrixCmds(b)), "matrix with " + b.Count + " bindings");
        }
        foreach (var c in A("from_wire"))
        {
            var a = Json.Arr(c);
            T.Eq(ProfileData.BindingFrom(Json.Obj(a[1])), Bindings.FromWire(Protocol.FromHex(Json.Str(a[0]))), "from wire " + Json.Str(a[0]));
        }
        foreach (var c in A("ini_entry"))
        {
            var a = Json.Arr(c);
            T.Eq(Json.Str(a[1]), Protocol.Hex(ProfileData.IniEntryToWire(Json.Arr(a[0]).Select(Json.Int).ToList())), "ini entry");
        }
    }

    public static void TestWholeProfiles()
    {
        foreach (var c in A("profile_packets"))
        {
            var a = Json.Arr(c);
            var p = ProfileData.ProfileFrom(Json.Obj(a[0]));
            T.Eq(T.Pk(Json.Arr(a[1])), T.Pk(ProfileData.ProfilePackets(p, Effects.Default)), "profile " + p.Name);
        }
    }

    public static void TestVendorImport()
    {
        var got = ProfileData.ImportVendor(Path.Combine(Runner.Root, "native", "tests", "fixtures", "vendor"));
        var want = A("vendor_import").Select(Json.Obj).ToList();
        T.Eq(want.Count, got.Count, "vendor profile count");
        var packets = A("vendor_packets");
        for (int i = 0; i < Math.Min(want.Count, got.Count); i++)
        {
            T.Eq(Json.Write(ProfileData.ProfileJson(ProfileData.ProfileFrom(want[i]))), Json.Write(ProfileData.ProfileJson(got[i])), "vendor profile " + got[i].Name);
            T.Eq(T.Pk(Json.Arr(packets[i])), T.Pk(ProfileData.ProfilePackets(got[i], Effects.Default)), "vendor packets " + got[i].Name);
        }
    }
}
