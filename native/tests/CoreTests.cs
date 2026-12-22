using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Hades.Tests;

sealed class FakeTransport : ITransport
{
    public readonly List<string> Sent = new();
    public byte[] Reply = new byte[8];
    public bool Fail;
    public void SendFeature(byte[] b8) { if (Fail) throw new DeviceGone("unplugged"); Sent.Add("feature:" + Protocol.Hex(b8)); }
    public void WriteOutput(byte[] b32) { if (Fail) throw new DeviceGone("unplugged"); Sent.Add("output:" + Protocol.Hex(b32)); }
    public byte[] GetFeature() => Protocol.Scramble(Reply);
    public void Dispose() { }
}

static class Tmp
{
    public static string Dir()
    {
        var d = Path.Combine(Path.GetTempPath(), "hades-native-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }
}

public static class DeviceTests
{
    static MouseDevice Dev(FakeTransport t, List<string> log = null) =>
        new(() => t, 0.13, false, s => log?.Add(s), _ => { }, startWorker: false);

    public static void TestLatestRequestWinsAndMovesToTheBack()
    {
        var t = new FakeTransport();
        var d = Dev(t);
        d.Submit("rate", new List<Packet> { new(true, Protocol.ReportRateCmd(125)) });
        d.Submit("dpi-current", new List<Packet> { Protocol.CurrentDpiCmd(2) });
        d.Submit("rate", new List<Packet> { new(true, Protocol.ReportRateCmd(1000)) });
        T.Eq("dpi-current,rate", string.Join(",", d.PendingKeys()), "newer rate request goes to the back");
        while (d.RunOne()) { }
        T.Eq(2, t.Sent.Count, "two packets sent");
        T.Eq("feature:" + Protocol.Hex(Protocol.ReportRateCmd(1000)), t.Sent[1], "the latest rate wins");
    }

    static Profile Prof(Action<Profile> change = null) { var p = new Store(Path.Combine(Tmp.Dir(), "p.json")).Load().Profiles[0].Clone(); change?.Invoke(p); return p; }
    static List<Packet> All(Profile p) => ProfileData.ProfilePackets(p, Effects.Default);
    static string Hexes(IEnumerable<Packet> ps) => string.Join("|", ps.Select(p => p.Kind + ":" + p.Hex));
    static void Switch(MouseDevice d, FakeTransport t, Profile p) { t.Sent.Clear(); d.Submit("profile", All(p)); while (d.RunOne()) { } }

    public static void TestSwitchSendsOnlyWhatDiffers()
    {
        var t = new FakeTransport(); var d = Dev(t);
        var a = Prof(); var light = Prof(p => p.Lighting.Colors[0] = new[] { 9, 8, 7 });
        var level = Hexes(new[] { Protocol.CurrentDpiCmd(a.DpiCurrent) });
        Switch(d, t, a);
        T.Eq(Hexes(All(a)), string.Join("|", t.Sent), "the first profile goes whole");
        Switch(d, t, light);
        T.Eq(level + "|" + Hexes(ProfileData.LightingPackets(light.Lighting, Effects.Default)), string.Join("|", t.Sent), "only the lighting (and the DPI level) is sent");
        Switch(d, t, light);
        T.Eq(level, string.Join("|", t.Sent), "same settings: only the DPI level");
        // a single setting changed by hand counts too
        d.Submit("rate", new List<Packet> { new(true, Protocol.ReportRateCmd(125)) }); while (d.RunOne()) { }
        Switch(d, t, light);
        T.Eq("feature:" + Protocol.Hex(Protocol.ReportRateCmd(light.PollingHz)) + "|" + level, string.Join("|", t.Sent), "the hand-changed rate is put back");
    }

    public static void TestWholeProfileAfterTroubleOrOnRequest()
    {
        var t = new FakeTransport(); var d = Dev(t); var a = Prof();
        Switch(d, t, a);
        d.ForgetSent();
        Switch(d, t, a);
        T.Eq(Hexes(All(a)), string.Join("|", t.Sent), "everything again after ForgetSent");
        t.Fail = true; Switch(d, t, a); t.Fail = false;
        Switch(d, t, a);
        T.Eq(Hexes(All(a)), string.Join("|", t.Sent), "everything again after a failed write");
        d.DryRun = true; Switch(d, t, Prof(p => p.PollingHz = 125)); d.DryRun = false;
        Switch(d, t, a);
        T.Eq(Hexes(All(a)), string.Join("|", t.Sent), "test mode does not count as sent");
    }

    public static void TestSwitchWaitsForTheButtonToBeReleased()
    {
        var t = new FakeTransport(); int polls = 0, sentWhileHeld = 0;
        var d = Dev(t);
        d.ButtonHeld = () => { sentWhileHeld += t.Sent.Count; return ++polls < 10; };
        d.Submit("profile", All(Prof())); d.RunOne();
        T.True(polls >= 10, "waited for the release");
        T.Eq(All(Prof()).Count, t.Sent.Count, "then sent everything");
        t.Sent.Clear(); polls = 0; d.ForgetSent();
        d.ButtonHeld = () => { polls++; return true; };                // a release that never comes
        d.Submit("matrix", Bindings.MatrixCmds(Prof().Buttons)); d.RunOne();
        T.True(t.Sent.Count > 0 && polls <= 260, "gives up waiting after 5 s");
    }

    public static void TestDropPending()
    {
        var d = Dev(new FakeTransport());
        d.Submit("rate", new List<Packet> { new(true, Protocol.ReportRateCmd(125)) });
        d.Submit("macro-1", new List<Packet> { Protocol.CurrentDpiCmd(1) });
        d.DropPending(Core.PartialKeys);
        T.Eq("macro-1", string.Join(",", d.PendingKeys()), "partial keys dropped, macros kept");
    }

    public static void TestWhitelist()
    {
        var d = Dev(new FakeTransport());
        T.Throws<NotAllowed>(() => d.Submit("x", new List<Packet> { Protocol.Feature(0x02, 1) }), "command 02 is refused");
        T.Throws<NotAllowed>(() => d.Submit("x", new List<Packet> { new(false, new byte[31]) }), "short output refused");
        var bad = Protocol.Build(0x01, 1); bad[7] ^= 1;
        T.Throws<NotAllowed>(() => d.Submit("x", new List<Packet> { new(true, Protocol.Scramble(bad)) }), "bad checksum refused");
        T.Throws<NotAllowed>(() => d.Read(0x8C), "read 8C refused");
    }

    public static void TestDryRunLogsInsteadOfSending()
    {
        var t = new FakeTransport(); var log = new List<string>();
        var d = Dev(t, log); d.DryRun = true;
        d.Send(new List<Packet> { new(true, Protocol.ReportRateCmd(1000)) });
        T.Eq(0, t.Sent.Count, "nothing sent in test mode");
        T.Eq("[dry-run] feature: 26 8b c6 97 e9 6e f6 76", log[0], "log line matches the Python app's (rate 1000 bytes confirmed on the mouse)");
    }

    public static void TestGuardBlocksWritesAndReads()
    {
        var t = new FakeTransport();
        var d = Dev(t); d.WriteGuard = () => throw new VendorRunning();
        T.Throws<VendorRunning>(() => d.Send(new List<Packet> { new(true, Protocol.ReportRateCmd(1000)) }), "write blocked");
        T.Throws<VendorRunning>(() => d.Read(0x8B), "read blocked");
        T.Eq(0, t.Sent.Count, "nothing reached the mouse");
    }

    public static void TestUnpluggedCallsOnGone()
    {
        var t = new FakeTransport { Fail = true }; int gone = 0;
        var d = Dev(t); d.OnGone = () => gone++;
        d.Submit("rate", new List<Packet> { new(true, Protocol.ReportRateCmd(1000)) });
        d.RunOne();
        T.Eq(1, gone, "on_gone called once");
    }

    public static void TestReadCurrentDpi()
    {
        var t = new FakeTransport { Reply = Protocol.FromHex("8b02000000000000") };
        var d = Dev(t);
        T.Eq("8b02000000000000", Protocol.Hex(d.Read(0x8B)), "read returns the plain reply");
    }
}

public static class CoreTests
{
    static (Core core, MouseDevice dev, FakeTransport t, string dir) Make()
    {
        var dir = Tmp.Dir(); var t = new FakeTransport();
        var dev = new MouseDevice(() => t, 0.13, false, null, _ => { }, startWorker: false);
        var core = new Core(new Store(Path.Combine(dir, "profiles.json")), dev, new MacroStore(Path.Combine(dir, "macros.json")),
                            new LightTiming(Path.Combine(dir, "light_timing.json")), debounceS: 0);
        return (core, dev, t, dir);
    }

    public static void TestProfilesRoundTripThroughTheFile()
    {
        var (core, _, _, dir) = Make();
        core.NewProfile("Valorant");
        var id = core.St.Profiles[1].Id;
        core.SetGames(id, new[] { " Valorant.exe ", "brave.exe|runescape" });
        core.SelectProfile(id, false);
        core.SetBinding(5, new Binding("fire", 0xF0, 30, 3));
        var lt = core.Active.Lighting.Clone(); lt.Effect = 9; lt.SameColor = false; lt.Colors[3] = new[] { 1, 2, 3 };
        core.SetLighting(lt);
        var again = new Store(Path.Combine(dir, "profiles.json")).Load();
        T.Eq(Json.Write(ProfileData.StateJson(core.St)), Json.Write(ProfileData.StateJson(again)), "saved state loads back identically");
        T.Eq("brave.exe|runescape,valorant.exe", string.Join(",", again.Get(id).Games), "games cleaned and sorted");
        T.True(File.Exists(Path.Combine(dir, "profiles.json.bak")), "backup kept");
    }

    public static void TestCorruptFileIsKeptAside()
    {
        var dir = Tmp.Dir(); var path = Path.Combine(dir, "profiles.json");
        File.WriteAllText(path, "{not json");
        var st = new Store(path).Load();
        T.Eq(1, st.Profiles.Count, "fallback profile");
        T.True(File.Exists(path + ".corrupt"), "corrupt file kept aside");
    }

    public static void TestSelectProfileSendsWholeProfile()
    {
        var (core, dev, t, _) = Make();
        core.NewProfile("Two");
        core.SetPolling(500);                       // queues "rate"
        core.SelectProfile(core.St.Profiles[1].Id, false);
        T.Eq("profile", string.Join(",", dev.PendingKeys()), "partial requests replaced by the full profile");
        while (dev.RunOne()) { }
        var want = ProfileData.ProfilePackets(core.Active, Effects.Default).Select(p => p.Kind + ":" + p.Hex);
        T.Eq(string.Join("|", want), string.Join("|", t.Sent), "full profile bytes sent in order");
    }

    public static void TestNormalProfileCantBeDeleted()
    {
        var (core, _, _, _) = Make();
        T.Eq(false, core.DeleteProfile(core.St.NormalId).Ok, "normal profile protected");
    }

    public static void TestBadValuesAreRefused()
    {
        var (core, _, _, _) = Make();
        T.Eq(false, core.SetPolling(300).Ok, "bad polling");
        T.Eq(false, core.SetDpi(new[] { 800, 5100 }, 2).Ok, "bad dpi");
        T.Eq(false, core.SetCurrentDpi(9).Ok, "level outside the profile");
        T.Eq(false, core.SetBinding(0, new Binding("key", 4)).Ok, "left click is fixed");
        T.Eq(false, core.SetBinding(5, new Binding("macro", 13)).Ok, "macro slot 13");
    }

    public static void TestMacroDeleteClearsButtonsEverywhere()
    {
        var (core, _, _, _) = Make();
        var r = core.SaveMacro(null, "Combo", new List<(int, int)> { (1, 4), (0, 50), (2, 4) }, 1);
        int slot = (int)r.Value;
        core.SetBinding(5, new Binding("macro", slot));
        core.NewProfile("Copy");                    // copies the binding
        var res = core.DeleteMacro(slot);
        T.Eq(2, (int)res.Value, "both profiles' buttons cleared");
        T.True(core.St.Profiles.All(p => p.Buttons[5] == Binding.Disabled), "set to off");
        T.Eq(0, core.Macros().Count, "macro gone");
    }

    public static void TestTooLongMacro()
    {
        var (core, _, _, _) = Make();
        var steps = Enumerable.Range(0, 40).SelectMany(_ => new[] { (1, 4), (2, 4) }).ToList();
        T.Eq(false, core.SaveMacro(null, "Long", steps, 1).Ok, "macro too long refused");
    }

    public static void TestTimingMedianAndScaling()
    {
        var dir = Tmp.Dir();
        var lt = new LightTiming(Path.Combine(dir, "light_timing.json"));
        T.Eq(false, lt.Save(1, 2, new[] { 1.0, 1.1 }).ok, "needs 4 taps");
        var r = lt.Save(1, 2, new[] { 1.0, 1.2, 0.9, 5.0 });
        T.Eq(1.2, r.seconds, "median of the gaps");
        var again = new LightTiming(Path.Combine(dir, "light_timing.json"));
        T.Eq(1.2, again.For(1).Value.seconds, "saved and loaded");
        var breath = Effects.Default[1];               // speed bytes 10,7,5,3,1
        T.Eq(2.4, Math.Round(LightTiming.HoldSeconds(breath, 0, (2, 1.2, true)), 6), "one measurement scales to other speeds");
    }

    public static void TestSettingsKeepUnknownKeys()
    {
        var dir = Tmp.Dir(); var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, "{\"autostart\": true, \"first_write_ok\": true, \"future_key\": 5}");
        var s = new Settings(path);
        T.True(s.Autostart && s.FirstWriteOk && s.AnimateBg, "values read, defaults filled");
        s.DryRunThisRun = true; s.Save();
        var d = Json.Obj(Json.Parse(File.ReadAllText(path)));
        T.Eq(5, Json.Int(d["future_key"]), "unknown key kept");
        T.Eq(false, Json.Bool(d["dry_run"]), "one-run test mode not saved");
    }
}
