using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace OLEDSaver
{
    internal static class DiagnosticLog
    {
        private static readonly object Sync = new object();
        private static readonly object FileSync = new object();
        private static readonly Queue<string> Pending = new Queue<string>();
        private const long MaximumFileBytes = 256 * 1024;
        private static volatile bool _enabled;
        private static bool _scheduled;

        internal static bool Enabled { get { return _enabled; } }
        internal static string Folder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"OLEDSaver\Diagnostics"); }
        }

        internal static void SetEnabled(bool enabled)
        {
            if (_enabled && !enabled) Write("diagnostics.disabled", "");
            _enabled = enabled;
            if (enabled)
            {
                Write("diagnostics.enabled", "version=" + UpdateService.VersionText +
                    " os=" + System.Environment.OSVersion.Version +
                    " os64=" + System.Environment.Is64BitOperatingSystem +
                    " process64=" + System.Environment.Is64BitProcess +
                    " architecture=" + System.Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE"));
            }
        }

        internal static void Write(string eventName, string details)
        {
            if (!_enabled) return;
            string message = (details ?? "").Replace('\r', ' ').Replace('\n', ' ');
            if (message.Length > 240) message = message.Substring(0, 240);
            string line = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + " " + eventName + " " + message;
            lock (Sync)
            {
                if (Pending.Count >= 256) Pending.Dequeue();
                Pending.Enqueue(line);
                if (!_scheduled)
                {
                    _scheduled = true;
                    ThreadPool.QueueUserWorkItem(s => Flush());
                }
            }
        }

        internal static void Flush()
        {
            lock (FileSync)
            {
                while (true)
                {
                    string[] lines;
                    lock (Sync)
                    {
                        if (Pending.Count == 0) { _scheduled = false; return; }
                        lines = Pending.ToArray();
                        Pending.Clear();
                    }
                    try
                    {
                        string folder = Folder;
                        Directory.CreateDirectory(folder);
                        string current = Path.Combine(folder, "diagnostics.log");
                        string previous = Path.Combine(folder, "diagnostics.previous.log");
                        string text = string.Join(System.Environment.NewLine, lines) + System.Environment.NewLine;
                        if (File.Exists(current) &&
                            new FileInfo(current).Length + Encoding.UTF8.GetByteCount(text) > MaximumFileBytes)
                        {
                            if (File.Exists(previous)) File.Delete(previous);
                            File.Move(current, previous);
                        }
                        File.AppendAllText(current, text, Encoding.UTF8);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    catch (System.Security.SecurityException) { }
                }
            }
        }

        internal static void Export(string destination)
        {
            Flush();
            lock (FileSync)
            {
                string current = Path.Combine(Folder, "diagnostics.log");
                string previous = Path.Combine(Folder, "diagnostics.previous.log");
                string full = Path.GetFullPath(destination);
                if (string.Equals(full, current, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(full, previous, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Please save the export outside the diagnostics folder.");
                if (!File.Exists(current) && !File.Exists(previous))
                    throw new IOException("No diagnostic events are available yet. Enable logging, reproduce the issue, then try again.");
                StringBuilder text = new StringBuilder("OLED Saver diagnostics - UTC timestamps; no typed text or key codes.\r\n");
                if (File.Exists(previous)) text.Append(File.ReadAllText(previous, Encoding.UTF8));
                if (File.Exists(current)) text.Append(File.ReadAllText(current, Encoding.UTF8));
                File.WriteAllText(full, text.ToString(), Encoding.UTF8);
            }
        }
    }
}
