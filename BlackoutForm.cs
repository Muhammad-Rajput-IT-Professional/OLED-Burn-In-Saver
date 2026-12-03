using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OLEDSaver
{
    public class BlackoutForm : Form
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct WINDOWPOS
        {
            public IntPtr Window, InsertAfter;
            public int X, Y, Width, Height;
            public uint Flags;
        }

        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_TOPMOST = 0x00000008;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const uint SWP_NOACTIVATE = 0x0010;

        private Action _onWakeRequested;
        private bool _isClosing = false;
        private long _showTick = 0;
        private Rectangle _targetBounds;

        public BlackoutForm(Rectangle bounds, Action onWakeRequested)
        {
            _targetBounds = bounds;
            _onWakeRequested = onWakeRequested;
            _showTick = Environment.TickCount;

            this.FormBorderStyle = FormBorderStyle.None;
            this.AutoScaleMode = AutoScaleMode.None;
            this.StartPosition = FormStartPosition.Manual;
            this.Bounds = _targetBounds;
            this.BackColor = Color.Black;
            this.TopMost = true;
            this.ShowInTaskbar = false;
            this.DoubleBuffered = true;

            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque, true);

            this.MouseDown += BlackoutForm_MouseDown;
            this.KeyDown += BlackoutForm_KeyDown;
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            DiagnosticLog.Write("panel.shown", "bounds=" + _targetBounds);
            base.OnShown(e);
            _showTick = Environment.TickCount;

            UpdatePanelBounds(_targetBounds);
        }

        internal void UpdatePanelBounds(Rectangle bounds)
        {
            _targetBounds = bounds;

            // Bypass Form.Bounds' current-desktop size clamp while a mode switch is settling.
            try
            {
                SetWindowPos(this.Handle, HWND_TOPMOST, bounds.X, bounds.Y, bounds.Width, bounds.Height,
                    SWP_NOACTIVATE | (Visible ? SWP_SHOWWINDOW : 0));
            }
            catch
            {
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x02E0) // WM_DPICHANGED: the manager owns exact physical panel bounds.
            {
                DiagnosticLog.Write("panel.dpi-changed", "bounds=" + _targetBounds);
                UpdatePanelBounds(_targetBounds);
                return;
            }
            base.WndProc(ref m);
            if (m.Msg == 0x0046 && !_isClosing) // WM_WINDOWPOSCHANGING
            {
                WINDOWPOS position = (WINDOWPOS)Marshal.PtrToStructure(m.LParam, typeof(WINDOWPOS));
                if ((position.Flags & 1) == 0)
                {
                    position.Width = _targetBounds.Width;
                    position.Height = _targetBounds.Height;
                    Marshal.StructureToPtr(position, m.LParam, false);
                }
            }
        }

        protected override void OnPaintBackground(PaintEventArgs pevent)
        {
            using (SolidBrush b = new SolidBrush(Color.Black))
            {
                pevent.Graphics.FillRectangle(b, this.ClientRectangle);
            }
        }

        private void BlackoutForm_MouseDown(object sender, MouseEventArgs e)
        {
            if (Environment.TickCount - _showTick < 300) return;
            TriggerWake("mouse-click");
        }

        private void BlackoutForm_KeyDown(object sender, KeyEventArgs e)
        {
            if (Environment.TickCount - _showTick < 300) return;
            TriggerWake("keyboard");
        }

        private void TriggerWake(string source)
        {
            if (_isClosing) return;
            _isClosing = true;
            DiagnosticLog.Write("panel.wake", "source=" + source);

            if (_onWakeRequested != null)
            {
                _onWakeRequested();
            }
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            DiagnosticLog.Write("panel.visibility", "visible=" + Visible + " bounds=" + _targetBounds);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            DiagnosticLog.Write("panel.closed", "reason=" + e.CloseReason);
            base.OnFormClosed(e);
        }
    }
}
