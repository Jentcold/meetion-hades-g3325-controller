// MouseDevice: the only path to the mouse. Enforces the command whitelist, pacing, test mode (dry run),
// and serialises work on one worker thread where the latest request per key wins. Port of device.py.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Hades;

public class NotAllowed : Exception { public NotAllowed(string m) : base(m) { } }

public sealed class MouseDevice
{
    public static readonly HashSet<int> WriteCmds = new() { 0x01, 0x0B, 0x0C, 0x0D, 0x10, 0x11, 0x12, 0x13 };
    public static readonly HashSet<int> ReadCmds = new() { 0x00, 0x83, 0x8B };
    public const double MinGapS = 0.04;

    readonly Func<ITransport> _factory;
    public readonly double GapS;
    public volatile bool DryRun;
    readonly Action<string> _log;
    readonly Action<double> _sleep;
    ITransport _t;
    readonly object _io = new();
    public Action OnGone = () => { };
    /// <summary>Throws to block writes (e.g. the vendor app is running, or first-run confirmation pending).</summary>
    public Action WriteGuard = () => { };

    readonly List<(string key, List<Packet> packets)> _pending = new();   // ordered; newest request at the back
    readonly object _cv = new();
    bool _busy;

    public MouseDevice(Func<ITransport> factory, double gapS = 0.13, bool dryRun = false, Action<string> log = null,
                       Action<double> sleep = null, bool startWorker = true)
    {
        if (gapS < MinGapS) throw new ArgumentException($"packet gap must be at least {MinGapS} s");
        _factory = factory; GapS = gapS; DryRun = dryRun;
        _log = log ?? (_ => { });
        _sleep = sleep ?? (s => Thread.Sleep(TimeSpan.FromSeconds(s)));
        if (startWorker) new Thread(Worker) { IsBackground = true, Name = "hades-device" }.Start();
    }

    ITransport Transport() => _t ??= _factory();

    void Drop()
    {
        try { _t?.Dispose(); } catch (Exception) { }
        _t = null;
    }

    public static void Check(IEnumerable<Packet> packets)
    {
        foreach (var p in packets)
        {
            if (p.Feature)
            {
                var plain = Protocol.Descramble(p.Data);
                if (!WriteCmds.Contains(plain[0]) || Protocol.Checksum(plain) != plain[7])
                    throw new NotAllowed($"command 0x{plain[0]:x2} is not allowed");
            }
            else if (p.Data.Length != 32) throw new NotAllowed("bad packet");
        }
    }

    public void Send(IList<Packet> packets)
    {
        Check(packets);
        WriteGuard();
        lock (_io)
        {
            for (int n = 0; n < packets.Count; n++)
            {
                if (n > 0) _sleep(GapS);
                var p = packets[n];
                if (DryRun) { _log($"[dry-run] {p.Kind}: {Protocol.SpacedHex(p.Data)}"); continue; }
                try
                {
                    var t = Transport();
                    if (p.Feature) t.SendFeature(p.Data); else t.WriteOutput(p.Data);
                }
                catch (Exception e) when (e is DeviceGone or System.IO.IOException or System.ComponentModel.Win32Exception)
                {
                    Drop();
                    throw new DeviceGone(e.Message);
                }
            }
        }
    }

    public byte[] Read(int cmd)
    {
        if (!ReadCmds.Contains(cmd)) throw new NotAllowed($"read 0x{cmd:x2} is not allowed");
        WriteGuard();                        // a read is still traffic: same blocks as writes
        lock (_io)
        {
            try
            {
                var t = Transport();
                t.SendFeature(Protocol.Scramble(Protocol.Build(cmd)));
                return Protocol.Descramble(t.GetFeature());
            }
            catch (Exception e) when (e is DeviceGone or System.IO.IOException or System.ComponentModel.Win32Exception)
            {
                Drop();
                throw new DeviceGone(e.Message);
            }
        }
    }

    // -- worker --------------------------------------------------------------------------------
    public void Submit(string key, List<Packet> packets)
    {
        Check(packets);
        lock (_cv)
        {
            _pending.RemoveAll(x => x.key == key);        // a newer request goes to the back of the queue
            _pending.Add((key, packets));
            Monitor.PulseAll(_cv);
        }
    }

    /// <summary>Forget queued requests that a full profile upload will overwrite anyway.</summary>
    public void DropPending(IEnumerable<string> keys)
    {
        var ks = new HashSet<string>(keys);
        lock (_cv) { _pending.RemoveAll(x => ks.Contains(x.key)); Monitor.PulseAll(_cv); }
    }

    public List<string> PendingKeys() { lock (_cv) return _pending.Select(x => x.key).ToList(); }

    public bool WaitIdle(double timeoutS = 5)
    {
        var end = DateTime.UtcNow.AddSeconds(timeoutS);
        lock (_cv)
        {
            while (_pending.Count > 0 || _busy)
            {
                var left = end - DateTime.UtcNow;
                if (left <= TimeSpan.Zero) return false;
                Monitor.Wait(_cv, left);
            }
        }
        return true;
    }

    /// <summary>Run one queued request now (tests use this instead of the worker thread).</summary>
    public bool RunOne()
    {
        string key; List<Packet> packets;
        lock (_cv)
        {
            if (_pending.Count == 0) return false;
            (key, packets) = _pending[0];
            _pending.RemoveAt(0);
            _busy = true;
        }
        try { Send(packets); }
        catch (DeviceGone e)
        {
            _log($"mouse not reachable: {e.Message}");
            try { OnGone(); } catch (Exception cb) { _log($"on_gone failed: {cb.Message}"); }
        }
        catch (Exception e) { _log($"apply '{key}' failed: {e.Message}"); }
        finally { lock (_cv) { _busy = false; Monitor.PulseAll(_cv); } }
        return true;
    }

    void Worker()
    {
        while (true)
        {
            lock (_cv) { while (_pending.Count == 0) Monitor.Wait(_cv); }
            RunOne();
        }
    }
}
