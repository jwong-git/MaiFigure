using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace MaiFigure;

/// <summary>
/// One-click update from this repo's GitHub Releases (v2.1.0). It checks about once a day (settings
/// check_updates; off = never), only for full releases (GitHub's "latest" never returns pre-releases or
/// drafts). Nothing downloads until the user presses Update. The zip must come from this repo's release
/// download URL, and its size and SHA-256 must match what GitHub reports. The running exe is renamed
/// (Windows allows that), the new one put in its place and started; on any failure the old exe is put back.
/// </summary>
internal static class Updater
{
    private const string Repo = "jwong-git/MaiFigure";
    private const string DownloadPrefix = "https://github.com/" + Repo + "/releases/download/";

    internal sealed record Release(string Tag, string Url, long Size, string Sha256, string Page);

    /// <summary>A full release newer than this build, or null.</summary>
    public static Release? Available { get; private set; }
    public static event Action? Changed;
    public static bool Busy { get; private set; }

    private static DateTime _lastCheck = DateTime.MinValue;

    // ---------- versions ----------

    /// <summary>This build's version, e.g. "2.1.0" or "2.1.0-beta.3".</summary>
    public static string Current()
    {
        // Test hook: MAIFIGURE_PRETEND_VERSION=1.9.0 makes this build act older, so a real update can be tried.
        var pretend = Environment.GetEnvironmentVariable("MAIFIGURE_PRETEND_VERSION");
        if (!string.IsNullOrWhiteSpace(pretend)) return pretend.Trim();
        var info = typeof(Updater).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion;
        if (!string.IsNullOrEmpty(info)) return info.Split('+')[0];
        var v = typeof(Updater).Assembly.GetName().Version;
        return v == null ? "0.0.0" : $"{v.Major}.{v.Minor}.{v.Build}";
    }

    /// <summary>True when release tag (e.g. "v2.1.0") is newer than the current version. A beta of the
    /// same number counts as older than the release (2.1.0-beta.3 &lt; 2.1.0).</summary>
    public static bool IsNewer(string tag, string current)
    {
        static (Version v, bool pre)? Parse(string s)
        {
            s = s.Trim().TrimStart('v', 'V');
            bool pre = s.Contains('-');
            var core = s.Split('-', '+')[0];
            return Version.TryParse(core, out var v) ? (v, pre) : null;
        }
        var r = Parse(tag);
        var c = Parse(current);
        if (r == null || c == null || r.Value.pre) return false;
        int cmp = r.Value.v.CompareTo(c.Value.v);
        return cmp > 0 || (cmp == 0 && c.Value.pre);
    }

    // ---------- check ----------

    private static HttpClient NewClient(TimeSpan timeout)
    {
        var h = new HttpClient { Timeout = timeout };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("MaiFigure-updater");   // GitHub requires a User-Agent
        h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return h;
    }

    /// <summary>Checks if it's been about a day (or force). Safe to call often; never throws.</summary>
    public static async Task CheckAsync(bool force = false)
    {
        if (Busy || (!force && DateTime.UtcNow - _lastCheck < TimeSpan.FromHours(23))) return;
        _lastCheck = DateTime.UtcNow;
        try
        {
            using var http = NewClient(TimeSpan.FromSeconds(20));
            using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest"));
            var root = doc.RootElement;
            string tag = root.GetProperty("tag_name").GetString() ?? "";
            bool pre = root.TryGetProperty("prerelease", out var p) && p.GetBoolean();
            bool draft = root.TryGetProperty("draft", out var d) && d.GetBoolean();
            string page = root.TryGetProperty("html_url", out var hu) ? hu.GetString() ?? "" : "";
            Release? found = null;
            if (!pre && !draft && IsNewer(tag, Current()))
            {
                foreach (var a in root.GetProperty("assets").EnumerateArray())
                {
                    string name = a.GetProperty("name").GetString() ?? "";
                    string url = a.GetProperty("browser_download_url").GetString() ?? "";
                    string digest = a.TryGetProperty("digest", out var dg) ? dg.GetString() ?? "" : "";
                    if (!name.StartsWith("MaiFigure-v", StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!url.StartsWith(DownloadPrefix, StringComparison.Ordinal)) continue;
                    if (!digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) continue;
                    found = new Release(tag, url, a.GetProperty("size").GetInt64(), digest[7..].ToLowerInvariant(), page);
                    break;
                }
                if (found == null) Log.Write($"Update {tag}: no usable zip in the release (needs MaiFigure-v*.zip with a SHA-256)");
            }
            bool changed = found?.Tag != Available?.Tag;
            Available = found;
            Log.Write(found != null ? $"Update available: {found.Tag} (this is v{Current()})" : $"Update check: up to date (v{Current()}, latest {tag})");
            if (changed) Changed?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Write("Update check failed: " + ex.Message);
        }
    }

    // ---------- install ----------

    /// <summary>
    /// Downloads, checks and installs the available release, then starts it and quits this one (via exit).
    /// Returns null on success (the app is about to restart), or a message for the user.
    /// </summary>
    public static async Task<string?> InstallAsync(IProgress<int>? progress, Action exit)
    {
        var rel = Available;
        if (rel == null) return L.T("No update available.");
        if (Busy) return null;
        string? exe = Environment.ProcessPath;
        if (exe == null || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return L.T("Update failed: can't find MaiFigure.exe.");
        string dir = Path.GetDirectoryName(exe)!;
        string newExe = Path.Combine(dir, "MaiFigure.new.exe"), oldExe = Path.Combine(dir, "MaiFigure.old.exe");
        string zip = Path.Combine(Path.GetTempPath(), $"MaiFigure-update-{rel.Tag}.zip");
        Busy = true;
        try
        {
            await DownloadAndVerifyAsync(rel, zip, progress);
            Log.Write($"Update {rel.Tag}: downloaded and verified ({rel.Size} bytes)");
            ExtractExe(zip, newExe);

            // 3. Swap: rename the running exe (allowed on Windows), put the new one in its place.
            if (File.Exists(oldExe)) File.Delete(oldExe);
            File.Move(exe, oldExe);
            try { File.Move(newExe, exe); }
            catch { File.Move(oldExe, exe); throw; }   // put the old one back
            Log.Write($"Update {rel.Tag}: installed, restarting");

            // 4. Start the new one (it waits for this one to quit) and quit.
            try
            {
                Process.Start(new ProcessStartInfo(exe, $"--after-update {Environment.ProcessId}") { UseShellExecute = false, WorkingDirectory = dir });
            }
            catch
            {
                File.Move(exe, newExe, overwrite: true);   // can't start it: go back to the old exe
                File.Move(oldExe, exe);
                throw;
            }
            exit();
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            Log.Write($"Update {rel.Tag} failed: no permission to write in {dir}");
            return L.T("Update failed: MaiFigure's folder can't be written. Download the new version from GitHub instead.");
        }
        catch (Exception ex)
        {
            Log.Write($"Update {rel.Tag} failed: {ex.Message}");
            return L.F("Update failed: {0}. MaiFigure keeps working as it is.", ex.Message);
        }
        finally
        {
            Busy = false;
            try { if (File.Exists(zip)) File.Delete(zip); } catch { }
            try { if (File.Exists(newExe)) File.Delete(newExe); } catch { }
        }
    }

    /// <summary>Downloads rel's zip to path; throws unless the size and SHA-256 match the release.</summary>
    internal static async Task DownloadAndVerifyAsync(Release rel, string path, IProgress<int>? progress)
    {
        if (!rel.Url.StartsWith(DownloadPrefix, StringComparison.Ordinal)) throw new InvalidDataException("not this repo's download");
        using var http = NewClient(TimeSpan.FromMinutes(10));
        using var resp = await http.GetAsync(rel.Url, HttpCompletionOption.ResponseHeadersRead);
        resp.EnsureSuccessStatusCode();
        await using var src = await resp.Content.ReadAsStreamAsync();
        await using var dst = File.Create(path);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buf = new byte[81920];
        long total = 0;
        int n, lastPct = -1;
        while ((n = await src.ReadAsync(buf)) > 0)
        {
            await dst.WriteAsync(buf.AsMemory(0, n));
            sha.AppendData(buf, 0, n);
            total += n;
            if (total > rel.Size) throw new InvalidDataException("download is bigger than the release says");
            int pct = (int)(total * 100 / Math.Max(1, rel.Size));
            if (pct != lastPct) { lastPct = pct; progress?.Report(pct); }
        }
        if (total != rel.Size) throw new InvalidDataException($"size {total} instead of {rel.Size}");
        string hash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
        if (hash != rel.Sha256) throw new InvalidDataException("SHA-256 doesn't match the release");
    }

    /// <summary>Takes MaiFigure.exe out of the zip; throws if it's missing or isn't a program.</summary>
    internal static void ExtractExe(string zip, string newExe)
    {
        using (var archive = ZipFile.OpenRead(zip))
        {
            var entry = archive.Entries.FirstOrDefault(e => e.Name.Equals("MaiFigure.exe", StringComparison.OrdinalIgnoreCase))
                        ?? throw new InvalidDataException("the zip has no MaiFigure.exe");
            entry.ExtractToFile(newExe, overwrite: true);
        }
        using var f = File.OpenRead(newExe);
        if (f.Length < 1_000_000 || f.ReadByte() != 'M' || f.ReadByte() != 'Z') throw new InvalidDataException("MaiFigure.exe in the zip isn't a program");
    }

    /// <summary>On start: removes the exe left by the last update (it was still running then).</summary>
    public static void CleanUp()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (exe == null) return;
            string old = Path.Combine(Path.GetDirectoryName(exe)!, "MaiFigure.old.exe");
            if (File.Exists(old)) { File.Delete(old); Log.Write("Update: removed the previous version's exe"); }
        }
        catch (Exception ex) { Log.Write("Update clean-up: " + ex.Message); }
    }
}
