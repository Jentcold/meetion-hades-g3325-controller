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
                case "click": surface.TestClick(P()); break;
                case "dbl": surface.TestDoubleClick(P()); break;
                case "move": surface.TestMove(P()); break;
                case "drag": { var a = arg.Split(','); surface.TestDrag(new Point(int.Parse(a[0]), int.Parse(a[1])), new Point(int.Parse(a[2]), int.Parse(a[3]))); break; }
                case "wheel": { var a = arg.Split(','); surface.TestWheel(new Point(int.Parse(a[0]), int.Parse(a[1])), int.Parse(a[2])); break; }
                case "key": surface.TestKey((Keys)Enum.Parse(typeof(Keys), arg, true)); break;
                case "wait": Pump(int.Parse(arg)); break;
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
