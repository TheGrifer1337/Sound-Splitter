using System.Windows;

namespace SoundSplitter;

public static class Program
{
    [STAThread]
    public static void Main()
    {
        using var mutex = new System.Threading.Mutex(true, "Local\\SoundSplitterByMaximilian", out var first);
        if (!first) { MessageBox.Show("Sound Splitter läuft bereits."); return; }
        var app = new Application();
        app.Run(new MainWindow());
    }
}
