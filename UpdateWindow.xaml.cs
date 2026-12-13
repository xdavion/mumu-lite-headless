using System.Diagnostics;
using System.Windows;
using MuMuLiteHeadless.Models;
using MuMuLiteHeadless.Services;

namespace MuMuLiteHeadless;

public partial class UpdateWindow : Window
{
    private readonly AppUpdaterService _updater;
    private readonly ReleaseUpdateInfo _info;
    private CancellationTokenSource? _cts;

    public UpdateWindow(AppUpdaterService updater, ReleaseUpdateInfo info)
    {
        InitializeComponent();
        _updater = updater;
        _info = info;

        VersionBadgeText.Text = $"v{AppUpdaterService.GetCurrentVersion()} → v{info.VersionName}";
        ChangelogText.Text = info.Changelog;
    }

    private async void DownloadInstallButton_Click(object sender, RoutedEventArgs e)
    {
        DownloadInstallButton.IsEnabled = false;
        LaterButton.Content = "Batal";
        ErrorText.Visibility = Visibility.Collapsed;
        DownloadProgressBar.Visibility = Visibility.Visible;
        ProgressStatusText.Visibility = Visibility.Visible;
        ProgressStatusText.Text = "Menghubungkan ke server rilis...";

        _cts = new CancellationTokenSource();
        var progress = new Progress<(long Downloaded, long Total)>(p =>
        {
            var dlMb = p.Downloaded / (1024.0 * 1024.0);
            if (p.Total > 0)
            {
                var totalMb = p.Total / (1024.0 * 1024.0);
                var pct = Math.Clamp((double)p.Downloaded / p.Total * 100.0, 0, 100);
                DownloadProgressBar.IsIndeterminate = false;
                DownloadProgressBar.Value = pct;
                ProgressStatusText.Text = $"Mengunduh {pct:0}% ({dlMb:0.1} / {totalMb:0.1} MB)";
            }
            else
            {
                DownloadProgressBar.IsIndeterminate = true;
                ProgressStatusText.Text = $"Mengunduh {dlMb:0.1} MB...";
            }
        });

        try
        {
            var filePath = await _updater.DownloadUpdateAsync(_info, progress, _cts.Token);
            ProgressStatusText.Text = "Menerapkan pembaruan & memulai ulang aplikasi...";
            _updater.ApplyUpdateAndRestart(filePath, isInstaller: false);
            Application.Current.Shutdown();
        }
        catch (OperationCanceledException)
        {
            ProgressStatusText.Text = "Unduhan dibatalkan.";
            DownloadInstallButton.IsEnabled = true;
            LaterButton.Content = "Nanti";
        }
        catch (Exception ex)
        {
            ErrorText.Text = $"Gagal mengunduh/memasang pembaruan: {ex.Message}";
            ErrorText.Visibility = Visibility.Visible;
            DownloadInstallButton.IsEnabled = true;
            LaterButton.Content = "Tutup";
        }
    }

    private void BrowserButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _info.ReleasePageUrl,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Tidak dapat membuka browser: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void LaterButton_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        Close();
    }
}
