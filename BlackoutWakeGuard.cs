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
        private bool[] _pressedInput;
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

        internal void Begin(uint now, uint inputTick, bool expectRawInput, bool[] pressedInput = null)
        {
            lock (_sync)
            {
                if (_disposed) return;
                _startTick = _rawInputTick = now;
                _inputTick = inputTick;
                _expectRawInput = expectRawInput;
                _pressedInput = pressedInput == null ? ReadPressedInput() : (bool[])pressedInput.Clone();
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
                _pressedInput = null;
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
            lock (_sync)
            {
                if (!_armed || _disposed) return;
                bool[] pressed = ReadPressedInput();
                uint inputTick = ReadInputTick();
                CheckPolledInput(unchecked((uint)Environment.TickCount), inputTick, pressed,
                    ControllerActive != null && ControllerActive());
            }
        }

        private static bool[] ReadPressedInput()
        {
            bool[] pressed = new bool[255];
            for (int key = 1; key < 255; key++)
            {
                pressed[key] = (GetAsyncKeyState(key) & 0x8000) != 0;
            }
            return pressed;
        }

        internal void CheckPolledInput(uint now, uint inputTick, bool[] pressed, bool controllerActive = false)
        {
            lock (_sync)
            {
                if (!_armed || _disposed) return;
                bool newPress = false;
                for (int key = 1; key < pressed.Length; key++)
                    if (pressed[key] && _pressedInput != null && !_pressedInput[key]) newPress = true;
                // Remember only the current state, including during settling/raw-input suppression.
                _pressedInput = (bool[])pressed.Clone();
                Check(now, inputTick, pressed[0x1B], controllerActive, newPress);
            }
        }

        internal void Check(uint now, uint inputTick, bool escapeDown, bool controllerActive = false,
            bool newPress = false)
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
                bool confirmedInput = fallbackCandidate && inputAge <= 250 && newPress;
                _inputTick = inputTick;
                if (!settling && !rawInputArriving && inputTick != baseline && !confirmedInput)
                {
                    DiagnosticLog.Write("watchdog.input-ignored",
                        "reason=" + (!fallbackCandidate || inputAge > 250 ? "stale-timestamp" : "no-new-press") +
                        " nowTick=" + now + " inputTick=" + inputTick + " inputAgeMs=" + inputAge +
                        " elapsedMs=" + elapsed);
                }

                // Dock/DPI changes and game cursor warps can change coordinates without input.
                // Neither cursor position nor Windows input timestamps alone prove user activity.
                if (escapeDown || (!settling && controllerActive) ||
                    confirmedInput)
                {
                    DiagnosticLog.Write("watchdog.wake", "source=" +
                        (escapeDown ? "escape" : controllerActive ? "controller" : "windows-input-press-edge") +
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
                _pressedInput = null;
                _disposed = true;
                _timer.Dispose();
            }
        }
    }
}
