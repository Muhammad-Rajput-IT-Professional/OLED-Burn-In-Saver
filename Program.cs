using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace OLEDSaver
{
    static class Program
    {
        private static Mutex _singleInstanceMutex;

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern uint RegisterWindowMessage(string lpString);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        private static readonly IntPtr HWND_BROADCAST = new IntPtr(0xffff);
        public const string WM_SHOWME_NAME = "OLEDSAVER_WM_SHOWME_RESTORE";
        public static uint WM_SHOWME;

        [STAThread]
        static void Main(string[] args)
        {
            bool startMinimized = false;
            if (args != null && args.Length > 0)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (args[i].Equals("--minimized", StringComparison.OrdinalIgnoreCase) ||
                        args[i].Equals("-minimized", StringComparison.OrdinalIgnoreCase))
                    {
                        startMinimized = true;
                    }
                }
            }

            WM_SHOWME = RegisterWindowMessage(WM_SHOWME_NAME);

            const string appGuid = "OLEDSaver-74A831E0-6D18-4FBE-B526-B817A32F9C01";
            bool createdNew;
            _singleInstanceMutex = new Mutex(true, appGuid, out createdNew);

            if (!createdNew)
            {
                // App is already running. If launched without --minimized,
                // bring the running window to front instead of showing a nagging popup.
                if (!startMinimized)
                {
                    PostMessage(HWND_BROADCAST, WM_SHOWME, IntPtr.Zero, IntPtr.Zero);
                }
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            AppDomain.CurrentDomain.ProcessExit += (s, e) =>
            {
                DiagnosticLog.Write("process.exit", "");
                DiagnosticLog.Flush();
            };
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                DiagnosticLog.Write("process.unhandled", "type=" + e.ExceptionObject.GetType().Name +
                    " terminating=" + e.IsTerminating);
                DiagnosticLog.Flush();
            };

            Application.Run(new MainForm(startMinimized));
        }
    }
}
