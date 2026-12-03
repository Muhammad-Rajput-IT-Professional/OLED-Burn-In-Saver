using System;
using System.IO;
using System.Reflection;
using OLEDSaver;

internal static class DiagnosticsTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    internal static void Run()
    {
        DiagnosticLog.SetEnabled(false);
        DiagnosticLog.Flush();
        string previousRoot = OLEDSaver.Environment.Root;
        string root = Path.Combine(Path.GetTempPath(), "OLEDSaver-DiagnosticsTests-" + Guid.NewGuid().ToString("N"));
        OLEDSaver.Environment.Root = root;
        try
        {
            DiagnosticLog.Write("disabled", "must not create files");
            DiagnosticLog.Flush();
            Assert(!Directory.Exists(root), "Disabled diagnostics must not write or create directories.");

            DiagnosticLog.SetEnabled(true);
            DiagnosticLog.Write("test.event", "first\r\nsecond");
            DiagnosticLog.Flush();
            string current = Path.Combine(DiagnosticLog.Folder, "diagnostics.log");
            string previous = Path.Combine(DiagnosticLog.Folder, "diagnostics.previous.log");
            string text = File.ReadAllText(current);
            Assert(text.Contains("version=" + UpdateService.VersionText) &&
                text.Contains("test.event first  second") && !text.Contains("\r\nsecond"),
                "Enabled diagnostics must include the version and sanitize multiline details.");
            DiagnosticLog.SetEnabled(false);
            DiagnosticLog.Flush();
            text = File.ReadAllText(current);
            DiagnosticLog.Write("disabled-event", "not recorded");
            DiagnosticLog.Flush();
            Assert(File.ReadAllText(current) == text, "Turning diagnostics off must stop recording.");

            File.WriteAllText(current, new string('x', 256 * 1024 - 10));
            DiagnosticLog.SetEnabled(true);
            DiagnosticLog.Flush();
            Assert(File.Exists(previous) && new FileInfo(current).Length < 256 * 1024,
                "Diagnostics must rotate before exceeding the size limit.");
            TestWakeSources();
            DiagnosticLog.Flush();
            string exported = Path.Combine(root, "export.txt");
            DiagnosticLog.Export(exported);
            text = File.ReadAllText(exported);
            Assert(text.Contains(new string('x', 100)) && text.Contains("watchdog.wake source=confirmed-windows-input") &&
                text.Contains("watchdog.input-ignored reason=no-pressed-input") && text.Contains("inputAgeMs=") &&
                text.Contains("watchdog.wake source=escape") && text.Contains("watchdog.wake source=controller") &&
                text.Contains("watchdog.exit") && text.Contains("source=raw-mouse-absolute") &&
                text.Contains("source=raw-keyboard") && text.Contains("blackout.ended"),
                "Export must combine rotated events and identify each actual wake source.");
            bool rejected = false;
            try { DiagnosticLog.Export(current); }
            catch (IOException) { rejected = true; }
            Assert(rejected, "Export must not overwrite live diagnostic logs.");
            Assert(Directory.GetFiles(DiagnosticLog.Folder).Length == 2,
                "Diagnostics must retain only the current and previous logs.");

            DiagnosticLog.SetEnabled(false);
            DiagnosticLog.Flush();
            OLEDSaver.Environment.Root = Path.Combine(root, "blocked");
            File.WriteAllText(OLEDSaver.Environment.Root, "not a directory");
            DiagnosticLog.SetEnabled(true);
            DiagnosticLog.Write("storage.failure", "must not interrupt wake");
            DiagnosticLog.Flush();
            Console.WriteLine("PASS: opt-in diagnostics, persisted events, rotation, export, wake sources, unavailable storage.");
        }
        finally
        {
            DiagnosticLog.SetEnabled(false);
            DiagnosticLog.Flush();
            OLEDSaver.Environment.TestTickCount = null;
            OLEDSaver.Environment.Root = previousRoot;
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static void TestWakeSources()
    {
        int requests = 0;
        int exits = 0;
        using (BlackoutWakeGuard guard = new BlackoutWakeGuard(() => requests++, () => exits++))
        {
            guard.Begin(1000, 900, true);
            guard.Check(2600, 2600, false);
            Assert(requests == 0, "Logging an ignored timestamp must not request wake.");
            guard.Check(2700, 2700, false, false, true);
            guard.Check(4700, 2700, false);
            guard.Begin(1000, 900, true);
            guard.Check(1100, 900, true);
            guard.Begin(1000, 900, true);
            guard.Check(2600, 900, false, true);
            Assert(requests == 3 && exits == 1, "Diagnostics must not change watchdog wake or exit behavior.");
        }
        using (BlackoutManager manager = new BlackoutManager(IntPtr.Zero))
        {
            BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            FieldInfo active = typeof(BlackoutManager).GetField("<IsBlackoutActive>k__BackingField", flags);
            typeof(BlackoutManager).GetField("_blackoutStartTick", flags).SetValue(manager, 1000L);
            OLEDSaver.Environment.TestTickCount = 2600;
            active.SetValue(manager, true);
            manager.HandleMouseActivity(new MouseActivityEventArgs(12, 0, false, "raw-mouse-absolute"));
            Assert(!manager.IsBlackoutActive, "Diagnostic mouse logging must not prevent wake.");
            active.SetValue(manager, true);
            manager.HandleKeyboardActivity("raw-keyboard");
            Assert(!manager.IsBlackoutActive, "Diagnostic keyboard logging must not prevent wake.");
        }
    }

    private static void Main()
    {
        Run();
        Console.WriteLine("ALL TESTS PASSED");
    }
}
