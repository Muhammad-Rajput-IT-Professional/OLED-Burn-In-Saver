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
        Console.WriteLine("PASS: fullscreen display selection (no windows opened or screen blanking).");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
