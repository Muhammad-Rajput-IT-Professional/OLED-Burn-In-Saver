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
                (GetAsyncKeyState(0x1B) & 0x8000) != 0, ControllerActive != null && ControllerActive());
        }

        internal void Check(uint now, uint inputTick, bool escapeDown, bool controllerActive = false)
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

                bool settling = unchecked(now - _startTick) < 1500;
                bool rawInputArriving = _expectRawInput && unchecked(now - _rawInputTick) < 250;
                bool inputChanged = inputTick != 0 &&
                    unchecked(now - inputTick) < unchecked(now - _inputTick);
                if (settling || rawInputArriving)
                {
                    _inputTick = inputTick;
                }

                // Dock/DPI changes and game cursor warps can change coordinates without input.
                // Never use cursor position alone as evidence that the user wants to wake.
                if (escapeDown || (!settling && controllerActive) ||
                    (!settling && !rawInputArriving && inputChanged))
                {
                    DiagnosticLog.Write("watchdog.wake", "source=" +
                        (escapeDown ? "escape" : controllerActive ? "controller" : "windows-last-input") +
                        " elapsedMs=" + unchecked(now - _startTick) +
                        " inputTick=" + inputTick + " baselineTick=" + _inputTick +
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
