using System;
using System.IO;
using System.Web.Script.Serialization;
using OLEDSaver;

internal static class UpdateTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static string ReleaseJson(string tag, string url, bool prerelease)
    {
        return new JavaScriptSerializer().Serialize(new
        {
            tag_name = tag, draft = false, prerelease = prerelease,
            assets = new[] { new { name = "OLEDSaver.exe", browser_download_url = url } }
        });
    }

    internal static void Run()
    {
        string newVersion = (UpdateService.CurrentVersion.Major + 1) + ".0.0";
        string url = UpdateService.ReleasesUrl + "/download/v" + newVersion + "/OLEDSaver.exe";
        Assert(UpdateService.ParseRelease(ReleaseJson("v" + UpdateService.VersionText, url, false)) == null,
            "The current release must not be offered again.");
        Assert(UpdateService.ParseRelease(ReleaseJson("v0.0.0", url, false)) == null,
            "An older release must never downgrade the app.");
        UpdateRelease newer = UpdateService.ParseRelease(ReleaseJson("v" + newVersion, url, false));
        Assert(newer.Version == new Version(newVersion + ".0") && newer.DownloadUrl == url,
            "A newer release must select its official standalone EXE.");
        Reject(delegate { UpdateService.ParseRelease(ReleaseJson("v" + newVersion + "-beta", url, false)); });
        Reject(delegate { UpdateService.ParseRelease(ReleaseJson("v" + newVersion, url, true)); });
        Reject(delegate { UpdateService.ParseRelease(ReleaseJson("v" + newVersion, "https://example.com/OLEDSaver.exe", false)); });
        Reject(delegate { UpdateService.ParseRelease(ReleaseJson("v" + newVersion, url.Replace("https:", "http:"), false)); });
        Reject(delegate { UpdateService.ParseRelease("{\"tag_name\":\"v" + newVersion + "\",\"assets\":[]}"); });
        Console.WriteLine("PASS: release versions, current/older versions, prereleases, official HTTPS download links.");
    }

    private static void Main()
    {
        Run();
        Console.WriteLine("ALL TESTS PASSED");
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new Exception("An invalid update was accepted.");
    }
}
