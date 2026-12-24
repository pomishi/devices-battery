// Self-update from GitHub Releases.
// Checks the latest release of the repository, downloads its DevicesBattery.exe over HTTPS, verifies the
// SHA-256 in the release's DevicesBattery.exe.sha256 asset, swaps the running executable and restarts.
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows.Forms;

static class Updater
{
    public const string Repo = "pomishi/devices-battery";
    const string AssetName = "DevicesBattery.exe";

    public static Version Current { get { return Assembly.GetExecutingAssembly().GetName().Version; } }
    public static string CurrentText { get { var v = Current; return v.Major + "." + v.Minor + "." + v.Build; } }

    public class Release { public Version Version; public string Tag, Url, Sha256; }

    static HttpWebRequest Request(string url)
    {
        var req = (HttpWebRequest)WebRequest.Create(url);
        req.UserAgent = "DevicesBattery/" + CurrentText;
        req.Timeout = 15000;
        return req;
    }

    // Latest release, or null when there is none. Throws when the network is down.
    // Uses github.com pages instead of the API, whose anonymous limit (60/hour per IP) fails with 403.
    public static Release Latest()
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var req = Request("https://github.com/" + Repo + "/releases/latest");
        req.AllowAutoRedirect = false;
        string location;
        using (var resp = req.GetResponse()) location = resp.Headers["Location"];
        var m = Regex.Match(location ?? "", @"/releases/tag/(v?(\d+\.\d+\.\d+))$");
        if (!m.Success) return null;
        string tag = m.Groups[1].Value, url = "https://github.com/" + Repo + "/releases/download/" + tag + "/" + AssetName;
        string sum;
        using (var resp = Request(url + ".sha256").GetResponse())
        using (var sr = new StreamReader(resp.GetResponseStream())) sum = sr.ReadToEnd();
        var hex = Regex.Match(sum, @"^[0-9a-fA-F]{64}\b");
        if (!hex.Success) throw new Exception("The release checksum is invalid.");
        return new Release { Version = new Version(m.Groups[2].Value), Tag = tag, Url = url, Sha256 = hex.Value };
    }

    public static bool IsNewer(Release r)
    {
        if (r == null) return false;
        var v = r.Version; // compare major.minor.build only (4-part 1.0.0.0 would beat 3-part 1.0.0)
        return new Version(v.Major, v.Minor, Math.Max(0, v.Build)) > new Version(Current.Major, Current.Minor, Math.Max(0, Current.Build));
    }

    // Downloads, verifies and swaps the executable, then starts the new version. Throws on any failure,
    // leaving the current executable untouched.
    public static void Install(Release r)
    {
        var uri = new Uri(r.Url);
        if (uri.Scheme != "https" || !uri.Host.EndsWith("github.com")) throw new Exception("Unexpected download location: " + uri.Host);
        string exe = Application.ExecutablePath, tmp = exe + ".new", old = exe + ".old";
        using (var wc = new WebClient())
        {
            wc.Headers.Add("User-Agent", "DevicesBattery/" + CurrentText);
            wc.DownloadFile(r.Url, tmp);
        }
        byte[] data = File.ReadAllBytes(tmp);
        if (data.Length < 10000 || data[0] != 'M' || data[1] != 'Z') { File.Delete(tmp); throw new Exception("The download is not a valid executable."); }
        {
            string got;
            using (var sha = SHA256.Create()) got = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
            if (!got.Equals(r.Sha256, StringComparison.OrdinalIgnoreCase)) { File.Delete(tmp); throw new Exception("Checksum mismatch: the download was corrupted or altered."); }
        }
        if (File.Exists(old)) File.Delete(old);
        File.Move(exe, old);       // a running exe can be renamed, not overwritten
        try { File.Move(tmp, exe); }
        catch { File.Move(old, exe); throw; }
        Process.Start(exe, "--updated");
    }

    // Leftover from the previous update; the old process may still be exiting.
    public static void Cleanup()
    {
        string old = Application.ExecutablePath + ".old";
        for (int i = 0; i < 20 && File.Exists(old); i++)
        {
            try { File.Delete(old); } catch (Exception) { System.Threading.Thread.Sleep(250); }
        }
    }
}
