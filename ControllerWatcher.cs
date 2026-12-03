using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace OLEDSaver
{
    internal sealed class ControllerWatcher : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct Gamepad
        {
            public ushort Buttons;
            public byte LeftTrigger, RightTrigger;
            public short LeftX, LeftY, RightX, RightY;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct State
        {
            public uint PacketNumber;
            public Gamepad Gamepad;
        }

        internal delegate uint ReadState(uint index, out State state);

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState", ExactSpelling = true)]
        private static extern uint XInputGetState(uint index, out State state);

        private readonly object _sync = new object();
        private readonly ReadState _readState;
        private readonly Timer _timer;
        private bool _disposed;
        private bool _unavailable;
        private bool _hasActivity;
        private bool _active;
        private uint _lastActivityTick;
        private int _connectedCount;

        internal ControllerWatcher() : this(XInputGetState, true) { }

        internal ControllerWatcher(ReadState readState, bool startTimer)
        {
            _readState = readState;
            _timer = new Timer(s => Poll(), null, Timeout.Infinite, Timeout.Infinite);
            if (startTimer) _timer.Change(0, 50);
        }

        internal int ConnectedCount
        {
            get { lock (_sync) { return _connectedCount; } }
        }

        internal bool IsActive
        {
            get
            {
                lock (_sync)
                {
                    return _active && unchecked((uint)Environment.TickCount - _lastActivityTick) < 250;
                }
            }
        }

        internal TimeSpan GetIdleTime()
        {
            lock (_sync)
            {
                return _hasActivity
                    ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - _lastActivityTick))
                    : TimeSpan.MaxValue;
            }
        }

        internal static bool HasInput(Gamepad pad)
        {
            return (pad.Buttons & 0xF3FF) != 0 || pad.LeftTrigger > 30 || pad.RightTrigger > 30 ||
                OutsideDeadzone(pad.LeftX, pad.LeftY, 7849) ||
                OutsideDeadzone(pad.RightX, pad.RightY, 8689);
        }

        private static bool OutsideDeadzone(short x, short y, int deadzone)
        {
            return (long)x * x + (long)y * y > (long)deadzone * deadzone;
        }

        internal void Poll()
        {
            lock (_sync)
            {
                if (_disposed || _unavailable) return;
                int connected = 0;
                bool active = false;
                try
                {
                    for (uint index = 0; index < 4; index++)
                    {
                        State state;
                        if (_readState(index, out state) != 0) continue;
                        connected++;
                        active |= HasInput(state.Gamepad);
                    }
                }
                catch (DllNotFoundException) { _unavailable = true; }
                catch (EntryPointNotFoundException) { _unavailable = true; }
                catch (BadImageFormatException) { _unavailable = true; }
                _connectedCount = connected;
                _active = active;
                if (active)
                {
                    _hasActivity = true;
                    _lastActivityTick = unchecked((uint)Environment.TickCount);
                }
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                _disposed = true;
                _active = false;
                _timer.Dispose();
            }
        }
    }
}
