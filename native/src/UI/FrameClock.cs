// An even frame clock. WinForms timers only fire on Windows' 15.6 ms ticks, so "every 33 ms" really comes
// as 31, 47, 31... which looks like judder. This waits on a high-resolution timer in its own thread and
// posts one tick at a time to the window thread; a tick is skipped, never queued up, if the last one is late.
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Hades.UI;

public sealed class FrameClock : IDisposable
{
    readonly Control _c;
    readonly Action _tick;
    readonly ManualResetEvent _run = new(false);
    volatile int _ms = 50;
    volatile bool _dead;
    int _pending;
    Thread _thread;

    public FrameClock(Control c, Action tick) { _c = c; _tick = tick; }

    public int Interval { get => _ms; set => _ms = Math.Max(5, value); }
    public bool Enabled { get; private set; }

    public void Start()
    {
        if (_dead || Enabled) return;
        Enabled = true;
        if (_thread == null) { _thread = new Thread(Loop) { IsBackground = true, Name = "hades-frames" }; _thread.Start(); }
        _run.Set();
    }
    public void Stop() { Enabled = false; if (!_dead) _run.Reset(); }
    public void Dispose() { if (_dead) return; Enabled = false; _dead = true; _run.Set(); }

    void Loop()
    {
        var h = CreateWaitableTimerExW(IntPtr.Zero, null, 2, 0x1F0003);   // CREATE_WAITABLE_TIMER_HIGH_RESOLUTION (Windows 10 1803+)
        var sw = System.Diagnostics.Stopwatch.StartNew();
        double next = 0;
        try
        {
            while (true)
            {
                _run.WaitOne();
                if (_dead) return;
                double now = sw.Elapsed.TotalMilliseconds;
                next += _ms;
                if (next < now || next > now + _ms) next = now + _ms;     // just started, late, or a new interval
                double left = next - now;
                long due = -(long)(left * 10000);
                if (h != IntPtr.Zero && SetWaitableTimer(h, ref due, 0, IntPtr.Zero, IntPtr.Zero, false)) WaitForSingleObject(h, 1000);
                else Thread.Sleep((int)Math.Ceiling(left));
                if (_dead || !Enabled || Interlocked.Exchange(ref _pending, 1) == 1) continue;
                try { _c.BeginInvoke(new Action(Fire)); }
                catch (InvalidOperationException) { _pending = 0; }       // no window (yet, or any more)
            }
        }
        finally { if (h != IntPtr.Zero) CloseHandle(h); }
    }

    void Fire()
    {
        try { if (Enabled && !_dead) _tick(); }
        finally { Interlocked.Exchange(ref _pending, 0); }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWaitableTimerExW(IntPtr sa, string name, uint flags, uint access);
    [DllImport("kernel32.dll")] static extern bool SetWaitableTimer(IntPtr h, ref long due, int period, IntPtr fn, IntPtr arg, bool resume);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
}
