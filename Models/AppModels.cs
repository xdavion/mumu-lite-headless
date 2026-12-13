using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace MuMuLiteHeadless.Models;

public sealed class AppSettings
{
    public string MuMuInstallDir { get; set; } = "";
    public string ScrcpyPath { get; set; } = "";
    public bool AutoKillBloatware { get; set; } = true;
    public bool AutoLaunchScrcpyOnHeadless { get; set; } = true;
    public bool DisableScrcpyAudio { get; set; } = true;
    public int ScrcpyMaxFps { get; set; } = 30;
    public int ScrcpyMaxSize { get; set; } = 960;
    public string ScrcpyBitRate { get; set; } = "2M";
}

public sealed class MuMuInstanceInfo : INotifyPropertyChanged
{
    public int Index { get; set; }
    public string Name { get; set; } = "Android Device";
    public string AndroidVersion { get; set; } = "12.0";
    public bool IsProcessStarted { get; set; }
    public bool IsAndroidStarted { get; set; }
    public bool HyperVEnabled { get; set; }
    public string AdbHostIp { get; set; } = "127.0.0.1";
    public int AdbPort { get; set; }
    public long DiskSizeBytes { get; set; }
    public bool IsHeadlessHidden { get; set; }

    // Populated from setting -v <idx> -a
    public string VmCpu { get; set; } = "-";
    public string VmMem { get; set; } = "-";
    public string RendererMode { get; set; } = "-";
    public string ResolutionSummary { get; set; } = "-";
    public string MaxFps { get; set; } = "-";
    public bool RootPermission { get; set; }

    public string AdbAddress => AdbPort > 0 ? $"{AdbHostIp}:{AdbPort}" : "-";

    public string StatusText =>
        IsAndroidStarted ? (IsHeadlessHidden ? "Running (Headless)" : "Running") :
        IsProcessStarted ? "Booting..." : "Stopped";

    public string DiskSizeText =>
        DiskSizeBytes <= 0 ? "-" : $"{DiskSizeBytes / (1024.0 * 1024.0 * 1024.0):0.00} GB";

    public string SpecSummary => $"{VmCpu} Core  |  {VmMem} GB RAM  |  {ResolutionSummary}  |  {RendererMode.ToUpperInvariant()}  |  {MaxFps} FPS";

    public event PropertyChangedEventHandler? PropertyChanged;
    public void NotifyAllChanged() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed record PerformancePreset(
    string Id,
    string Title,
    string Subtitle,
    int CpuCores,
    double MemoryGb,
    string GpuMode,
    string RendererMode,
    string ResolutionMode,
    int MaxFps,
    bool DynamicFps,
    int DynamicLowFps,
    bool ForceDiscreteGpu
);

public sealed record InstalledAndroidApp(
    string PackageName,
    string AppName
)
{
    public string DisplayLabel => string.IsNullOrWhiteSpace(AppName) || AppName == PackageName
        ? PackageName
        : $"{AppName} ({PackageName})";
}

public sealed record CommandResult(int ExitCode, string StdOut, string StdErr)
{
    public bool IsSuccess => ExitCode == 0;
    public string Combined => string.IsNullOrWhiteSpace(StdErr)
        ? StdOut.Trim()
        : string.IsNullOrWhiteSpace(StdOut) ? StdErr.Trim() : $"{StdOut.Trim()}\n{StdErr.Trim()}";
}

public sealed record ReleaseUpdateInfo(
    string VersionName,
    string Changelog,
    string DownloadUrl,
    string FileName,
    long SizeBytes,
    string ReleasePageUrl,
    string? ExpectedSha256 = null
);
