using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using OLEDSaver;

internal static class WakeGuardTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    internal static void Run()
    {
        int requests = 0;
        int exits = 0;
        using (BlackoutWakeGuard guard = new BlackoutWakeGuard(() => requests++, () => exits++))
        {
            guard.Begin(1000, 900, true);
            guard.Check(2000, 1900, false);
            guard.Check(2600, 1900, false);
            Assert(requests == 0, "Fullscreen transition input must settle without immediately waking.");
            guard.Check(2700, 2700, false);
            Assert(requests == 1, "OS input must wake when registered raw input stops arriving.");
            guard.Stop();
            guard.Check(6000, 2700, false);
            Assert(exits == 0, "An acknowledged wake must cancel emergency exit.");

            requests = 0;
            guard.Begin(1000, 0, true);
            guard.Check(2600, 0, false);
            guard.Check(10000, 0, false);
            Assert(requests == 0, "No-input dock transitions must never dismiss blackout.");
            guard.Check(10050, 10050, false);
            Assert(requests == 1, "Real OS input must still wake after an arbitrary idle interval.");

            requests = 0;
            guard.Begin(1000, 900, true);
            guard.Check(4000, 500, false);
            Assert(requests == 0, "A stale input timestamp from device reinitialization must not wake.");
            guard.Check(4100, 4100, false);
            Assert(requests == 1, "New input must wake after a stale dock input report.");

            requests = 0;
            guard.Begin(1000, 900, false);
            guard.Check(2600, 900, false);
            Assert(requests == 0, "Hardware standby cursor jumps must not trigger wake.");
            guard.Check(2700, 2700, false);
            Assert(requests == 1, "Hardware standby must still wake on Windows input.");

            requests = 0;
            guard.Begin(1000, 900, true);
            try
            {
                OLEDSaver.Environment.TestTickCount = 2600;
                guard.NoteRawInput();
                guard.Check(2650, 2600, false);
                guard.Check(3000, 2600, false);
                Assert(requests == 0, "Working raw input must preserve mouse wake sensitivity.");
                guard.Check(3100, 3100, false);
                Assert(requests == 1, "Fallback must resume after raw input delivery stops.");
            }
            finally
            {
                OLEDSaver.Environment.TestTickCount = null;
            }

            requests = 0;
            guard.Begin(1000, 900, true);
            guard.Check(1050, 900, true);
            Assert(requests == 1, "Escape must bypass settling and raw-input dependencies.");
            guard.Check(3049, 900, false);
            Assert(exits == 0, "Emergency exit must allow the UI time to acknowledge wake.");
            guard.Check(3050, 900, false);
            guard.Check(4000, 900, false);
            Assert(exits == 1, "An unacknowledged wake must close the saver exactly once.");

            requests = exits = 0;
            guard.Begin(uint.MaxValue - 1000, uint.MaxValue - 1100, false);
            guard.Check(600, 600, false);
            guard.Check(2600, 600, false);
            Assert(requests == 1 && exits == 1, "Recovery must survive native tick rollover.");

            requests = exits = 0;
            guard.Begin(1000, 900, true);
            guard.Check(1200, 900, false, true);
            Assert(requests == 0, "Controller wake must respect the blackout settling period.");
            guard.Check(2600, 900, false, true);
            Assert(requests == 1, "Controller input must wake without keyboard or mouse input.");
            guard.Check(4600, 900, false, false);
            Assert(exits == 1, "Controller wake must retain blocked-UI recovery.");
            guard.Begin(1000, 900, true);
            guard.Check(5000, 900, false, false);
            Assert(requests == 1, "An idle connected controller must not dismiss blackout.");
        }

        TestWakeDispatch();
        TestBlockedUiRecovery();
        Console.WriteLine("PASS: missing raw input, OS input fallback, Escape, wake acknowledgment, blocked UI recovery.");
    }

    private static void TestWakeDispatch()
    {
        using (MainForm form = new MainForm(true))
        {
            BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            BlackoutManager manager = (BlackoutManager)typeof(MainForm).GetField("_blackoutManager", flags).GetValue(form);
            BlackoutWakeGuard guard = (BlackoutWakeGuard)typeof(BlackoutManager).GetField("_wakeGuard", flags).GetValue(manager);
            typeof(BlackoutManager).GetField("<IsBlackoutActive>k__BackingField", flags).SetValue(manager, true);
            uint now = unchecked((uint)System.Environment.TickCount);
            guard.Begin(now, 0, true);
            guard.Check(now, 0, true);
            Stopwatch wait = Stopwatch.StartNew();
            while (manager.IsBlackoutActive && wait.ElapsedMilliseconds < 3000)
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }
            Assert(!manager.IsBlackoutActive, "The real main window must process the independent wake message.");
            guard.Check(unchecked(now + 3000), 0, false);
            Assert(!form.Visible, "Recovery testing must not show the main window or create blackout panels.");
        }
    }

    private static void TestBlockedUiRecovery()
    {
        string exe;
        using (Process current = Process.GetCurrentProcess()) { exe = current.MainModule.FileName; }
        ProcessStartInfo start = new ProcessStartInfo(exe, "--test-blocked-wake");
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        using (Process child = Process.Start(start))
        {
            if (!child.WaitForExit(10000))
            {
                child.Kill();
                child.WaitForExit();
                throw new Exception("Recovery stayed blocked behind an unresponsive UI thread.");
            }
            string output = child.StandardOutput.ReadToEnd();
            string errors = child.StandardError.ReadToEnd();
            Assert(child.ExitCode != 0 && output.Contains("WATCHDOG_RECOVERED_BLOCKED_UI"),
                "The background watchdog did not recover the blocked child process: " + errors);
        }
    }

    internal static void RunBlockedUiChild()
    {
        using (Form sink = new Form())
        {
            IntPtr hwnd = sink.Handle;
            using (BlackoutWakeGuard guard = new BlackoutWakeGuard(
                () => PostMessage(hwnd, BlackoutManager.WM_WAKE_BLACKOUT, IntPtr.Zero, IntPtr.Zero),
                () =>
                {
                    Console.WriteLine("WATCHDOG_RECOVERED_BLOCKED_UI");
                    Console.Out.Flush();
                    Process.GetCurrentProcess().Kill();
                }))
            {
                guard.Start(false);
                ThreadPool.QueueUserWorkItem(delegate
                {
                    Thread.Sleep(100);
                    guard.Check(unchecked((uint)System.Environment.TickCount), 0, true);
                });
                // This window is never shown. Only the child process is intentionally blocked.
                Thread.Sleep(Timeout.Infinite);
            }
        }
    }

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);
}
