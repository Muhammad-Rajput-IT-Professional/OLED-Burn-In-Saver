using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OLEDSaver
{
    public class BlackoutManager : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr GetShellWindow();

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindowAsync(IntPtr hWnd, int command);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, int message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);

        private static readonly IntPtr HWND_BROADCAST = new IntPtr(0xFFFF);
        private const int WM_SYSCOMMAND = 0x0112;
        private const int SC_MONITORPOWER = 0xF170;
        private const int MONITOR_OFF = 2;
        private const uint MOUSEEVENTF_MOVE = 0x0001;
        private const int SW_RESTORE = 9;
        private const int SW_MINIMIZE = 6;

        private List<BlackoutForm> _activeForms = new List<BlackoutForm>();
        private readonly Dictionary<string, BlackoutForm[]> _displayPanels =
            new Dictionary<string, BlackoutForm[]>(StringComparer.OrdinalIgnoreCase);
        private List<string> _targetDevices = new List<string>();
        private bool _targetAllDisplays;
        private readonly Timer _displayTimer;
        private bool _refreshingDisplays;
        private IntPtr _minimizedFullscreenWindow = IntPtr.Zero;
        internal const int WM_WAKE_BLACKOUT = 0x8001;
        private BlackoutWakeGuard _wakeGuard;
        private int _sensitivityPixels = 10;
        private long _mouseDeltaX;
        private long _mouseDeltaY;
        private bool _isCursorHidden = false;
        private bool _isHardwarePowerOff = false;
        private IntPtr _hostHwnd = IntPtr.Zero;
        private long _blackoutStartTick = 0;
        private uint _lastDiagnosticTick;
        private const int GRACE_PERIOD_MS = 1500; // 1.5s grace period to ignore click settling and synthetic events
        private object _lock = new object();

        public bool IsBlackoutActive { get; private set; }
        public bool IsHardwarePowerOff { get { return _isHardwarePowerOff; } }
        public bool UseRawMouseInput { get; set; }
        internal Func<bool> ControllerActive
        {
            set { _wakeGuard.ControllerActive = value; }
        }

        public event EventHandler BlackoutStarted;
        public event EventHandler BlackoutEnded;

        public BlackoutManager(IntPtr hostHwnd)
        {
            _hostHwnd = hostHwnd;
            _wakeGuard = new BlackoutWakeGuard(
                () =>
                {
                    if (!PostMessage(_hostHwnd, WM_WAKE_BLACKOUT, IntPtr.Zero, IntPtr.Zero))
                        DiagnosticLog.Write("watchdog.post-failed", "");
                },
                () => System.Diagnostics.Process.GetCurrentProcess().Kill());
            _displayTimer = new Timer();
            _displayTimer.Interval = 250;
            _displayTimer.Tick += (s, e) => RefreshDisplayBounds();
        }

        public void UpdateHostWindow(IntPtr hostHwnd)
        {
            _hostHwnd = hostHwnd;
        }

        public void StartAction(string screenAction, List<string> targetDevices, bool allDisplays, int sensitivityPixels)
        {
            lock (_lock)
            {
                if (IsBlackoutActive) return;
                IsBlackoutActive = true;
                _sensitivityPixels = Math.Max(4, sensitivityPixels);
                _mouseDeltaX = _mouseDeltaY = 0;
                _blackoutStartTick = Environment.TickCount;
                _lastDiagnosticTick = unchecked((uint)Environment.TickCount);
                _isHardwarePowerOff = (screenAction == "HardwarePowerOff");
                DiagnosticLog.Write("blackout.start", "action=" + screenAction + " sensitivity=" +
                    _sensitivityPixels + " raw=" + UseRawMouseInput + " allDisplays=" + allDisplays +
                    " selectedCount=" + targetDevices.Count);
                _wakeGuard.Start(UseRawMouseInput);

                if (_isHardwarePowerOff)
                {
                    // Hardware Screen Power Off (Standby / No Signal)
                    // Windows GPU stops sending video signal to all displays.
                    // We run on a 350ms delay so the physical mouse button release
                    // has completely settled and does not abort display sleep!
                    System.Threading.ThreadPool.QueueUserWorkItem((state) =>
                    {
                        System.Threading.Thread.Sleep(350);
                        try
                        {
                            SendMessage(HWND_BROADCAST, WM_SYSCOMMAND, (IntPtr)SC_MONITORPOWER, (IntPtr)MONITOR_OFF);
                        }
                        catch
                        {
                        }
                    });
                }
                else
                {
                    _targetDevices = new List<string>(targetDevices);
                    _targetAllDisplays = allDisplays;
                    Dictionary<string, Rectangle> current = DisplayHelper.GetCurrentMonitorBounds();
                    List<Rectangle> targetScreenBounds = new List<Rectangle>(
                        SelectDisplayBounds(current, _targetDevices, _targetAllDisplays).Values);
                    MinimizeFullscreenWindow(targetScreenBounds);
                    RefreshDisplayBounds();
                    _displayTimer.Start();

                    if (!_isCursorHidden)
                    {
                        Cursor.Hide();
                        _isCursorHidden = true;
                    }
                }

                if (BlackoutStarted != null)
                {
                    BlackoutStarted(this, EventArgs.Empty);
                }
            }
        }

        public void RequestWakeUp()
        {
            RequestWakeUp("unspecified");
        }

        public void RequestWakeUp(string reason)
        {
            lock (_lock)
            {
                if (!IsBlackoutActive) return;
                DiagnosticLog.Write("blackout.wake", "source=" + reason + " elapsedMs=" +
                    unchecked((uint)Environment.TickCount - (uint)_blackoutStartTick) + " panels=" + _activeForms.Count);
                _displayTimer.Stop();

                // Close all blackout forms
                foreach (BlackoutForm form in _activeForms)
                {
                    try
                    {
                        form.Close();
                        form.Dispose();
                    }
                    catch (Exception ex)
                    {
                        DiagnosticLog.Write("panel.close-failed", "type=" + ex.GetType().Name);
                    }
                }
                _activeForms.Clear();
                _displayPanels.Clear();

                if (_isCursorHidden)
                {
                    Cursor.Show();
                    _isCursorHidden = false;
                }

                _wakeGuard.Stop();
                IsBlackoutActive = false;

                if (_minimizedFullscreenWindow != IntPtr.Zero)
                {
                    IntPtr fullscreenWindow = _minimizedFullscreenWindow;
                    _minimizedFullscreenWindow = IntPtr.Zero;
                    if (IsIconic(fullscreenWindow))
                    {
                        ShowWindowAsync(fullscreenWindow, SW_RESTORE);
                        SetForegroundWindow(fullscreenWindow);
                    }
                }

                if (_isHardwarePowerOff)
                {
                    // Wake hardware monitors smoothly by simulating a 1-pixel micro-jitter.
                    // This triggers the Windows kernel power manager to wake up all displays naturally,
                    // without driver renegotiation loops or DWM crashes!
                    try
                    {
                        mouse_event(MOUSEEVENTF_MOVE, 0, 1, 0, UIntPtr.Zero);
                        System.Threading.Thread.Sleep(20);
                        mouse_event(MOUSEEVENTF_MOVE, 0, unchecked((uint)-1), 0, UIntPtr.Zero);
                    }
                    catch
                    {
                    }
                    _isHardwarePowerOff = false;
                }

                if (BlackoutEnded != null)
                {
                    BlackoutEnded(this, EventArgs.Empty);
                }
                DiagnosticLog.Write("blackout.ended", "");
            }
        }

        public void HandleMouseActivity(MouseActivityEventArgs e)
        {
            _wakeGuard.NoteRawInput();
            if (!IsBlackoutActive) return;
            if (unchecked((uint)Environment.TickCount - (uint)_blackoutStartTick) < GRACE_PERIOD_MS) return;
            _mouseDeltaX += e.DeltaX;
            _mouseDeltaY += e.DeltaY;
            if (e.ButtonOrWheel || Math.Abs(_mouseDeltaX) >= _sensitivityPixels ||
                Math.Abs(_mouseDeltaY) >= _sensitivityPixels)
            {
                RequestWakeUp(e.Source + " dx=" + _mouseDeltaX + " dy=" + _mouseDeltaY +
                    " buttonOrWheel=" + e.ButtonOrWheel);
            }
        }

        internal static Dictionary<string, Rectangle> SelectDisplayBounds(
            Dictionary<string, Rectangle> current, List<string> targetDevices, bool allDisplays)
        {
            Dictionary<string, Rectangle> selected = new Dictionary<string, Rectangle>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, Rectangle> display in current)
            {
                if (allDisplays || targetDevices.Exists(id =>
                    string.Equals(id, display.Key, StringComparison.OrdinalIgnoreCase)))
                {
                    selected.Add(display.Key, display.Value);
                }
            }
            return selected;
        }

        internal static Rectangle[] GetPanelBounds(Rectangle bounds)
        {
            int topHeight = bounds.Height / 2;
            return new Rectangle[]
            {
                new Rectangle(bounds.X, bounds.Y, bounds.Width, topHeight),
                new Rectangle(bounds.X, bounds.Y + topHeight, bounds.Width, bounds.Height - topHeight)
            };
        }

        public void RefreshDisplayBounds()
        {
            if (!IsBlackoutActive || _isHardwarePowerOff || _refreshingDisplays) return;
            _refreshingDisplays = true;
            try
            {
                RefreshDisplayBoundsCore();
            }
            finally
            {
                _refreshingDisplays = false;
            }
        }

        private void RefreshDisplayBoundsCore()
        {
            uint now = unchecked((uint)Environment.TickCount);
            if (DiagnosticLog.Enabled && unchecked(now - _lastDiagnosticTick) >= 5000)
            {
                _lastDiagnosticTick = now;
                int visible = 0;
                foreach (BlackoutForm panel in _activeForms)
                    if (!panel.IsDisposed && panel.Visible) visible++;
                DiagnosticLog.Write("blackout.heartbeat", "active=" + IsBlackoutActive +
                    " panels=" + _activeForms.Count + " visible=" + visible);
            }
            Dictionary<string, Rectangle> current = DisplayHelper.GetCurrentMonitorBounds();
            // A transient enumeration failure must not uncover existing black panels.
            if (current.Count == 0) return;
            Dictionary<string, Rectangle> selected = SelectDisplayBounds(current, _targetDevices, _targetAllDisplays);
            foreach (KeyValuePair<string, Rectangle> display in selected)
            {
                Rectangle[] bounds = GetPanelBounds(display.Value);
                BlackoutForm[] panels;
                if (!_displayPanels.TryGetValue(display.Key, out panels))
                {
                    DiagnosticLog.Write("display.cover", "display=" + display.Key + " bounds=" + display.Value);
                    panels = new BlackoutForm[2];
                    for (int i = 0; i < panels.Length; i++)
                    {
                        panels[i] = new BlackoutForm(bounds[i], () => RequestWakeUp("overlay-panel-input"));
                        _activeForms.Add(panels[i]);
                        panels[i].Show();
                    }
                    _displayPanels.Add(display.Key, panels);
                }
                else
                {
                    for (int i = 0; i < panels.Length; i++)
                    {
                        if (panels[i].Bounds != bounds[i])
                        {
                            DiagnosticLog.Write("display.resize", "display=" + display.Key + " from=" +
                                panels[i].Bounds + " to=" + bounds[i]);
                            panels[i].UpdatePanelBounds(bounds[i]);
                        }
                    }
                }
            }
            foreach (string device in new List<string>(_displayPanels.Keys))
            {
                if (selected.ContainsKey(device)) continue;
                DiagnosticLog.Write("display.removed", "display=" + device);
                foreach (BlackoutForm form in _displayPanels[device])
                {
                    _activeForms.Remove(form);
                    form.Dispose();
                }
                _displayPanels.Remove(device);
            }
        }

        public void HandleKeyboardActivity(string source = "keyboard")
        {
            _wakeGuard.NoteRawInput();
            if (IsBlackoutActive &&
                unchecked((uint)Environment.TickCount - (uint)_blackoutStartTick) >= 300)
            {
                RequestWakeUp(source);
            }
        }

        private void MinimizeFullscreenWindow(List<Rectangle> targetScreenBounds)
        {
            IntPtr foreground = GetForegroundWindow();
            RECT rect;
            if (foreground == IntPtr.Zero || foreground == GetShellWindow() ||
                IsIconic(foreground) || !GetWindowRect(foreground, out rect)) return;

            Rectangle windowBounds = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
            if (!CoversSelectedDisplay(windowBounds, targetScreenBounds)) return;

            // Release exclusive fullscreen without making a black panel itself
            // fullscreen, which would suppress notification sounds.
            _minimizedFullscreenWindow = foreground;
            DiagnosticLog.Write("fullscreen.minimize", "bounds=" + windowBounds);
            ShowWindowAsync(foreground, SW_MINIMIZE);
        }

        internal static bool CoversSelectedDisplay(Rectangle windowBounds, List<Rectangle> targetScreenBounds)
        {
            foreach (Rectangle bounds in targetScreenBounds)
            {
                if (windowBounds.Contains(bounds)) return true;
            }
            return false;
        }

        public void Dispose()
        {
            RequestWakeUp("shutdown");
            _displayTimer.Dispose();
            _wakeGuard.Dispose();
        }
    }
}
