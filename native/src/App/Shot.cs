// Off-screen checks: open a window far off the visible screen, follow a small script of presses and
// save pictures of it. Never shows anything on screen, never adds a tray icon, always in test mode.
//   HadesControlNative.exe --data-dir <copy> --shot "panel; png:a.png; click:40,80; wait:300; png:b.png"
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Hades.UI;

namespace Hades.App;

public static class Shot
{
    public static int Run(string dataDir, string script, Size size)
    {
        var app = new HadesApp(dataDir, dryRun: true, open: false, headless: true);
        Form form = null; Surface surface = null;
        void Pump(int ms) { var end = DateTime.Now.AddMilliseconds(ms); do { Application.DoEvents(); Thread.Sleep(10); } while (DateTime.Now < end); }
        foreach (var raw in script.Split(';').Select(x => x.Trim()).Where(x => x != ""))
        {
            var (cmd, arg) = raw.Contains(':') ? (raw.Substring(0, raw.IndexOf(':')), raw.Substring(raw.IndexOf(':') + 1)) : (raw, "");
            Point P() { var a = arg.Split(','); return new Point(int.Parse(a[0]), int.Parse(a[1])); }
            switch (cmd)
            {
                case "panel":
                    form = app.Panel; surface = form.Controls.OfType<Surface>().First();
                    ((TrayPanel)form).ShowOffscreen(); break;
                case "main":
                    form = new Dashboard(app) { StartPosition = FormStartPosition.Manual, Location = new Point(-6000, -6000), ShowInTaskbar = false };
                    if (!size.IsEmpty) form.ClientSize = size;
                    form.Show(); surface = form.Controls.OfType<Surface>().First();
                    if (arg != "") ((Dashboard)form).Go(arg);
                    break;
                case "click": { using var _t = Perf.T("click " + arg); surface.TestClick(P()); } break;
                case "dbl": surface.TestDoubleClick(P()); break;
                case "move": surface.TestMove(P()); break;
                case "drag": { var a = arg.Split(','); surface.TestDrag(new Point(int.Parse(a[0]), int.Parse(a[1])), new Point(int.Parse(a[2]), int.Parse(a[3]))); break; }
                case "wheel": { var a = arg.Split(','); surface.TestWheel(new Point(int.Parse(a[0]), int.Parse(a[1])), int.Parse(a[2])); break; }
                case "key": surface.TestKey((Keys)Enum.Parse(typeof(Keys), arg, true)); break;
                case "wait": Pump(int.Parse(arg)); break;
                case "perf": Perf.LimitMs = double.Parse(arg); break;
                case "close": form.Close(); form = null; app.FreeMemorySoon(); break;
                case "mem":
                {
                    using var me = System.Diagnostics.Process.GetCurrentProcess();
                    app.Log($"memory {arg}: private {me.PrivateMemorySize64 / 1048576} MB, in RAM {me.WorkingSet64 / 1048576} MB, .NET heap {GC.GetTotalMemory(false) / 1048576} MB");
                    break;
                }
                case "cpubench":
                {
                    // processor time (all cores together) of one full background redraw, as the breathing light causes
                    int n = int.Parse(arg); surface.TestScreenPaint();
                    using var me = System.Diagnostics.Process.GetCurrentProcess();
                    var c0 = me.TotalProcessorTime; var w0 = System.Diagnostics.Stopwatch.StartNew();
                    for (int i = 0; i < n; i++) { (form as Dashboard)?.Back.ForceRecolour(); surface.TestScreenPaint(); }
                    me.Refresh();
                    app.Log($"cpubench: {(me.TotalProcessorTime - c0).TotalMilliseconds / n:0.0} ms of processor time, {w0.Elapsed.TotalMilliseconds / n:0.0} ms real time per redraw");
                    break;
                }
                case "switchbench":
                {
                    // a profile switch: rebuild, then the glow moves to the new colour while the window repaints
                    var back = (form as Dashboard)?.Back;
                    var times = new System.Collections.Generic.List<string>();
                    times.Add($"first {surface.TestScreenPaint():0}");
                    for (int i = 0; i < 6; i++) { back?.ForceRecolour(); times.Add($"{surface.TestScreenPaint():0}"); }
                    var sw0 = System.Diagnostics.Stopwatch.StartNew(); (form as Dashboard)?.Rebuild(); var rb = sw0.Elapsed.TotalMilliseconds;
                    times.Add($"rebuild {rb:0} then {surface.TestScreenPaint():0}");
                    for (int i = 0; i < 3; i++) times.Add($"same {surface.TestScreenPaint():0}");
                    app.Log("switchbench ms: " + string.Join(", ", times));
                }
                break;
                case "bench":
                {
                    // time full-window repaints the way the screen gets them (background + embers + UI layer)
                    int n = int.Parse(arg);
                    Perf.LimitMs = 3;
                    var back = (form as Dashboard)?.Back;
                    using var bmp = new Bitmap(surface.Width, surface.Height, PixelFormat.Format32bppPArgb);
                    using var g = Graphics.FromImage(bmp);
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    for (int i = 0; i < n; i++) { back?.ForceRecolour(); surface.RenderTo(g); }
                    var full = sw.Elapsed.TotalMilliseconds / n;
                    sw.Restart();
                    for (int i = 0; i < n; i++) surface.RenderTo(g);
                    var same = sw.Elapsed.TotalMilliseconds / n;
                    sw.Restart();
                    for (int i = 0; i < n; i++) { surface.InvalidateUi(null); surface.RenderTo(g); }
                    var ui = sw.Elapsed.TotalMilliseconds / n;
                    var parts = new System.Collections.Generic.List<string>();
                    foreach (var w in Surface.Walk(surface.Root))
                    {
                        if (w == surface.Root || w.Kids.Count > 0 && !(w is CardW)) continue;
                        var t0 = System.Diagnostics.Stopwatch.StartNew();
                        for (int i = 0; i < 5; i++) w.Paint(g);
                        var ms = t0.Elapsed.TotalMilliseconds / 5;
                        if (ms > 0.8) parts.Add($"{w.GetType().Name} {ms:0.0}");
                    }
                    app.Log($"bench: whole UI redrawn {ui:0.0} ms; slow parts: {string.Join(", ", parts)}");
                    Console.WriteLine($"full repaint with a new glow colour: {full:0.0} ms; without: {same:0.0} ms ({surface.Width}x{surface.Height})");
                    Perf.LimitMs = 40;
                    app.Log($"bench: recolour {full:0.0} ms, plain {same:0.0} ms");
                    break;
                }
                case "png":
                    Pump(250);
                    using (var bmp = new Bitmap(surface.Width, surface.Height, PixelFormat.Format32bppArgb))
                    {
                        using (var g = Graphics.FromImage(bmp)) surface.RenderTo(g);
                        bmp.Save(arg, ImageFormat.Png);
                    }
                    break;
            }
            Pump(30);
        }
        app.Quit();
        return 0;
    }
}
