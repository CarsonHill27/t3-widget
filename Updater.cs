using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace T3Widget;

public sealed record Update(Version Version, string Url, string Sha256);

/// <summary>Finds, checks and installs releases from this project's GitHub page.</summary>
public static class Updater
{
    private const string Repo = "CarsonHill27/t3-widget";
    private const string ReadyEvent = "T3Widget.Ready";

    public static Version CurrentVersion { get; } = Normalize(typeof(Updater).Assembly.GetName().Version ?? new());

    /// <summary>Returns the latest release if it is newer than <paramref name="current"/>.</summary>
    public static async Task<Update?> FindAsync(HttpClient http, Version current)
    {
        var json = await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest");
        return Parse(json, current);
    }

    public static Update? Parse(string json, Version current)
    {
        using var doc = JsonDocument.Parse(json);
        var tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v'), out var parsed)) return null;
        var version = Normalize(parsed);
        if (version <= current) return null;
        foreach (var asset in doc.RootElement.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != "T3Widget.exe") continue;
            var url = asset.GetProperty("browser_download_url").GetString() ?? "";
            var digest = asset.TryGetProperty("digest", out var d) ? d.GetString() : null;
            // No checksum, or a file from anywhere else: don't install it.
            if (digest?.StartsWith("sha256:") != true) return null;
            if (!url.StartsWith($"https://github.com/{Repo}/releases/download/", StringComparison.Ordinal)) return null;
            return new Update(version, url, digest["sha256:".Length..]);
        }
        return null;
    }

    public static async Task DownloadAsync(HttpClient http, Update update, string target)
    {
        var bytes = await http.GetByteArrayAsync(update.Url);
        if (!Matches(bytes, update.Sha256)) throw new InvalidDataException("The download doesn't match its checksum.");
        await File.WriteAllBytesAsync(target, bytes);
    }

    public static bool Matches(byte[] bytes, string sha256) =>
        Convert.ToHexString(SHA256.HashData(bytes)).Equals(sha256, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Swaps in the new exe and starts it. Returns true once the new version reports it is up.
    /// If it doesn't within <paramref name="patience"/>, puts the old exe back and returns false.
    /// </summary>
    public static bool Install(string exe, string downloaded, TimeSpan patience)
    {
        var old = exe + ".old";
        // Windows lets a running exe be renamed, just not overwritten.
        File.Move(exe, old, overwrite: true);
        Process? started = null;
        try
        {
            File.Move(downloaded, exe);
            using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, ReadyEvent);
            started = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false });
            if (ready.WaitOne(patience)) return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { }

        try { if (started is { HasExited: false }) { started.Kill(); started.WaitForExit(5000); } } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        File.Move(old, exe, overwrite: true);
        return false;
    }

    /// <summary>Tells the version that installed this one that it started properly.</summary>
    public static void ReportReady()
    {
        if (!EventWaitHandle.TryOpenExisting(ReadyEvent, out var ready)) return;
        using (ready) ready.Set();
    }

    public static void CleanUp(string exe)
    {
        foreach (var leftover in new[] { exe + ".old", exe + ".new" })
            try { File.Delete(leftover); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static Version Normalize(Version v) => new(v.Major, Math.Max(v.Minor, 0), Math.Max(v.Build, 0));
}
