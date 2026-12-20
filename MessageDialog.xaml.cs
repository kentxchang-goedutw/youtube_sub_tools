using System.Windows;
using System.Windows.Media;

namespace YouTubeSubtitleTool;

/// <summary>馬卡龍風格的訊息視窗。</summary>
public partial class MessageDialog : Window
{
    private MessageDialog(Window? owner, string title, string message, string badge, string badgeBrush, bool yesNo)
    {
        InitializeComponent();
        if (owner is { IsVisible: true }) Owner = owner;
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Title = title;
        MessageText.Text = message;
        BadgeText.Text = badge;
        Badge.Background = (Brush)FindResource(badgeBrush);
        if (yesNo) OkButton.Content = "是";
        else NoButton.Visibility = Visibility.Collapsed;
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    public static void Info(Window? owner, string message) => new MessageDialog(owner, App.AppName, message, "✓", "Mint", false).ShowDialog();

    public static void Warn(Window? owner, string message) => new MessageDialog(owner, App.AppName, message, "!", "Lemon", false).ShowDialog();

    public static void Error(Window? owner, string message) => new MessageDialog(owner, App.AppName, message, "×", "Pink", false).ShowDialog();

    public static bool Ask(Window? owner, string message) => new MessageDialog(owner, App.AppName, message, "?", "Sky", true).ShowDialog() == true;
}
