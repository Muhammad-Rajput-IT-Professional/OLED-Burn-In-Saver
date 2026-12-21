using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows.Forms;
using OLEDSaver;

internal static class DisplaySelectionTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    internal static void Run()
    {
        using (MainForm form = new MainForm(true))
        {
            BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            Type type = typeof(MainForm);
            AppSettings settings = (AppSettings)type.GetField("_settings", flags).GetValue(form);
            CheckedListBox checks = (CheckedListBox)type.GetField("_clbDisplays", flags).GetValue(form);
            Label title = (Label)type.GetField("_lblDisplaysTitle", flags).GetValue(form);
            MethodInfo render = type.GetMethod("RenderDisplaySelection", flags);
            List<DisplayInfo> displays = new List<DisplayInfo>
            {
                new DisplayInfo { DeviceId = "one", DeviceName = "one", FriendlyName = "Internal" },
                new DisplayInfo { DeviceId = "two", DeviceName = "two", FriendlyName = "External" }
            };
            type.GetField("_displays", flags).SetValue(form, displays);
            settings.ScreenAction = "BlackoutOverlay";
            settings.SelectedDisplayIds = new List<string> { "disconnected" };
            render.Invoke(form, null);
            Assert(checks.GetItemChecked(0) && checks.GetItemChecked(1) && title.Text.Contains("DEFAULT"),
                "Unmatched or empty saved selection must visibly check the all-displays fallback.");
            Assert(settings.SelectedDisplayIds.Count == 1 && settings.SelectedDisplayIds[0] == "disconnected",
                "Rendering checks must not overwrite saved selection.");
            displays[0].IsSelected = true;
            settings.SelectedDisplayIds = new List<string> { "one" };
            render.Invoke(form, null);
            Assert(checks.GetItemChecked(0) && !checks.GetItemChecked(1),
                "An explicit subset must check only its effective targets.");
            settings.ScreenAction = "HardwarePowerOff";
            render.Invoke(form, null);
            Assert(checks.GetItemChecked(0) && checks.GetItemChecked(1),
                "Hardware standby must show all displays as affected.");
            settings.ScreenAction = "BlackoutOverlay";
            render.Invoke(form, null);
            Assert(checks.GetItemChecked(0) && !checks.GetItemChecked(1),
                "Returning to overlay must restore its subset.");

            type.GetMethod("SetAllDisplaysChecked", flags).Invoke(form, new object[] { false });
            Assert(settings.SelectedDisplayIds.Count == 0 && checks.CheckedItems.Count == checks.Items.Count,
                "Reset to All must retain the existing empty-selection fallback and show all checks.");
            for (int i = 0; i < checks.Items.Count; i++) checks.SetItemChecked(i, false);
            Application.DoEvents();
            Assert(checks.CheckedItems.Count == checks.Items.Count && title.Text.Contains("DEFAULT"),
                "Unchecking the final display must visibly restore the all-displays fallback.");
            type.GetMethod("SetAllDisplaysChecked", flags).Invoke(form, new object[] { true });
            Assert(checks.CheckedItems.Count == checks.Items.Count &&
                settings.SelectedDisplayIds.Count == checks.Items.Count,
                "All Displays must save an explicit selection and check its targets.");
        }
        Console.WriteLine("PASS: effective display checkboxes, empty/stale fallback, subsets, hardware mode and reset-to-all.");
    }
}
