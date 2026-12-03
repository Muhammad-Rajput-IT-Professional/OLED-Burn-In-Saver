using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace OLEDSaver
{
    internal sealed class UpdateRelease
    {
        internal Version Version;
        internal string DownloadUrl;
    }

    internal static class UpdateService
    {
        internal const string Repository = "Muhammad-Rajput-IT-Professional/OLED-Burn-In-Saver";
        internal const string ReleasesUrl = "https://github.com/" + Repository + "/releases";
        internal static Version CurrentVersion { get { return typeof(UpdateService).Assembly.GetName().Version; } }
        internal static string VersionText { get { return CurrentVersion.ToString(3); } }

        internal static async Task<UpdateRelease> CheckAsync()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (WebClient client = new WebClient())
            {
                client.Headers[HttpRequestHeader.UserAgent] = "OLEDSaver/" + VersionText;
                client.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
                Task<byte[]> download = client.DownloadDataTaskAsync(
                    new Uri("https://api.github.com/repos/" + Repository + "/releases/latest"));
                if (await Task.WhenAny(download, Task.Delay(30000)) != download)
                {
                    client.CancelAsync();
                    throw new TimeoutException("The update check timed out. Please try again.");
                }
                byte[] data = await download;
                return ParseRelease(Encoding.UTF8.GetString(data));
            }
        }

        internal static UpdateRelease ParseRelease(string json)
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = 2 * 1024 * 1024;
            Dictionary<string, object> release = serializer.DeserializeObject(json) as Dictionary<string, object>;
            if (release == null || GetBool(release, "draft") || GetBool(release, "prerelease"))
                throw new InvalidDataException("No stable release is available.");
            string tag = GetString(release, "tag_name");
            Version version;
            if (tag.StartsWith("v", StringComparison.OrdinalIgnoreCase)) tag = tag.Substring(1);
            if (!Version.TryParse(tag, out version))
                throw new InvalidDataException("The release has an invalid version number.");
            version = new Version(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision));
            if (version <= CurrentVersion) return null;

            object value;
            object[] assets = release.TryGetValue("assets", out value) ? value as object[] : null;
            if (assets != null)
            {
                foreach (object item in assets)
                {
                    Dictionary<string, object> asset = item as Dictionary<string, object>;
                    if (asset == null || GetString(asset, "name") != "OLEDSaver.exe") continue;
                    string url = GetString(asset, "browser_download_url");
                    string expectedUrl = ReleasesUrl + "/download/" +
                        Uri.EscapeDataString(GetString(release, "tag_name")) + "/OLEDSaver.exe";
                    if (!string.Equals(url, expectedUrl, StringComparison.Ordinal))
                        throw new InvalidDataException("The release download is not from the official repository.");
                    return new UpdateRelease { Version = version, DownloadUrl = url };
                }
            }
            throw new InvalidDataException("The release does not contain OLEDSaver.exe.");
        }

        private static bool GetBool(Dictionary<string, object> values, string key)
        {
            object value;
            return values.TryGetValue(key, out value) && value is bool && (bool)value;
        }

        private static string GetString(Dictionary<string, object> values, string key)
        {
            object value;
            return values.TryGetValue(key, out value) ? value as string ?? "" : "";
        }
    }
}
