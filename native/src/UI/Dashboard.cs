using System.Drawing;
using System.Windows.Forms;
using Hades.App;
namespace Hades.UI;
public sealed class Dashboard : Form
{
    public Dashboard(HadesApp app) { Text = "Hades Control"; ClientSize = new Size(800, 500); Controls.Add(new Surface { Dock = DockStyle.Fill }); }
    public void Go(string page) { }
}
