using System;
using System.Diagnostics;
using System.Threading;
using System.Windows;

namespace GhostClick
{
    public static class Program
    {
        [STAThread]
        public static void Main()
        {
            NativeMethods.EnableDpiAwareness();

            bool isFirstInstance;
            using (Mutex instanceMutex = new Mutex(true, "Local\\GPlusGhostClicker.Singleton", out isFirstInstance))
            {
                if (!isFirstInstance)
                {
                    FocusExistingWindow();
                    return;
                }

                Application app = new Application();
                app.ShutdownMode = ShutdownMode.OnMainWindowClose;
                MainWindow window = new MainWindow();
                app.Run(window);
            }
        }

        private static void FocusExistingWindow()
        {
            Process[] processes = Process.GetProcesses();
            for (int i = 0; i < processes.Length; i++)
            {
                try
                {
                    if (processes[i].Id != Process.GetCurrentProcess().Id && processes[i].MainWindowTitle == "G+ Ghost Clicker")
                    {
                        IntPtr hwnd = processes[i].MainWindowHandle;
                        if (hwnd != IntPtr.Zero)
                        {
                            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
                            NativeMethods.SetForegroundWindow(hwnd);
                        }
                        return;
                    }
                }
                catch { }
                finally { processes[i].Dispose(); }
            }
        }
    }
}
