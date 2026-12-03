using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OLEDSaver
{
    public sealed class MouseActivityEventArgs : EventArgs
    {
        public int DeltaX { get; private set; }
        public int DeltaY { get; private set; }
        public bool ButtonOrWheel { get; private set; }
        public string Source { get; private set; }

        public MouseActivityEventArgs(int deltaX, int deltaY, bool buttonOrWheel, string source = "mouse")
        {
            DeltaX = deltaX;
            DeltaY = deltaY;
            ButtonOrWheel = buttonOrWheel;
            Source = source;
        }
    }

    public class InputWatcher : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTHEADER
        {
            public uint Type;
            public uint Size;
            public IntPtr Device;
            public IntPtr WParam;
        }

        [StructLayout(LayoutKind.Explicit, Size = 24)]
        private struct RAWMOUSE
        {
            [FieldOffset(0)] public ushort Flags;
            [FieldOffset(4)] public ushort ButtonFlags;
            [FieldOffset(12)] public int LastX;
            [FieldOffset(16)] public int LastY;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RAWINPUTDEVICE
        {
            public ushort usUsagePage;
            public ushort usUsage;
            public uint dwFlags;
            public IntPtr hwndTarget;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
        }

        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_INPUT = 0x00FF;
        private const uint RIDEV_INPUTSINK = 0x00000100;
        private const uint RID_INPUT = 0x10000003;

        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        [DllImport("user32.dll")]
        private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] pRawInputDevices, uint uiNumDevices, uint cbSize);

        [DllImport("user32.dll")]
        private static extern uint GetRawInputData(IntPtr rawInput, uint command, IntPtr data, ref uint size, uint headerSize);

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out POINT lpPoint);

        private IntPtr _hookId = IntPtr.Zero;
        private LowLevelKeyboardProc _proc;
        private uint _lastKeyboardTick;
        private uint _lastMouseTick;
        private bool _rawInputRegistered;
        private readonly Dictionary<IntPtr, Point> _absoluteMousePositions = new Dictionary<IntPtr, Point>();
        private Rectangle _absoluteMouseBounds;
        private bool _isDisposed = false;

        public event EventHandler KeyboardActivityDetected;
        public event EventHandler<MouseActivityEventArgs> MouseActivityDetected;
        public bool IsRawInputRegistered { get { return _rawInputRegistered; } }
        public string LastKeyboardSource { get; private set; }

        public InputWatcher(IntPtr windowHandle)
        {
            ResetTimer();
            RegisterInput(windowHandle);

            // Keep a keyboard fallback if raw input registration fails.
            _proc = HookCallback;
            try
            {
                using (var curProcess = System.Diagnostics.Process.GetCurrentProcess())
                using (var curModule = curProcess.MainModule)
                {
                    _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(curModule.ModuleName), 0);
                }
            }
            catch
            {
            }
        }

        public void RegisterInput(IntPtr windowHandle)
        {
            try
            {
                RAWINPUTDEVICE[] rid = new RAWINPUTDEVICE[2];
                rid[0].usUsagePage = rid[1].usUsagePage = 0x01;
                rid[0].usUsage = 0x06;
                rid[1].usUsage = 0x02;
                rid[0].dwFlags = rid[1].dwFlags = RIDEV_INPUTSINK;
                rid[0].hwndTarget = rid[1].hwndTarget = windowHandle;
                _rawInputRegistered = RegisterRawInputDevices(rid, 2, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
                DiagnosticLog.Write("input.registration", "raw=" + _rawInputRegistered);
            }
            catch
            {
            }
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && (wParam.ToInt32() == WM_KEYDOWN || wParam.ToInt32() == WM_SYSKEYDOWN) &&
                (Marshal.ReadInt32(lParam, 8) & 0x12) == 0)
            {
                NotifyKeyboardActivity("keyboard-hook");
            }
            return CallNextHookEx(_hookId, nCode, wParam, lParam);
        }

        public void ProcessWndProc(ref Message m)
        {
            if (m.Msg != WM_INPUT) return;
            uint headerSize = (uint)Marshal.SizeOf(typeof(RAWINPUTHEADER));
            uint size = 0;
            if (GetRawInputData(m.LParam, RID_INPUT, IntPtr.Zero, ref size, headerSize) != 0 ||
                size < headerSize || size > 65536) return;

            IntPtr data = Marshal.AllocHGlobal((int)size);
            try
            {
                if (GetRawInputData(m.LParam, RID_INPUT, data, ref size, headerSize) != size) return;
                ProcessRawInput(data, size);
            }
            finally
            {
                Marshal.FreeHGlobal(data);
            }
        }

        internal void ProcessRawInput(IntPtr data, uint size)
        {
            int headerSize = Marshal.SizeOf(typeof(RAWINPUTHEADER));
            if (size < headerSize) return;
            RAWINPUTHEADER header = (RAWINPUTHEADER)Marshal.PtrToStructure(data, typeof(RAWINPUTHEADER));
            IntPtr body = IntPtr.Add(data, headerSize);
            if (header.Type == 1 && size >= headerSize + 16)
            {
                // RI_KEY_BREAK is a release, including the blackout hotkey settling.
                if ((Marshal.ReadInt16(body, 2) & 1) == 0) NotifyKeyboardActivity("raw-keyboard");
            }
            else if (header.Type == 0 && size >= headerSize + 24)
            {
                RAWMOUSE mouse = (RAWMOUSE)Marshal.PtrToStructure(body, typeof(RAWMOUSE));
                int dx = mouse.LastX;
                int dy = mouse.LastY;
                if ((mouse.Flags & 1) != 0)
                {
                    Rectangle bounds = (mouse.Flags & 2) != 0
                        ? SystemInformation.VirtualScreen : Screen.PrimaryScreen.Bounds;
                    if (bounds != _absoluteMouseBounds || (mouse.Flags & 4) != 0)
                    {
                        ResetMousePosition();
                        _absoluteMouseBounds = bounds;
                    }
                    Point current = new Point((int)((long)dx * bounds.Width / 65535),
                        (int)((long)dy * bounds.Height / 65535));
                    Point previous;
                    if (!_absoluteMousePositions.TryGetValue(header.Device, out previous)) previous = current;
                    _absoluteMousePositions[header.Device] = current;
                    dx = current.X - previous.X;
                    dy = current.Y - previous.Y;
                }
                NotifyMouseActivity(dx, dy, (mouse.ButtonFlags & 0x0D55) != 0,
                    (mouse.Flags & 1) != 0 ? "raw-mouse-absolute" : "raw-mouse-relative");
            }
        }

        public void ResetMousePosition()
        {
            _absoluteMousePositions.Clear();
        }

        public void NotifyKeyboardActivity(string source = "keyboard")
        {
            LastKeyboardSource = source;
            _lastKeyboardTick = unchecked((uint)Environment.TickCount);
            if (KeyboardActivityDetected != null)
            {
                KeyboardActivityDetected(this, EventArgs.Empty);
            }
        }

        public void NotifyMouseActivity(int deltaX, int deltaY, bool buttonOrWheel, string source = "mouse")
        {
            if (deltaX == 0 && deltaY == 0 && !buttonOrWheel) return;
            _lastMouseTick = unchecked((uint)Environment.TickCount);
            if (MouseActivityDetected != null)
            {
                MouseActivityDetected(this, new MouseActivityEventArgs(deltaX, deltaY, buttonOrWheel, source));
            }
        }

        public TimeSpan GetKeyboardIdleTime()
        {
            return TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - _lastKeyboardTick));
        }

        public TimeSpan GetSystemInputIdleTime()
        {
            uint now = unchecked((uint)Environment.TickCount);
            uint idle = Math.Min(unchecked(now - _lastKeyboardTick), unchecked(now - _lastMouseTick));
            // Game cursor warps are not physical mouse activity.
            if (_rawInputRegistered) return TimeSpan.FromMilliseconds(idle);
            LASTINPUTINFO lii = new LASTINPUTINFO();
            lii.cbSize = (uint)Marshal.SizeOf(lii);
            if (GetLastInputInfo(ref lii))
            {
                uint diff = Math.Min(idle, unchecked(now - lii.dwTime));
                return TimeSpan.FromMilliseconds(diff);
            }
            return TimeSpan.FromMilliseconds(idle);
        }

        public void ResetTimer()
        {
            _lastKeyboardTick = unchecked((uint)Environment.TickCount);
            _lastMouseTick = _lastKeyboardTick;
        }

        public void Dispose()
        {
            if (!_isDisposed)
            {
                _isDisposed = true;
                if (_hookId != IntPtr.Zero)
                {
                    UnhookWindowsHookEx(_hookId);
                    _hookId = IntPtr.Zero;
                }
            }
            GC.SuppressFinalize(this);
        }

        ~InputWatcher()
        {
            Dispose();
        }
    }
}
