using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using MuMuLiteHeadless.Models;
using MuMuLiteHeadless.Services;

namespace MuMuLiteHeadless;

public partial class MainWindow : Window
{
    private readonly SettingsService _settingsService = new();
    private readonly MuMuService _mumu = new();
    private readonly ScrcpyService _scrcpy = new();
    private readonly AppUpdaterService _updater = new();

    private readonly ObservableCollection<MuMuInstanceInfo> _instances = new();
    private List<InstalledAndroidApp> _allInstalledApps = new();
    private AppSettings _settings = new();
    private bool _isInitializing = true;
    private bool _isBusy;

    public MainWindow()
    {
        InitializeComponent();
        InstancesListBox.ItemsSource = _instances;
        var ver = AppUpdaterService.GetCurrentVersion();
        AppVersionText.Text = $"v{ver}";
        FooterLicenseVersionText.Text = $"MIT License • v{ver}";
        Loaded += MainWindow_Loaded;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        LoadConfigIntoUi();
        await RefreshMuMuStateAsync();
        _ = CheckUpdateSilentlyAsync();
    }

    private void LoadConfigIntoUi()
    {
        _isInitializing = true;
        try
        {
            _settings = _settingsService.Load();
            _mumu.InstallDir = _settings.MuMuInstallDir;

            MuMuPathTextBox.Text = string.IsNullOrWhiteSpace(_settings.MuMuInstallDir)
                ? "(Belum terdeteksi - klik Pilih...)"
                : _settings.MuMuInstallDir;

            ScrcpyPathTextBox.Text = string.IsNullOrWhiteSpace(_settings.ScrcpyPath)
                ? "(Belum ada - klik Unduh)"
                : _settings.ScrcpyPath;

            AutoKillBloatCheck.IsChecked = _settings.AutoKillBloatware;
            AutoOpenScrcpyCheck.IsChecked = _settings.AutoLaunchScrcpyOnHeadless;
            DisableAudioCheck.IsChecked = _settings.DisableScrcpyAudio;

            SelectComboByContent(ScrcpyFpsCombo, _settings.ScrcpyMaxFps.ToString(CultureInfo.InvariantCulture));
            SelectComboByContent(ScrcpySizeCombo, _settings.ScrcpyMaxSize.ToString(CultureInfo.InvariantCulture));
            SelectComboByContent(ScrcpyBitrateCombo, _settings.ScrcpyBitRate);
        }
        finally
        {
            _isInitializing = false;
        }
    }

    private void SaveCurrentUiSettings()
    {
        if (_isInitializing) return;

        _settings.AutoKillBloatware = AutoKillBloatCheck.IsChecked == true;
        _settings.AutoLaunchScrcpyOnHeadless = AutoOpenScrcpyCheck.IsChecked == true;
        _settings.DisableScrcpyAudio = DisableAudioCheck.IsChecked == true;

        if (ScrcpyFpsCombo.SelectedItem is ComboBoxItem fpsItem && int.TryParse(fpsItem.Content?.ToString(), out var fps))
            _settings.ScrcpyMaxFps = fps;
        if (ScrcpySizeCombo.SelectedItem is ComboBoxItem sizeItem && int.TryParse(sizeItem.Content?.ToString(), out var size))
            _settings.ScrcpyMaxSize = size;
        if (ScrcpyBitrateCombo.SelectedItem is ComboBoxItem brItem && !string.IsNullOrWhiteSpace(brItem.Content?.ToString()))
            _settings.ScrcpyBitRate = brItem.Content.ToString()!;

        try
        {
            _settingsService.Save(_settings);
        }
        catch (Exception ex)
        {
            Log($"Gagal menyimpan konfigurasi: {ex.Message}");
        }
    }

    private async Task RefreshMuMuStateAsync(int? reselectIndex = null)
    {
        if (!_mumu.IsConfigured)
        {
            MuMuEngineBadge.Text = "MuMu Engine: Tidak ditemukan";
            SetStatus("Pilih folder instalasi MuMu Player 12 (mis. C:\\MuMuPlayerGlobal).");
            return;
        }

        await RunBusyAsync("Memuat daftar instance MuMu...", () => RefreshMuMuStateCoreAsync(reselectIndex));
    }

    private async Task RefreshMuMuStateCoreAsync(int? reselectIndex = null)
    {
        if (!_mumu.IsConfigured) return;

        var prevIndex = reselectIndex ?? SelectedInstance?.Index;
        var ver = await _mumu.GetMuMuVersionAsync();
        MuMuEngineBadge.Text = string.IsNullOrWhiteSpace(ver)
            ? "MuMu Engine: Terhubung"
            : $"MuMu Engine: v{ver}";

        var list = await _mumu.GetInstancesAsync();
        _instances.Clear();
        foreach (var item in list)
            _instances.Add(item);

        InstanceCountText.Text = $"{_instances.Count} VM";

        if (_instances.Count > 0)
        {
            var target = prevIndex.HasValue
                ? _instances.FirstOrDefault(x => x.Index == prevIndex.Value) ?? _instances[0]
                : _instances[0];
            InstancesListBox.SelectedItem = target;
        }
        else
        {
            UpdateSelectedHeader();
        }

        SetStatus($"Siap — {_instances.Count} instance MuMu ditemukan.");
        Log($"Refresh selesai: {_instances.Count} instance ditemukan ({MuMuEngineBadge.Text}).");
    }

    private MuMuInstanceInfo? SelectedInstance => InstancesListBox.SelectedItem as MuMuInstanceInfo;

    private void InstancesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateSelectedHeader();
    }

    private void UpdateSelectedHeader()
    {
        var inst = SelectedInstance;
        if (inst is null)
        {
            SelectedTitleText.Text = "Pilih Instance Android";
            SelectedMetaText.Text = "Belum ada instance yang dipilih.";
            SelectedAdbBadge.Text = "ADB: -";
            return;
        }

        SelectedTitleText.Text = $"{inst.Name}  (VM #{inst.Index})";
        SelectedMetaText.Text = $"{inst.StatusText}  •  Android {inst.AndroidVersion}  •  {inst.SpecSummary}";
        SelectedAdbBadge.Text = $"ADB: {inst.AdbAddress}";
    }

    // ==================== CORE HEADLESS CONTROLS ====================

    private async void StartHeadlessButton_Click(object sender, RoutedEventArgs e)
    {
        var inst = RequireSelectedInstance();
        if (inst is null) return;

        await RunBusyAsync($"Menyalakan VM #{inst.Index} dalam mode Headless...", async () =>
        {
            Log($"[VM #{inst.Index}] Memulai launch headless...");
            var launchRes = await _mumu.LaunchVmAsync(inst.Index);
            if (!launchRes.IsSuccess && !string.IsNullOrWhiteSpace(launchRes.Combined))
            {
                Log($"[VM #{inst.Index}] Catatan launch: {launchRes.Combined}");
            }

            var progress = new Progress<string>(msg => SetStatus(msg));
            var (ready, latest) = await _mumu.WaitForBootAndHideAsync(
                inst.Index,
                hideWindow: true,
                killBloatware: _settings.AutoKillBloatware,
                statusProgress: progress);

            if (!ready || latest is null)
            {
                SetStatus($"VM #{inst.Index} belum siap dalam batas waktu. Cek tab Log.");
                Log($"[VM #{inst.Index}] Timeout menunggu boot Android.");
                await RefreshMuMuStateCoreAsync(inst.Index);
                return;
            }

            Log($"[VM #{inst.Index}] Android siap di ADB {latest.AdbAddress} (jendela MuMu disembunyikan).");
            await RefreshMuMuStateCoreAsync(inst.Index);

            if (_settings.AutoLaunchScrcpyOnHeadless)
            {
                if (string.IsNullOrWhiteSpace(_settings.ScrcpyPath) || !File.Exists(_settings.ScrcpyPath))
                {
                    var answer = MessageBox.Show(
                        this,
                        "VM Android sudah aktif di mode Headless!\n\nscrcpy.exe belum terpasang. Mau unduh otomatis scrcpy resmi dari GitHub sekarang agar layar Android tampil super ringan?",
                        "Unduh Scrcpy?",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question);

                    if (answer == MessageBoxResult.Yes)
                    {
                        await DownloadScrcpyInternalAsync();
                    }
                    else
                    {
                        SetStatus($"VM #{inst.Index} berjalan headless di {latest.AdbAddress}. Klik 'Tampilkan MuMu' atau pasang scrcpy.");
                        return;
                    }
                }

                LaunchScrcpyForInstance(latest);
            }
            else
            {
                SetStatus($"VM #{inst.Index} aktif headless di {latest.AdbAddress}.");
            }
        });
    }

    private async void OpenScrcpyButton_Click(object sender, RoutedEventArgs e)
    {
        var inst = RequireSelectedInstance();
        if (inst is null) return;

        await RunBusyAsync("Menghubungkan scrcpy...", async () =>
        {
            if (string.IsNullOrWhiteSpace(_settings.ScrcpyPath) || !File.Exists(_settings.ScrcpyPath))
            {
                await DownloadScrcpyInternalAsync();
                if (string.IsNullOrWhiteSpace(_settings.ScrcpyPath) || !File.Exists(_settings.ScrcpyPath))
                    return;
            }

            var latest = await _mumu.GetInstanceInfoAsync(inst.Index);
            if (latest is null || !latest.IsAndroidStarted || latest.AdbPort <= 0)
            {
                MessageBox.Show(this, "Instance belum aktif. Klik 'Start Headless' terlebih dahulu.", "VM Belum Aktif", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            await _mumu.ConnectAdbAsync(inst.Index);
            LaunchScrcpyForInstance(latest);
        });
    }

    private void LaunchScrcpyForInstance(MuMuInstanceInfo inst)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(_settings.ScrcpyPath) || !File.Exists(_settings.ScrcpyPath))
            {
                SetStatus("scrcpy.exe belum tersedia.");
                return;
            }

            var title = $"MuMu Lite — {inst.Name} (#{inst.Index})";
            _scrcpy.LaunchViewer(_settings.ScrcpyPath, inst.AdbAddress, title, _settings, _mumu.AdbExe);
            SetStatus($"Layar scrcpy dibuka untuk {inst.Name} ({inst.AdbAddress}).");
            Log($"[VM #{inst.Index}] scrcpy dibuka ({inst.AdbAddress}, {_settings.ScrcpyMaxFps} FPS, max {_settings.ScrcpyMaxSize}px, {_settings.ScrcpyBitRate}).");
        }
        catch (Exception ex)
        {
            SetStatus($"Gagal membuka scrcpy: {ex.Message}");
            Log($"[ERROR] Gagal launch scrcpy: {ex.Message}");
        }
    }

    private async void HideWindowButton_Click(object sender, RoutedEventArgs e)
    {
        var inst = RequireSelectedInstance();
        if (inst is null) return;

        await RunBusyAsync($"Menyembunyikan jendela MuMu #{inst.Index}...", async () =>
        {
            var res = await _mumu.HideWindowAsync(inst.Index);
            inst.IsHeadlessHidden = true;
            inst.NotifyAllChanged();
            UpdateSelectedHeader();
            Log($"[VM #{inst.Index}] hide_window: {(res.IsSuccess ? "OK" : res.Combined)}");
            SetStatus($"Jendela MuMu #{inst.Index} disembunyikan (mode headless).");
        });
    }

    private async void ShowWindowButton_Click(object sender, RoutedEventArgs e)
    {
        var inst = RequireSelectedInstance();
        if (inst is null) return;

        await RunBusyAsync($"Menampilkan jendela MuMu #{inst.Index}...", async () =>
        {
            var res = await _mumu.ShowWindowAsync(inst.Index);
            inst.IsHeadlessHidden = false;
            inst.NotifyAllChanged();
            UpdateSelectedHeader();
            Log($"[VM #{inst.Index}] show_window: {(res.IsSuccess ? "OK" : res.Combined)}");
            SetStatus($"Jendela asli MuMu #{inst.Index} ditampilkan.");
        });
    }

    private async void RestartVmButton_Click(object sender, RoutedEventArgs e)
    {
        var inst = RequireSelectedInstance();
        if (inst is null) return;

        await RunBusyAsync($"Merestart VM #{inst.Index}...", async () =>
        {
            var res = await _mumu.RestartVmAsync(inst.Index);
            Log($"[VM #{inst.Index}] restart: {(res.IsSuccess ? "OK" : res.Combined)}");
            await Task.Delay(2000);
            await RefreshMuMuStateCoreAsync(inst.Index);
        });
    }

    private async void StopVmButton_Click(object sender, RoutedEventArgs e)
    {
        var inst = RequireSelectedInstance();
        if (inst is null) return;

        await RunBusyAsync($"Mematikan VM #{inst.Index}...", async () =>
        {
            var res = await _mumu.ShutdownVmAsync(inst.Index);
            Log($"[VM #{inst.Index}] shutdown: {(res.IsSuccess ? "OK" : res.Combined)}");
            await Task.Delay(1500);
            await RefreshMuMuStateCoreAsync(inst.Index);
            SetStatus($"VM #{inst.Index} dimatikan.");
        });
    }

    // ==================== INSTANCE LIFECYCLE ====================

    private async void CreateLiteButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_mumu.IsConfigured)
        {
            MessageBox.Show(this, "Folder MuMu Player 12 belum dipilih.", "Konfigurasi Diperlukan", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        await RunBusyAsync("Membuat instance MuMu Lite (Mini Disk + Ultra-Lite Preset)...", async () =>
        {
            var res = await _mumu.CreateLiteInstanceAsync();
            Log($"create -m: {(res.IsSuccess ? "Berhasil" : res.Combined)}");
            await RefreshMuMuStateCoreAsync();
            SetStatus(res.IsSuccess
                ? "Instance MuMu Lite baru berhasil dibuat dengan preset Ultra-Lite!"
                : $"Gagal membuat instance: {res.Combined}");
        });
    }

    private async void DeleteInstanceButton_Click(object sender, RoutedEventArgs e)
    {
        var inst = RequireSelectedInstance();
        if (inst is null) return;

        if (inst.Index == 0)
        {
            MessageBox.Show(this, "Instance utama (VM #0) sebaiknya tidak dihapus. Gunakan preset Ultra-Lite pada VM #0 atau hapus instance tambahan.", "Peringatan", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var confirm = MessageBox.Show(
            this,
            $"Hapus permanen instance '{inst.Name}' (VM #{inst.Index})? Semua data di instance ini akan hilang.",
            "Konfirmasi Hapus",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes) return;

        await RunBusyAsync($"Menghapus VM #{inst.Index}...", async () =>
        {
            var res = await _mumu.DeleteInstanceAsync(inst.Index);
            Log($"delete VM #{inst.Index}: {(res.IsSuccess ? "OK" : res.Combined)}");
            await RefreshMuMuStateCoreAsync();
        });
    }

    // ==================== OPTIMIZER & PRESETS ====================

    private async void ApplyPresetButton_Click(object sender, RoutedEventArgs e)
    {
        var inst = RequireSelectedInstance();
        if (inst is null) return;
        if (sender is not Button btn || btn.Tag is not string presetId) return;

        var preset = MuMuService.Presets.FirstOrDefault(p => p.Id == presetId);
        if (preset is null) return;

        await RunBusyAsync($"Menerapkan preset '{preset.Title}' ke VM #{inst.Index}...", async () =>
        {
            var res = await _mumu.ApplyPresetAsync(inst.Index, preset);
            Log($"[VM #{inst.Index}] Preset '{preset.Title}': {(res.IsSuccess ? "OK" : res.Combined)}");
            await RefreshMuMuStateCoreAsync(inst.Index);
            SetStatus(res.IsSuccess
                ? $"Preset '{preset.Title}' berhasil diterapkan ke VM #{inst.Index}."
                : $"Gagal menerapkan preset: {res.Combined}");
        });
    }

    private async void ApplyCustomSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        var inst = RequireSelectedInstance();
        if (inst is null) return;

        var cpu = int.TryParse((CustomCpuCombo.SelectedItem as ComboBoxItem)?.Content?.ToString(), out var c) ? c : 2;
        var ram = double.TryParse((CustomRamCombo.SelectedItem as ComboBoxItem)?.Content?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r : 1.5;
        var fps = int.TryParse((CustomFpsCombo.SelectedItem as ComboBoxItem)?.Content?.ToString(), out var f) ? f : 30;
        var resMode = (CustomResCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "phone.3";
        var renderer = (CustomRendererCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "dx";
        var dynFps = CustomDynamicFpsCheck.IsChecked == true;

        await RunBusyAsync($"Menyimpan pengaturan custom ke VM #{inst.Index}...", async () =>
        {
            var res = await _mumu.ApplyCustomSettingsAsync(
                inst.Index,
                cpuCores: cpu,
                memoryGb: ram,
                gpuMode: ram <= 2.0 ? "low" : "middle",
                rendererMode: renderer,
                resolutionMode: resMode,
                maxFps: fps,
                dynamicFps: dynFps,
                dynamicLowFps: 10,
                forceDiscreteGpu: false);

            Log($"[VM #{inst.Index}] Custom settings ({cpu}C/{ram}GB/{resMode}/{renderer}/{fps}FPS): {(res.IsSuccess ? "OK" : res.Combined)}");
            await RefreshMuMuStateCoreAsync(inst.Index);
            SetStatus(res.IsSuccess
                ? $"Pengaturan custom diterapkan ke VM #{inst.Index} (restart VM jika sedang aktif)."
                : $"Gagal menerapkan pengaturan: {res.Combined}");
        });
    }

    private async void DisableAnimationsButton_Click(object sender, RoutedEventArgs e)
    {
        var inst = RequireSelectedInstance();
        if (inst is null) return;

        await RunBusyAsync($"Mematikan animasi Android di VM #{inst.Index}...", async () =>
        {
            var res = await _mumu.DisableAndroidAnimationsAsync(inst.Index);
            Log($"[VM #{inst.Index}] Disable Android animations: {(res.IsSuccess ? "OK" : res.Combined)}");
            SetStatus(res.IsSuccess
                ? "Animasi Android diset ke 0x! UI Android kini jauh lebih responsif."
                : $"Gagal mematikan animasi (pastikan VM aktif): {res.Combined}");
        });
    }

    // ==================== APPS, GAPPS & APK ====================

    private async void InstallApkButton_Click(object sender, RoutedEventArgs e)
    {
        var inst = RequireSelectedInstance();
        if (inst is null) return;

        var dlg = new OpenFileDialog
        {
            Title = "Pilih file APK / APKS / XAPK untuk dipasang",
            Filter = "Android Package (*.apk;*.apks;*.xapk)|*.apk;*.apks;*.xapk|All files (*.*)|*.*"
        };

        if (dlg.ShowDialog(this) != true) return;
        await InstallApkFileAsync(inst.Index, dlg.FileName);
    }

    private async Task InstallApkFileAsync(int vmIndex, string apkPath)
    {
        await RunBusyAsync($"Memasang {Path.GetFileName(apkPath)} ke VM #{vmIndex}...", async () =>
        {
            var res = await _mumu.InstallApkAsync(vmIndex, apkPath);
            Log($"[VM #{vmIndex}] Install {Path.GetFileName(apkPath)}: {(res.IsSuccess ? "OK" : res.Combined)}");
            SetStatus(res.IsSuccess
                ? $"Berhasil memasang {Path.GetFileName(apkPath)}!"
                : $"Gagal memasang APK: {res.Combined}");
        });
    }

    private async void OpenPlayStoreButton_Click(object sender, RoutedEventArgs e)
    {
        await LaunchPackageOnSelectedAsync("com.android.vending", "Google Play Store");
    }

    private async void OpenAndroidSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        await LaunchPackageOnSelectedAsync("com.android.settings", "Pengaturan Android");
    }

    private async Task LaunchPackageOnSelectedAsync(string packageName, string label)
    {
        var inst = RequireSelectedInstance();
        if (inst is null) return;

        await RunBusyAsync($"Membuka {label} di VM #{inst.Index}...", async () =>
        {
            var res = await _mumu.LaunchAppAsync(inst.Index, packageName);
            Log($"[VM #{inst.Index}] Launch {packageName}: {(res.IsSuccess ? "OK" : res.Combined)}");
            SetStatus(res.IsSuccess
                ? $"{label} dibuka di VM #{inst.Index}."
                : $"Gagal membuka {label} (pastikan VM aktif): {res.Combined}");
        });
    }

    private async void RefreshAppsButton_Click(object sender, RoutedEventArgs e)
    {
        var inst = RequireSelectedInstance();
        if (inst is null) return;

        await RunBusyAsync($"Memuat daftar aplikasi dari VM #{inst.Index}...", async () =>
        {
            _allInstalledApps = await _mumu.GetInstalledAppsAsync(inst.Index);
            FilterInstalledApps();
            Log($"[VM #{inst.Index}] {_allInstalledApps.Count} aplikasi terpasang dimuat.");
            SetStatus($"{_allInstalledApps.Count} aplikasi ditemukan di VM #{inst.Index}.");
        });
    }

    private void AppSearchBox_TextChanged(object sender, TextChangedEventArgs e) => FilterInstalledApps();

    private void FilterInstalledApps()
    {
        var q = AppSearchBox.Text.Trim();
        var filtered = string.IsNullOrWhiteSpace(q)
            ? _allInstalledApps
            : _allInstalledApps.Where(a =>
                a.AppName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                a.PackageName.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

        InstalledAppsListBox.ItemsSource = filtered;
    }

    private async void LaunchSelectedAppButton_Click(object sender, RoutedEventArgs e)
    {
        if (InstalledAppsListBox.SelectedItem is InstalledAndroidApp app)
            await LaunchPackageOnSelectedAsync(app.PackageName, app.AppName);
    }

    private async void InstalledAppsListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (InstalledAppsListBox.SelectedItem is InstalledAndroidApp app)
            await LaunchPackageOnSelectedAsync(app.PackageName, app.AppName);
    }

    private async void NavKeyButton_Click(object sender, RoutedEventArgs e)
    {
        var inst = RequireSelectedInstance();
        if (inst is null) return;
        if (sender is not Button btn || btn.Tag is not string keyCmd) return;

        var res = await _mumu.SendKeyEventAsync(inst.Index, keyCmd);
        Log($"[VM #{inst.Index}] Key '{keyCmd}': {(res.IsSuccess ? "OK" : res.Combined)}");
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            var files = (string[])e.Data.GetData(DataFormats.FileDrop);
            var valid = files.Any(f =>
                f.EndsWith(".apk", StringComparison.OrdinalIgnoreCase) ||
                f.EndsWith(".apks", StringComparison.OrdinalIgnoreCase) ||
                f.EndsWith(".xapk", StringComparison.OrdinalIgnoreCase));
            e.Effects = valid ? DragDropEffects.Copy : DragDropEffects.None;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        var inst = SelectedInstance;
        if (inst is null) return;

        var files = ((string[])e.Data.GetData(DataFormats.FileDrop))
            .Where(f => f.EndsWith(".apk", StringComparison.OrdinalIgnoreCase) ||
                        f.EndsWith(".apks", StringComparison.OrdinalIgnoreCase) ||
                        f.EndsWith(".xapk", StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var apk in files)
            await InstallApkFileAsync(inst.Index, apk);
    }

    // ==================== PATHS, SCRCPY, BLOATWARE & UPDATER ====================

    private async void BrowseMuMuButton_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Pilih folder instalasi MuMu Player 12 (mis. C:\\MuMuPlayerGlobal)"
        };

        if (dlg.ShowDialog(this) != true) return;

        if (!SettingsService.IsValidMuMuDir(dlg.FolderName))
        {
            MessageBox.Show(this, "MuMuManager.exe tidak ditemukan di folder tersebut. Pilih folder utama MuMu Player 12 (misalnya C:\\MuMuPlayerGlobal).", "Folder Tidak Valid", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _settings.MuMuInstallDir = dlg.FolderName;
        _mumu.InstallDir = dlg.FolderName;
        MuMuPathTextBox.Text = dlg.FolderName;
        SaveCurrentUiSettings();
        await RefreshMuMuStateAsync();
    }

    private void BrowseScrcpyButton_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Pilih file scrcpy.exe",
            Filter = "scrcpy.exe|scrcpy.exe|Executable (*.exe)|*.exe"
        };

        if (dlg.ShowDialog(this) != true) return;
        _settings.ScrcpyPath = dlg.FileName;
        ScrcpyPathTextBox.Text = dlg.FileName;
        SaveCurrentUiSettings();
        SetStatus("Path scrcpy diperbarui.");
    }

    private async void DownloadScrcpyButton_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync("Mengunduh scrcpy resmi dari GitHub...", DownloadScrcpyInternalAsync);
    }

    private async Task DownloadScrcpyInternalAsync()
    {
        try
        {
            var progress = new Progress<string>(msg => SetStatus(msg));
            var exePath = await _scrcpy.DownloadOfficialScrcpyAsync(progress);
            _settings.ScrcpyPath = exePath;
            ScrcpyPathTextBox.Text = exePath;
            SaveCurrentUiSettings();
            Log($"scrcpy berhasil diunduh ke: {exePath}");
            SetStatus("scrcpy siap digunakan!");
        }
        catch (Exception ex)
        {
            Log($"[ERROR] Gagal mengunduh scrcpy: {ex.Message}");
            SetStatus($"Gagal mengunduh scrcpy: {ex.Message}");
            MessageBox.Show(this, $"Gagal mengunduh scrcpy:\n{ex.Message}", "Error Unduh Scrcpy", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ViewerSettings_Changed(object sender, RoutedEventArgs e) => SaveCurrentUiSettings();

    private void KillBloatButton_Click(object sender, RoutedEventArgs e)
    {
        var (count, freedMb) = _mumu.KillBloatwareProcesses();
        var msg = count > 0
            ? $"Berhasil mematikan {count} proses bloatware MuMu (~{freedMb:0.1} MB RAM dibebaskan)."
            : "Tidak ada proses bloatware MuMu yang sedang berjalan.";
        SetStatus(msg);
        Log(msg);
    }

    private async void RefreshAllButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshMuMuStateAsync();
    }

    private async Task CheckUpdateSilentlyAsync()
    {
        try
        {
            var update = await _updater.CheckForUpdateAsync();
            if (update is not null)
            {
                Log($"Pembaruan tersedia: v{update.VersionName}");
                var dlg = new UpdateWindow(_updater, update) { Owner = this };
                dlg.ShowDialog();
            }
        }
        catch
        {
            // Silent check ignores offline/network errors
        }
    }

    private async void CheckUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync("Memeriksa pembaruan dari GitHub Releases...", async () =>
        {
            try
            {
                var update = await _updater.CheckForUpdateAsync();
                if (update is null)
                {
                    SetStatus($"Sudah versi terbaru (v{AppUpdaterService.GetCurrentVersion()}).");
                    MessageBox.Show(this, $"MuMu Lite Headless sudah menggunakan versi terbaru (v{AppUpdaterService.GetCurrentVersion()}).", "Cek Pembaruan", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else
                {
                    SetStatus($"Pembaruan v{update.VersionName} tersedia!");
                    var dlg = new UpdateWindow(_updater, update) { Owner = this };
                    dlg.ShowDialog();
                }
            }
            catch (Exception ex)
            {
                SetStatus($"Gagal memeriksa pembaruan: {ex.Message}");
                MessageBox.Show(this, $"Gagal memeriksa pembaruan:\n{ex.Message}", "Cek Pembaruan", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        });
    }

    // ==================== HELPERS ====================

    private MuMuInstanceInfo? RequireSelectedInstance()
    {
        if (!_mumu.IsConfigured)
        {
            MessageBox.Show(this, "MuMu Player 12 belum terdeteksi. Pilih folder instalasi MuMu terlebih dahulu.", "MuMu Tidak Ditemukan", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }

        var inst = SelectedInstance;
        if (inst is null)
        {
            MessageBox.Show(this, "Pilih salah satu instance MuMu di daftar sebelah kiri terlebih dahulu.", "Pilih Instance", MessageBoxButton.OK, MessageBoxImage.Information);
            return null;
        }
        return inst;
    }

    private async Task RunBusyAsync(string status, Func<Task> action)
    {
        if (_isBusy) return;
        _isBusy = true;
        BusyProgressBar.Visibility = Visibility.Visible;
        SetStatus(status);
        SetActionControlsEnabled(false);

        try
        {
            await action();
        }
        catch (Exception ex)
        {
            Log($"[ERROR] {ex.Message}");
            SetStatus($"Terjadi kesalahan: {ex.Message}");
        }
        finally
        {
            _isBusy = false;
            BusyProgressBar.Visibility = Visibility.Collapsed;
            SetActionControlsEnabled(true);
        }
    }

    private void SetActionControlsEnabled(bool enabled)
    {
        StartHeadlessButton.IsEnabled = enabled;
        OpenScrcpyButton.IsEnabled = enabled;
        HideWindowButton.IsEnabled = enabled;
        ShowWindowButton.IsEnabled = enabled;
        RestartVmButton.IsEnabled = enabled;
        StopVmButton.IsEnabled = enabled;
        CreateLiteButton.IsEnabled = enabled;
        DeleteInstanceButton.IsEnabled = enabled;
        RefreshAllButton.IsEnabled = enabled;
        DownloadScrcpyButton.IsEnabled = enabled;
        CheckUpdateButton.IsEnabled = enabled;
    }

    private void SetStatus(string text) => StatusText.Text = text;

    private void Log(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}";
        LogTextBox.AppendText(line);
        LogTextBox.ScrollToEnd();
    }

    private void CopyLogButton_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(LogTextBox.Text))
            Clipboard.SetText(LogTextBox.Text);
    }

    private void ClearLogButton_Click(object sender, RoutedEventArgs e) => LogTextBox.Clear();

    private static void SelectComboByContent(ComboBox combo, string target)
    {
        foreach (var item in combo.Items)
        {
            if (item is ComboBoxItem cbi && string.Equals(cbi.Content?.ToString(), target, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = cbi;
                return;
            }
        }
        if (combo.Items.Count > 0)
            combo.SelectedIndex = 0;
    }

    private void OpenDeveloperGitHub_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://github.com/xdavion")
            {
                UseShellExecute = true
            });
        }
        catch { }
    }
}
