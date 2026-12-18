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
                foreach (Control panel in form.Controls) panel.Width = 3840;
                VerifyControls(form, 192);
            }
            finally { Marshal.FreeHGlobal(rect); }
            Assert(!form.Visible, "Layout tests must not show the saver or blank any screens.");
        }
        Console.WriteLine("PASS: 125/150/200/300% GUI scaling, button text, status badge, card containment, DPI transitions and 4K resizing.");
    }

    private static void VerifyControls(Control parent, int dpi)
    {
        List<Button> buttons = new List<Button>();
        foreach (Control child in parent.Controls)
        {
            Button button = child as Button;
            if (button != null)
            {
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
}
