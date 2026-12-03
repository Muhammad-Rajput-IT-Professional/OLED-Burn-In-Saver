using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace OLEDSaver
{
    internal sealed class BlackoutWakeGuard : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct LASTINPUTINFO
        {
            public uint Size;
            public uint Time;
        }

        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);

        private readonly object _sync = new object();
        private readonly Timer _timer;
        private readonly Action _requestWake;
        private readonly Action _emergencyExit;
        private bool _armed;
        private bool _wakeRequested;
        private bool _disposed;
        private uint _startTick;
        private uint _inputTick;
        private uint _requestTick;
        private uint _rawInputTick;
        private bool _expectRawInput;
        internal Func<bool> ControllerActive { get; set; }

        internal BlackoutWakeGuard(Action requestWake, Action emergencyExit)
        {
            _requestWake = requestWake;
            _emergencyExit = emergencyExit;
            _timer = new Timer(Poll, null, Timeout.Infinite, Timeout.Infinite);
        }

        internal void Start(bool expectRawInput)
        {
            Begin(unchecked((uint)Environment.TickCount), ReadInputTick(), expectRawInput);
            _timer.Change(50, 50);
        }

        internal void Begin(uint now, uint inputTick, bool expectRawInput)
        {
            lock (_sync)
            {
                if (_disposed) return;
                _startTick = _rawInputTick = now;
                _inputTick = inputTick;
                _expectRawInput = expectRawInput;
                _wakeRequested = false;
                _armed = true;
            }
        }

        internal void NoteRawInput()
        {
            lock (_sync) { _rawInputTick = unchecked((uint)Environment.TickCount); }
        }

        internal void Stop()
        {
            lock (_sync)
            {
                _armed = false;
                if (!_disposed) _timer.Change(Timeout.Infinite, Timeout.Infinite);
            }
        }

        private static uint ReadInputTick()
        {
            LASTINPUTINFO info = new LASTINPUTINFO();
            info.Size = (uint)Marshal.SizeOf(info);
            return GetLastInputInfo(ref info) ? info.Time : 0;
        }

        private void Poll(object state)
        {
            Check(unchecked((uint)Environment.TickCount), ReadInputTick(),
                (GetAsyncKeyState(0x1B) & 0x8000) != 0, ControllerActive != null && ControllerActive(), null);
        }

        private static bool IsInputPressed()
        {
            for (int key = 1; key < 255; key++)
            {
                if ((GetAsyncKeyState(key) & 0x8000) != 0) return true;
            }
            return false;
        }

        internal void Check(uint now, uint inputTick, bool escapeDown, bool controllerActive = false,
            bool? inputPressed = false)
        {
            lock (_sync)
            {
                if (!_armed || _disposed) return;
                if (_wakeRequested)
                {
                    if (unchecked(now - _requestTick) >= 2000)
                    {
                        DiagnosticLog.Write("watchdog.exit", "wake not acknowledged within 2000ms");
                        _armed = false;
                        _timer.Change(Timeout.Infinite, Timeout.Infinite);
                        _emergencyExit();
                    }
                    else
                    {
                        _requestWake();
                    }
                    return;
                }

                uint elapsed = unchecked(now - _startTick);
                uint inputAge = unchecked(now - inputTick);
                uint baseline = _inputTick;
                bool settling = elapsed < 1500;
                bool rawInputArriving = _expectRawInput && unchecked(now - _rawInputTick) < 250;
                bool inputChanged = inputTick != 0 &&
                    inputAge < unchecked(now - baseline);
                bool fallbackCandidate = !settling && !rawInputArriving && inputChanged &&
                    inputAge < elapsed;
                bool confirmedInput = fallbackCandidate && (inputPressed ?? IsInputPressed());
                _inputTick = inputTick;
                if (!settling && !rawInputArriving && inputTick != baseline && !confirmedInput)
                {
                    DiagnosticLog.Write("watchdog.input-ignored",
                        "reason=" + (fallbackCandidate ? "no-pressed-input" : "stale-timestamp") +
                        " nowTick=" + now + " inputTick=" + inputTick + " inputAgeMs=" + inputAge +
                        " elapsedMs=" + elapsed);
                }

                // Dock/DPI changes and game cursor warps can change coordinates without input.
                // Neither cursor position nor Windows input timestamps alone prove user activity.
                if (escapeDown || (!settling && controllerActive) ||
                    confirmedInput)
                {
                    DiagnosticLog.Write("watchdog.wake", "source=" +
                        (escapeDown ? "escape" : controllerActive ? "controller" : "confirmed-windows-input") +
                        " elapsedMs=" + elapsed + " nowTick=" + now + " inputAgeMs=" + inputAge +
                        " inputTick=" + inputTick + " baselineTick=" + baseline +
                        " rawAgeMs=" + unchecked(now - _rawInputTick) + " expectRaw=" + _expectRawInput);
                    _wakeRequested = true;
                    _requestTick = now;
                    // This callback only posts a message; it must not wait for the UI thread.
                    _requestWake();
                }
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                _armed = false;
                _disposed = true;
                _timer.Dispose();
            }
        }
    }
}
