using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using OLEDSaver;

internal static class LayoutTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    internal static void Run()
    {
        using (MainForm form = new MainForm(true))
        {
            form.ApplyUiDpi(96);
            int[] dpis = { 120, 144, 192, 288, 96, 192, 96 };
            foreach (int dpi in dpis)
            {
                form.ApplyUiDpi(dpi);
                VerifyControls(form, dpi);
                Assert(Math.Abs(form.Font.Size - 9.5f * dpi / 72f) < 0.1f,
                    "Font size must match DPI, not cumulative native scaling.");
                TestViewport(form, dpi);
            }
            IntPtr rect = Marshal.AllocHGlobal(16);
            try
            {
                Rectangle workingArea = Screen.PrimaryScreen.WorkingArea;
                Rectangle suggested = new Rectangle(workingArea.Location,
                    new Size(Math.Min(1500, workingArea.Width), workingArea.Height));
                Marshal.Copy(new int[] { suggested.Left, suggested.Top, suggested.Right, suggested.Bottom }, 0, rect, 4);
                SendMessage(form.Handle, 0x02E0, new IntPtr(192 | (192 << 16)), rect);
                VerifyControls(form, 192);
                Assert(form.Bounds == suggested,
                    "A monitor DPI change must apply Windows' suggested window bounds: " + form.Bounds);
                TestViewport(form, 192);
                VerifyControls(form, 192);
            }
            finally { Marshal.FreeHGlobal(rect); }
            Assert(!form.Visible, "Layout tests must not show the saver or blank any screens.");
        }
        using (MainForm startup = new MainForm(false))
        {
            startup.Show();
            Application.DoEvents();
            int dpi = (int)GetDpiForWindow(startup.Handle);
            Assert(Math.Abs(startup.Font.Size - 9.5f * dpi / 72f) < 0.1f,
                "Real per-monitor-aware startup must scale fonts exactly once.");
            VerifyControls(startup, dpi);
            TestViewport(startup, dpi);
            startup.WindowState = FormWindowState.Maximized;
            Application.DoEvents();
            VerifyViewport(startup, dpi);
            VerifyControls(startup, dpi);
            startup.WindowState = FormWindowState.Normal;
            Application.DoEvents();
            VerifyViewport(startup, dpi);
            startup.Hide();
        }
        Console.WriteLine("PASS: DPI-aware startup, 125/150/200/300% GUI scaling, absolute geometry/fonts, maximize/restore, scrolled resizing and 1440p/4K viewports.");
    }

    private static void TestViewport(MainForm form, int dpi)
    {
        foreach (Size size in new Size[] { new Size(2560, 1400), new Size(3840, 2100) })
        {
            form.ClientSize = size;
            form.PerformLayout();
            VerifyViewport(form, dpi);
            foreach (Control control in form.Controls)
            {
                Panel panel = control as Panel;
                if (panel == null || !panel.AutoScroll) continue;
                panel.AutoScrollPosition = new Point(0, 400);
                form.ClientSize = new Size(size.Width - 100, size.Height - 100);
                form.PerformLayout();
                VerifyViewport(form, dpi);
                panel.AutoScrollPosition = Point.Empty;
            }
        }
    }

    private static void VerifyViewport(MainForm form, int dpi)
    {
        Panel header = null, content = null;
        foreach (Control control in form.Controls)
        {
            Panel panel = control as Panel;
            if (panel == null) continue;
            if (panel.AutoScroll) content = panel;
            else header = panel;
        }
        Assert(header.Width == form.ClientSize.Width && content.Width == form.ClientSize.Width &&
            content.Bottom == form.ClientSize.Height && content.Top == header.Bottom,
            "Header/content must fill the resized or maximized client area.");
        int margin = (int)Math.Round(24f * dpi / 96f);
        foreach (Control card in content.Controls)
            Assert(Math.Abs(card.Width - (content.ClientSize.Width - margin * 2)) <= 1,
                "Cards must track viewport width after resize/scroll.");
    }

    private static void VerifyControls(Control parent, int dpi)
    {
        List<Button> buttons = new List<Button>();
        foreach (Control child in parent.Controls)
        {
            Button button = child as Button;
            if (button != null)
            {
                Assert(Math.Abs(button.Font.Size - 9f * dpi / 72f) < 0.1f,
                    "Button font must scale exactly once: " + button.Text);
                if (button.Text.Contains("Blackout Now"))
                    Assert(button.Width == (int)Math.Round(160f * dpi / 96f) &&
                        button.Height == (int)Math.Round(36f * dpi / 96f),
                        "Button geometry must scale exactly once.");
                Size text = TextRenderer.MeasureText(button.Text, button.Font);
                Assert(button.ClientSize.Height >= text.Height + 2,
                    "Button text clipped at DPI " + dpi + ": " + button.Text);
                Assert(button.ClientSize.Width >= text.Width,
                    "Button width clipped at DPI " + dpi + ": " + button.Text);
                Assert(parent.ClientRectangle.Contains(button.Bounds),
                    "Button outside card at DPI " + dpi + ": " + button.Text);
                foreach (Button previous in buttons)
                    Assert(!previous.Bounds.IntersectsWith(button.Bounds),
                        "Buttons overlap at DPI " + dpi + ": " + button.Text);
                buttons.Add(button);
            }
            Label label = child as Label;
            if (label != null && label.Text.Contains("ACTIVE"))
            {
                Size text = TextRenderer.MeasureText(label.Text, label.Font);
                Assert(label.ClientSize.Height >= text.Height && label.ClientSize.Width >= text.Width,
                    "Status badge clipped at DPI " + dpi);
            }
            if (child is Panel && parent is Panel && !((Panel)parent).AutoScroll)
                Assert(child.Bottom <= parent.ClientSize.Height, "Nested panel clipped at DPI " + dpi);
            VerifyControls(child, dpi);
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
