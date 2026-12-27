using System;
using System.Windows;

namespace GhostClick
{
    public static class Program
    {
        [STAThread]
        public static void Main()
        {
            NativeMethods.EnableDpiAwareness();

            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow window = new MainWindow();
            app.Run(window);
        }
    }
}
