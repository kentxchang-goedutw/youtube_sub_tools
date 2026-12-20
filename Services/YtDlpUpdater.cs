using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;

namespace YouTubeSubtitleTool.Services;

/// <summary>
/// 自動更新 yt-dlp。新版另存為帶版本號的檔案，不覆寫舊檔，因此更新期間仍可正常下載。
/// </summary>
public static class YtDlpUpdater
{
    private const string ReleasesUrl = "https://github.com/yt-dlp/yt-dlp/releases";
    private static readonly string updateDir = Path.Combine(Tools.DataDir, "yt-dlp");
    private static readonly HttpClient http = new() { Timeout = TimeSpan.FromMinutes(10) };

    /// <summary>目前可用的最新版：已下載的更新與內嵌版之中版本較高者。</summary>
    public static (string Path, Version Version) Current(string bundledPath)
    {
        var best = (Path: bundledPath, Version: ParseVersion(FileVersionInfo.GetVersionInfo(bundledPath).FileVersion) ?? new Version(0, 0));
        foreach (var (path, version) in Downloaded())
            if (version > best.Version) best = (path, version);
        return best;
    }

    private static IEnumerable<(string Path, Version Version)> Downloaded()
    {
        if (!Directory.Exists(updateDir)) yield break;
        foreach (var path in Directory.GetFiles(updateDir, "yt-dlp-*.exe"))
            if (ParseVersion(Path.GetFileNameWithoutExtension(path)["yt-dlp-".Length..]) is { } version) yield return (path, version);
    }

    /// <summary>有新版就下載並回傳版本號；已是最新版則回傳 null。</summary>
    public static async Task<string?> UpdateAsync(Action<string> notify)
    {
        await Tools.EnsureReadyAsync().ConfigureAwait(false);
        var current = Current(Tools.BundledYtDlp);

        // releases/latest 會轉址到 releases/tag/<版本>，不受 GitHub API 的次數限制。
        string tag;
        using (var latest = await http.GetAsync($"{ReleasesUrl}/latest", HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
        {
            latest.EnsureSuccessStatusCode();
            tag = latest.RequestMessage!.RequestUri!.Segments[^1];
        }
        var version = ParseVersion(tag) ?? throw new InvalidOperationException("無法判斷 yt-dlp 最新版本。");

        string? updated = null;
        if (version > current.Version)
        {
            notify($"正在背景更新 yt-dlp 至 {tag}……");
            await DownloadAsync(tag).ConfigureAwait(false);
            updated = tag;
        }
        // 移除已被取代的舊檔；仍在執行中的會刪除失敗，留待下次啟動處理。
        var newest = Current(Tools.BundledYtDlp).Path;
        foreach (var (path, _) in Downloaded().Where(d => d.Path != newest).ToList()) TryDelete(path);
        return updated;
    }

    private static async Task DownloadAsync(string tag)
    {
        Directory.CreateDirectory(updateDir);
        var partial = Path.Combine(updateDir, $"{Environment.ProcessId}.part");
        try
        {
            var sums = await http.GetStringAsync($"{ReleasesUrl}/download/{tag}/SHA2-256SUMS").ConfigureAwait(false);
            await using (var input = await http.GetStreamAsync($"{ReleasesUrl}/download/{tag}/yt-dlp.exe").ConfigureAwait(false))
            await using (var output = File.Create(partial))
            {
                // 串流讀取不受 HttpClient.Timeout 約束，需自行限時。
                using var timeout = new CancellationTokenSource(http.Timeout);
                await input.CopyToAsync(output, timeout.Token).ConfigureAwait(false);
            }
            if (!MatchesChecksum(partial, sums)) throw new InvalidOperationException("yt-dlp 檔案驗證失敗。");
            File.Move(partial, Path.Combine(updateDir, $"yt-dlp-{tag}.exe"), overwrite: true);
        }
        finally { TryDelete(partial); }
    }

    public static bool MatchesChecksum(string path, string sums)
    {
        using var stream = File.OpenRead(path);
        var hash = Convert.ToHexString(SHA256.HashData(stream));
        return sums.Split('\n').Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Any(f => f.Length == 2 && f[1].TrimStart('*') == "yt-dlp.exe" && f[0].Equals(hash, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>解析 2026.12.12 或 2026.12.12.1，缺少的欄位補 0 以便比較。</summary>
    public static Version? ParseVersion(string? text) =>
        Version.TryParse(text, out var v) ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0)) : null;

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
