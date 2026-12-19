// Entry point: one copy at a time (shared lock with the Python app), a backup of the settings folder
// before the first native run, then the tray app.
using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Hades.UI;

namespace Hades.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        string dataDir = null, shot = null; bool dry = false, open = false; var size = System.Drawing.Size.Empty;
        for (int i = 0; i < args.Length; i++)
            switch (args[i])
            {
                case "--data-dir" when i + 1 < args.Length: dataDir = args[++i]; break;
                case "--dry-run": dry = true; break;
                case "--open": open = true; break;
                case "--tray": break;
                case "--scale" when i + 1 < args.Length: Win.Forced = float.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--shot" when i + 1 < args.Length: shot = args[++i]; break;
                case "--size" when i + 1 < args.Length: { var p = args[++i].Split('x'); size = new System.Drawing.Size(int.Parse(p[0]), int.Parse(p[1])); break; }
            }
        Win.MakeDpiAware();
        if (shot != null)                             // off-screen check on a copy of the data: no lock, test mode
        {
            if (dataDir == null) { Console.Error.WriteLine("--shot needs --data-dir with a copy of the data"); return 2; }
            Application.EnableVisualStyles();
            Th.S = Win.Scale();
            return Shot.Run(dataDir, shot, size);
        }
        if (!OneCopy.Claim()) return 0;               // Hades Control (this or the Python one) is already running
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Th.S = Win.Scale();
        var defaultDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), HadesApp.AppName);
        if (dataDir == null) { dataDir = defaultDir; BackupOnce(dataDir); }
        Application.Run(new HadesApp(dataDir, dry, open));
        return 0;
    }

    /// <summary>Before the native app first touches the shared settings folder, copy it whole next to itself.</summary>
    static void BackupOnce(string dir)
    {
        var marker = Path.Combine(dir, "native-backup.txt");
        if (!Directory.Exists(dir) || File.Exists(marker)) return;
        var dest = dir + ".backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
        try
        {
            Copy(dir, dest);
            File.WriteAllText(marker, $"The native Hades Control copied this folder to {dest} before its first run.\r\n");
        }
        catch (Exception e) { MessageBox.Show("Couldn't back up the settings folder: " + e.Message, "Hades Control"); Environment.Exit(1); }
    }

    static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) Copy(d, Path.Combine(to, Path.GetFileName(d)));
    }
}
