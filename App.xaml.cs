using System.Diagnostics;
using System.IO;
using System.Windows;
using YouTubeSubtitleTool.Services;

namespace YouTubeSubtitleTool;

public partial class App : Application
{
    public const string AppName = "YouTube字幕下載整合工具";

    public static readonly string DefaultDownloadDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "YouTube字幕下載");

    public App()
    {
        DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true;
            MessageDialog.Error(MainWindow, "發生未預期的錯誤：\n" + e.Exception.Message);
        };
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // 剛被終止的 ffmpeg / yt-dlp 可能還沒放開檔案，最多重試 3 秒。
        for (var i = 0; i < 30 && Directory.Exists(Tools.TempDir); i++)
        {
            if (i > 0) Thread.Sleep(100);
            Tools.TryDeleteDirectory(Tools.TempDir);
        }
        base.OnExit(e);
    }

    public static void OpenFolder(Window owner, string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { MessageDialog.Error(owner, $"無法開啟資料夾：\n{path}\n\n{ex.Message}"); }
    }
}
