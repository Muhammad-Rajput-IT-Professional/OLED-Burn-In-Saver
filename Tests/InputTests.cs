using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Windows.Forms;
using OLEDSaver;

internal static class InputTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    internal static void Run()
    {
        InputWatcher watcher = (InputWatcher)FormatterServices.GetUninitializedObject(typeof(InputWatcher));
        typeof(InputWatcher).GetField("_absoluteMousePositions", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(watcher, new Dictionary<IntPtr, Point>());
        int keyboardEvents = 0;
        int mouseEvents = 0;
        MouseActivityEventArgs lastMouse = null;
        watcher.KeyboardActivityDetected += delegate { keyboardEvents++; };
        watcher.MouseActivityDetected += delegate(object sender, MouseActivityEventArgs e) { mouseEvents++; lastMouse = e; };
        int headerSize = 8 + 2 * IntPtr.Size;
        IntPtr packet = Marshal.AllocHGlobal(headerSize + 24);
        try
        {
            OLEDSaver.Environment.TestTickCount = 1000;
            watcher.ResetTimer();
            typeof(InputWatcher).GetField("_rawInputRegistered", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(watcher, true);
            for (int i = 0; i < headerSize + 24; i++) Marshal.WriteByte(packet, i, 0);
            Marshal.WriteInt32(packet, 0, 0);
            Marshal.WriteInt32(packet, headerSize + 12, 12);
            OLEDSaver.Environment.TestTickCount = 2000;
            watcher.ProcessRawInput(packet, (uint)(headerSize + 24));
            Assert(mouseEvents == 1 && keyboardEvents == 0 && lastMouse.DeltaX == 12,
                "Captured relative mouse movement must raise mouse, not keyboard, activity.");
            Assert(watcher.GetSystemInputIdleTime().TotalMilliseconds == 0 &&
                watcher.GetKeyboardIdleTime().TotalMilliseconds == 1000,
                "Mouse input must reset combined idle without resetting keyboard-only idle.");

            Marshal.WriteInt32(packet, headerSize + 12, 0);
            Marshal.WriteInt16(packet, headerSize + 4, 2);
            watcher.ProcessRawInput(packet, (uint)(headerSize + 24));
            Assert(mouseEvents == 1, "Releasing the blackout click must not wake the screen.");
            Marshal.WriteInt16(packet, headerSize + 4, 1);
            watcher.ProcessRawInput(packet, (uint)(headerSize + 24));
            Assert(mouseEvents == 2 && lastMouse.ButtonOrWheel, "Physical clicks must wake without cursor movement.");

            Marshal.WriteInt32(packet, 0, 1);
            Marshal.WriteInt16(packet, headerSize + 2, 1);
            watcher.ProcessRawInput(packet, (uint)(headerSize + 16));
            Assert(keyboardEvents == 0, "Releasing the blackout hotkey must not wake the screen.");
            Marshal.WriteInt16(packet, headerSize + 2, 0);
            watcher.ProcessRawInput(packet, (uint)(headerSize + 16));
            Assert(keyboardEvents == 1, "A new key press must trigger keyboard wake.");
            watcher.ProcessRawInput(packet, (uint)headerSize);
            Assert(keyboardEvents == 1, "Truncated raw input must be ignored.");

            Marshal.WriteInt32(packet, 0, 0);
            Marshal.WriteInt16(packet, headerSize, 1);
            Marshal.WriteInt16(packet, headerSize + 2, 0);
            Marshal.WriteInt16(packet, headerSize + 4, 0);
            Marshal.WriteInt32(packet, headerSize + 12, 10000);
            watcher.ProcessRawInput(packet, (uint)(headerSize + 24));
            Marshal.WriteInt32(packet, headerSize + 12, 20000);
            watcher.ProcessRawInput(packet, (uint)(headerSize + 24));
            Assert(mouseEvents == 3 && lastMouse.DeltaX > 0,
                "Absolute pointing devices must still report physical movement.");
            Marshal.WriteIntPtr(packet, 8, new IntPtr(123));
            Marshal.WriteInt32(packet, headerSize + 12, 50000);
            watcher.ProcessRawInput(packet, (uint)(headerSize + 24));
            Assert(mouseEvents == 3, "Switching absolute devices must not invent mouse movement.");
            Marshal.WriteIntPtr(packet, 8, IntPtr.Zero);
            watcher.ProcessRawInput(packet, (uint)(headerSize + 24));
            Assert(mouseEvents == 4, "Each absolute device must retain its own movement history.");
            watcher.ResetMousePosition();
            Marshal.WriteInt32(packet, headerSize + 12, 1000);
            watcher.ProcessRawInput(packet, (uint)(headerSize + 24));
            Assert(mouseEvents == 4, "Display changes must reset absolute coordinates without waking.");
            Marshal.WriteInt16(packet, headerSize, 5);
            Marshal.WriteInt32(packet, headerSize + 12, 60000);
            watcher.ProcessRawInput(packet, (uint)(headerSize + 24));
            Assert(mouseEvents == 4, "Mouse attribute changes must not be interpreted as physical movement.");

            OLEDSaver.Environment.TestTickCount = int.MaxValue - 10;
            watcher.ResetTimer();
            OLEDSaver.Environment.TestTickCount = int.MinValue + 9;
            Assert(watcher.GetSystemInputIdleTime().TotalMilliseconds == 20,
                "The inactivity timer must survive signed tick rollover.");
            TestMouseWake();
            TestRegistration();
            Console.WriteLine("PASS: captured mouse input, click/key releases, idle separation, tick rollover, blackout wake.");
        }
        finally
        {
            OLEDSaver.Environment.TestTickCount = null;
            Marshal.FreeHGlobal(packet);
            watcher.Dispose();
        }
    }

    private static void TestRegistration()
    {
        using (Form sink = new Form())
        using (InputWatcher watcher = new InputWatcher(sink.Handle))
        {
            Assert(watcher.IsRawInputRegistered, "Background mouse and keyboard registration failed.");
            uint count = 0;
            uint size = (uint)Marshal.SizeOf(typeof(InputWatcher.RAWINPUTDEVICE));
            Assert(GetRegisteredRawInputDevices(null, ref count, size) != uint.MaxValue && count >= 2,
                "Both mouse and keyboard must be registered with Windows.");
            InputWatcher.RAWINPUTDEVICE[] devices = new InputWatcher.RAWINPUTDEVICE[count];
            Assert(GetRegisteredRawInputDevices(devices, ref count, size) != uint.MaxValue,
                "Unable to inspect background input registration.");
            bool keyboard = false;
            bool mouse = false;
            foreach (InputWatcher.RAWINPUTDEVICE device in devices)
            {
                if (device.hwndTarget != sink.Handle || (device.dwFlags & 0x100) == 0) continue;
                keyboard |= device.usUsagePage == 1 && device.usUsage == 6;
                mouse |= device.usUsagePage == 1 && device.usUsage == 2;
            }
            Assert(keyboard && mouse, "Windows must send both device types to the background sink.");
        }
    }

    [DllImport("user32.dll")]
    private static extern uint GetRegisteredRawInputDevices(
        [Out] InputWatcher.RAWINPUTDEVICE[] devices, ref uint count, uint size);

    private static void TestMouseWake()
    {
        using (BlackoutManager manager = new BlackoutManager(IntPtr.Zero))
        {
            BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(BlackoutManager).GetField("<IsBlackoutActive>k__BackingField", flags).SetValue(manager, true);
            typeof(BlackoutManager).GetField("_blackoutStartTick", flags).SetValue(manager, 1000L);
            OLEDSaver.Environment.TestTickCount = 1200;
            manager.HandleMouseActivity(new MouseActivityEventArgs(100, 100, true));
            Assert(manager.IsBlackoutActive, "Hotkey/click settling must not immediately wake blackout.");
            manager.HandleKeyboardActivity();
            Assert(manager.IsBlackoutActive, "The initiating key must not immediately wake blackout.");
            OLEDSaver.Environment.TestTickCount = 2600;
            manager.HandleMouseActivity(new MouseActivityEventArgs(5, 0, false));
            Assert(manager.IsBlackoutActive, "Mouse wake sensitivity must be preserved.");
            manager.HandleMouseActivity(new MouseActivityEventArgs(5, 0, false));
            Assert(!manager.IsBlackoutActive, "Raw movement must wake even when screen coordinates never change.");

            typeof(BlackoutManager).GetField("<IsBlackoutActive>k__BackingField", flags).SetValue(manager, true);
            manager.HandleMouseActivity(new MouseActivityEventArgs(0, 0, true));
            Assert(!manager.IsBlackoutActive, "A click must wake a captured cursor.");
            typeof(BlackoutManager).GetField("<IsBlackoutActive>k__BackingField", flags).SetValue(manager, true);
            manager.HandleKeyboardActivity();
            Assert(!manager.IsBlackoutActive, "A key press must wake blackout after the grace period.");
            Timer timer = (Timer)typeof(BlackoutManager).GetField("_displayTimer", flags).GetValue(manager);
            timer.Start();
            Assert(timer.Enabled, "Keyboard wake must not dispose display tracking needed by later blackouts.");
            timer.Stop();
        }
    }
}
