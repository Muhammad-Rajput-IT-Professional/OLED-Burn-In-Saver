using System;
using System.Reflection;
using System.Windows.Forms;
using OLEDSaver;

internal static class ControllerTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    internal static void Run()
    {
        ControllerWatcher.State[] pads = new ControllerWatcher.State[4];
        bool[] connected = new bool[4];
        using (ControllerWatcher watcher = new ControllerWatcher(
            delegate(uint index, out ControllerWatcher.State state)
            {
                state = pads[index];
                return connected[index] ? 0u : 1167u;
            }, false))
        {
            try
            {
                OLEDSaver.Environment.TestTickCount = 1000;
                connected[0] = true;
                watcher.Poll();
                Assert(watcher.ConnectedCount == 1 && !watcher.IsActive &&
                    watcher.GetIdleTime() == TimeSpan.MaxValue,
                    "Connecting a neutral controller must not reset or pause inactivity.");
                pads[0].PacketNumber++;
                watcher.Poll();
                Assert(watcher.GetIdleTime() == TimeSpan.MaxValue,
                    "Packet-number changes without physical controls must not reset inactivity.");

                pads[0].Gamepad.Buttons = 0x1000;
                watcher.Poll();
                Assert(watcher.IsActive && watcher.GetIdleTime() == TimeSpan.Zero,
                    "A controller button must register activity.");
                OLEDSaver.Environment.TestTickCount = 61000;
                watcher.Poll();
                Assert(watcher.GetIdleTime() == TimeSpan.Zero,
                    "Held controls must prevent blackout even when the packet number is unchanged.");
                pads[0].Gamepad.Buttons = 0;
                OLEDSaver.Environment.TestTickCount = 62000;
                watcher.Poll();
                Assert(!watcher.IsActive && watcher.GetIdleTime().TotalMilliseconds == 1000,
                    "Putting the controller down must let the timer resume counting.");

                pads[0].Gamepad.LeftX = 1000;
                pads[0].Gamepad.RightY = -1000;
                pads[0].Gamepad.LeftTrigger = 20;
                OLEDSaver.Environment.TestTickCount = 63000;
                watcher.Poll();
                Assert(watcher.GetIdleTime().TotalMilliseconds == 2000,
                    "Stick drift and trigger noise must not reset the countdown.");
                connected[0] = false;
                watcher.Poll();
                Assert(watcher.ConnectedCount == 0 && !watcher.IsActive, "Unplugging must clear active status.");
                connected[3] = true;
                pads[3].Gamepad.RightTrigger = 31;
                watcher.Poll();
                Assert(watcher.IsActive && watcher.GetIdleTime() == TimeSpan.Zero,
                    "Controllers in any of the four slots must be detected automatically.");
                pads[3].Gamepad = new ControllerWatcher.Gamepad();
                OLEDSaver.Environment.TestTickCount = 64000;
                watcher.Poll();
                Assert(!watcher.IsActive && watcher.GetIdleTime().TotalMilliseconds == 1000,
                    "A reconnected idle controller must not keep displays awake.");
                TestBothIdleModes(watcher, pads, connected);
            }
            finally { OLEDSaver.Environment.TestTickCount = null; }
        }

        Assert(!ControllerWatcher.HasInput(new ControllerWatcher.Gamepad
        {
            LeftX = 7849, RightY = -8689, LeftTrigger = 30, RightTrigger = 30, Buttons = 0x0C00
        }), "Deadzones, trigger thresholds and reserved bits must be ignored.");
        Assert(ControllerWatcher.HasInput(new ControllerWatcher.Gamepad { LeftX = short.MinValue }) &&
            ControllerWatcher.HasInput(new ControllerWatcher.Gamepad { RightY = short.MaxValue }) &&
            ControllerWatcher.HasInput(new ControllerWatcher.Gamepad { LeftX = 6000, LeftY = 6000 }),
            "Stick input must use radial deadzones without integer overflow.");
        using (ControllerWatcher missing = new ControllerWatcher(
            delegate(uint index, out ControllerWatcher.State state)
            {
                state = new ControllerWatcher.State();
                throw new DllNotFoundException();
            }, false))
        {
            missing.Poll();
            Assert(missing.ConnectedCount == 0 && !missing.IsActive,
                "Missing controller support must not break keyboard/mouse operation.");
        }
        Console.WriteLine("PASS: controller connection, held input, deadzones, idle/disconnect, four slots, both idle modes.");
    }

    private static void TestBothIdleModes(ControllerWatcher watcher,
        ControllerWatcher.State[] pads, bool[] connected)
    {
        BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        OLEDSaver.Environment.TestTickCount = 1000;
        using (MainForm form = new MainForm(true))
        {
            ControllerWatcher original = (ControllerWatcher)typeof(MainForm).GetField("_controllerWatcher", flags).GetValue(form);
            original.Dispose();
            typeof(MainForm).GetField("_controllerWatcher", flags).SetValue(form, watcher);
            AppSettings settings = (AppSettings)typeof(MainForm).GetField("_settings", flags).GetValue(form);
            settings.TeamsDetectionEnabled = settings.MediaPlaybackDetectionEnabled = false;
            settings.TimeoutMinutes = 5;
            connected[3] = true;
            pads[3].Gamepad.Buttons = 1;
            OLEDSaver.Environment.TestTickCount = 60000;
            watcher.Poll();
            pads[3].Gamepad.Buttons = 0;
            OLEDSaver.Environment.TestTickCount = 61000;
            watcher.Poll();
            MethodInfo tick = typeof(MainForm).GetMethod("UIUpdateTimer_Tick", flags);
            Label countdown = (Label)typeof(MainForm).GetField("_lblCountdown", flags).GetValue(form);
            foreach (string mode in new string[] { "KeyboardOnly", "KeyboardAndMouse" })
            {
                settings.IdleMode = mode;
                tick.Invoke(form, new object[] { null, EventArgs.Empty });
                Assert(countdown.Text == "04:59", "Controller activity must reset the actual countdown in " + mode);
            }
            OLEDSaver.Environment.TestTickCount = 121000;
            watcher.Poll();
            tick.Invoke(form, new object[] { null, EventArgs.Empty });
            Assert(countdown.Text == "03:59", "An untouched connected controller must allow the countdown to advance.");
        }
    }
}
