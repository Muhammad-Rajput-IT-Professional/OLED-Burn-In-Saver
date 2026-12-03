using System;
using System.Collections.Generic;
using System.Drawing;
using OLEDSaver;

internal static class FullscreenTests
{
    internal static void Run()
    {
        Rectangle primary = new Rectangle(0, 0, 2560, 1440);
        Rectangle secondary = new Rectangle(-1920, 0, 1920, 1080);
        List<Rectangle> selected = new List<Rectangle> { primary };
        Assert(BlackoutManager.CoversSelectedDisplay(primary, selected),
            "Borderless fullscreen must release the selected display.");
        Assert(BlackoutManager.CoversSelectedDisplay(new Rectangle(-8, -8, 2576, 1456), selected),
            "Fullscreen windows extending beyond the display must be handled.");
        Assert(!BlackoutManager.CoversSelectedDisplay(new Rectangle(100, 100, 1280, 720), selected),
            "Ordinary windowed apps must not be minimized.");
        Assert(!BlackoutManager.CoversSelectedDisplay(secondary, selected),
            "Fullscreen on an unselected display must be left alone.");
        Assert(!BlackoutManager.CoversSelectedDisplay(new Rectangle(0, 0, 2560, 1400), selected),
            "A maximized window leaving the taskbar visible must be left alone.");
        Assert(BlackoutManager.CoversSelectedDisplay(secondary, new List<Rectangle> { secondary }),
            "Selected displays with negative coordinates must be handled.");
        Assert(!BlackoutManager.CoversSelectedDisplay(primary, new List<Rectangle>()),
            "No selected displays must not minimize an app.");
        TestResolutionChanges();
        Console.WriteLine("PASS: fullscreen display selection (no windows opened or screen blanking).");
    }

    private static void TestResolutionChanges()
    {
        const string tv = @"\\.\DISPLAY1";
        const string external = @"\\.\DISPLAY2";
        List<string> selected = new List<string> { tv };
        Dictionary<string, Rectangle> current = new Dictionary<string, Rectangle>
        {
            { tv, new Rectangle(0, 0, 1920, 1080) },
            { external, new Rectangle(-1920, 0, 1920, 1080) }
        };
        Rectangle before = BlackoutManager.SelectDisplayBounds(current, selected, false)[tv];
        AssertCovered(before);
        current[tv] = new Rectangle(0, 0, 3840, 2160);
        Dictionary<string, Rectangle> after = BlackoutManager.SelectDisplayBounds(current, selected, false);
        Assert(after.Count == 1 && after[tv].Width == 3840, "Selection must follow monitor identity from 1080p to 4K.");
        AssertCovered(after[tv]);
        current[external] = new Rectangle(-2560, -200, 2560, 1441);
        AssertCovered(current[external]);
        Assert(BlackoutManager.SelectDisplayBounds(current, selected, true).Count == 2,
            "All-display mode must cover dock displays as they appear.");
        current.Remove(tv);
        Assert(BlackoutManager.SelectDisplayBounds(current, selected, false).Count == 0,
            "Disconnecting a selected monitor must not black out an unselected monitor.");
        current[tv] = new Rectangle(0, 0, 3840, 2160);
        Assert(BlackoutManager.SelectDisplayBounds(current, selected, false).ContainsKey(tv),
            "A reconnected selected monitor must be covered again.");

        using (BlackoutForm panel = new BlackoutForm(before, delegate { }))
        {
            panel.UpdatePanelBounds(new Rectangle(0, 1080, 3840, 1080));
            Assert(panel.Bounds == new Rectangle(0, 1080, 3840, 1080),
                "Existing panel windows must accept new physical 4K bounds. Actual: " + panel.Bounds);
            Assert(panel.AutoScaleMode == System.Windows.Forms.AutoScaleMode.None,
                "Panel coordinates must not be scaled a second time by WinForms.");
            panel.UpdatePanelBounds(new Rectangle(-2560, -200, 2560, 720));
            Assert(panel.Bounds == new Rectangle(-2560, -200, 2560, 720) && !panel.Visible,
                "A panel must reposition across dock monitors without becoming visible in tests.");
        }
        Assert(DisplayHelper.GetCurrentMonitorBounds().Count > 0, "Live native monitor enumeration must succeed.");
    }

    private static void AssertCovered(Rectangle display)
    {
        Rectangle[] panels = BlackoutManager.GetPanelBounds(display);
        Assert(panels.Length == 2 && Rectangle.Union(panels[0], panels[1]) == display &&
            Rectangle.Intersect(panels[0], panels[1]).Height == 0 &&
            panels[0].Bottom == panels[1].Top &&
            panels[0].Width == display.Width && panels[1].Width == display.Width,
            "Panels must cover every physical pixel, including negative origins and odd heights.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
