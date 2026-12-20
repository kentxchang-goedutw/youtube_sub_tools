using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace YouTubeSubtitleTool.Services;

/// <summary>內嵌工具（ffmpeg、yt-dlp、QuickJS、Whisper 原生庫）的解壓與執行。</summary>
public static class Tools
{
    public static readonly string DataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YouTubeSubtitleTool");

    private static readonly string tempRoot = Path.Combine(Path.GetTempPath(), "YouTubeSubtitleTool");

    /// <summary>本次執行專用的暫存區，關閉程式時刪除。</summary>
    public static readonly string TempDir = Path.Combine(tempRoot, Environment.ProcessId.ToString());

    public static string ToolsDir { get; private set; } = "";
    public static string Ffmpeg => Path.Combine(ToolsDir, "ffmpeg.exe");
    public static string BundledYtDlp => Path.Combine(ToolsDir, "yt-dlp.exe");
    /// <summary>每次取用都重新判斷，更新完成後立即生效。</summary>
    public static string YtDlp => YtDlpUpdater.Current(BundledYtDlp).Path;
    public static string QuickJs => Path.Combine(ToolsDir, "qjs.exe");
    public static string VadModel => Path.Combine(ToolsDir, "ggml-silero-v6.2.0.bin");

    private static readonly Lazy<Task> ready = new(() => Task.Run(Extract));

    /// <summary>確保工具已解壓；重複呼叫只會執行一次。</summary>
    public static Task EnsureReadyAsync() => ready.Value;

    private static void Extract()
    {
        using var payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("tools.zip")
            ?? throw new InvalidOperationException("程式檔不完整：找不到內嵌工具包。");
        using var archive = new ZipArchive(payload, ZipArchiveMode.Read);

        // 以每個項目的 CRC 與大小當版本代號：工具包更新後會解到新資料夾。
        var manifest = string.Join("|", archive.Entries.Select(e => $"{e.FullName}:{e.Length}:{e.Crc32}"));
        var version = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(manifest)))[..12];
        var root = Path.Combine(DataDir, "tools");
        var target = Path.Combine(root, version);

        // 同時開啟兩個程式時，避免互相覆寫。
        using var mutex = new Mutex(false, @"Local\YouTubeSubtitleTool.Extract");
        try { mutex.WaitOne(); } catch (AbandonedMutexException) { }
        try
        {
            Directory.CreateDirectory(target);
            foreach (var entry in archive.Entries)
            {
                var path = Path.Combine(target, entry.FullName);
                // 大小不符代表檔案損壞，重新解壓。
                var info = new FileInfo(path);
                if (info.Exists && info.Length == entry.Length) continue;

                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var partial = path + ".part";
                entry.ExtractToFile(partial, overwrite: true);
                File.Move(partial, path, overwrite: true);
            }
            foreach (var old in Directory.GetDirectories(root).Where(d => d != target)) TryDeleteDirectory(old);
        }
        finally { mutex.ReleaseMutex(); }

        ToolsDir = target;
        CleanOrphanedTemp();
    }

    /// <summary>清除先前異常結束的程式所留下的暫存音訊。</summary>
    private static void CleanOrphanedTemp()
    {
        if (!Directory.Exists(tempRoot)) return;
        var running = Process.GetProcesses().Select(p => p.Id.ToString()).ToHashSet();
        foreach (var dir in Directory.GetDirectories(tempRoot).Where(d => !running.Contains(Path.GetFileName(d)))) TryDeleteDirectory(dir);
    }

    public static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>執行外部程式並逐行回傳 stdout；失敗時丟出含 stderr 的例外。</summary>
    public static async Task RunAsync(string exe, IEnumerable<string> args, Action<string> onLine, CancellationToken ct)
    {
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);

        using var process = Process.Start(info) ?? throw new InvalidOperationException($"無法啟動 {Path.GetFileName(exe)}");
        ChildProcessJob.Add(process);
        process.StandardInput.Close();
        using var kill = ct.Register(() => { try { process.Kill(true); } catch (InvalidOperationException) { } });

        var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);
        while (await process.StandardOutput.ReadLineAsync(CancellationToken.None).ConfigureAwait(false) is { } line) onLine(line);
        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        if (process.ExitCode != 0)
            throw new InvalidOperationException((await stderr.ConfigureAwait(false)).Trim() is { Length: > 0 } error
                ? error : $"{Path.GetFileName(exe)} 執行失敗（代碼 {process.ExitCode}）");
    }
}

/// <summary>讓子程序隨主程式結束，避免關閉視窗後 yt-dlp / ffmpeg 仍在背景執行。</summary>
internal static class ChildProcessJob
{
    private const int ExtendedLimitInformation = 9;
    private const uint KillOnJobClose = 0x2000;
    private static readonly IntPtr handle = Create();

    public static void Add(Process process)
    {
        try { AssignProcessToJobObject(handle, process.Handle); }
        catch (InvalidOperationException) { } // 程序已結束
    }

    private static IntPtr Create()
    {
        var job = CreateJobObject(IntPtr.Zero, null);
        var limits = new ExtendedLimits();
        limits.Basic.LimitFlags = KillOnJobClose;
        SetInformationJobObject(job, ExtendedLimitInformation, ref limits, Marshal.SizeOf<ExtendedLimits>());
        return job;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateJobObject(IntPtr attributes, string? name);

    [DllImport("kernel32.dll")]
    private static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref ExtendedLimits info, int length);

    [DllImport("kernel32.dll")]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
}
