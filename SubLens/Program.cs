using System;
using System.Windows;
using System.Runtime.CompilerServices;
using System.Threading;

[assembly: InternalsVisibleTo("Check")]
namespace SubLens;
internal static class Program
{
    [STAThread]
    public static void Main()
    {
        using var guard = new Mutex(true, @"Local\SubLens_Window_v1", out bool first);
        if (!first)
        {
            MessageBox.Show("SubLens is already open. Select its taskbar icon to return to the controls.", "SubLens");
            return;
        }
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.Run(new Studio());
    }
}
