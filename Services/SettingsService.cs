using System.IO;
using System.Text.Json;
using MuMuLiteHeadless.Models;

namespace MuMuLiteHeadless.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string AppDataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MuMuLiteHeadless");

    public static string SettingsFilePath => Path.Combine(AppDataDir, "settings.json");
    public static string ManagedScrcpyDir => Path.Combine(AppDataDir, "scrcpy");

    public AppSettings Load()
    {
        AppSettings? settings = null;
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsFilePath));
            }
        }
        catch
        {
            // Fallback to defaults if config is corrupted
        }

        settings ??= new AppSettings();

        if (string.IsNullOrWhiteSpace(settings.MuMuInstallDir) || !IsValidMuMuDir(settings.MuMuInstallDir))
        {
            var detected = DetectMuMuInstallDir();
            if (!string.IsNullOrWhiteSpace(detected))
                settings.MuMuInstallDir = detected;
        }

        if (string.IsNullOrWhiteSpace(settings.ScrcpyPath) || !File.Exists(settings.ScrcpyPath))
        {
            var detectedScrcpy = DetectScrcpyExe();
            if (!string.IsNullOrWhiteSpace(detectedScrcpy))
                settings.ScrcpyPath = detectedScrcpy;
        }

        return settings;
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(AppDataDir);
        File.WriteAllText(SettingsFilePath, JsonSerializer.Serialize(settings, JsonOptions));
    }

    public static string? ResolveMuMuManagerExe(string installDir)
    {
        if (string.IsNullOrWhiteSpace(installDir)) return null;
        var candidates = new[]
        {
            Path.Combine(installDir, "nx_main", "MuMuManager.exe"),
            Path.Combine(installDir, "shell", "MuMuManager.exe"),
            Path.Combine(installDir, "MuMuManager.exe")
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    public static string? ResolveAdbExe(string installDir)
    {
        if (string.IsNullOrWhiteSpace(installDir)) return null;
        var candidates = new[]
        {
            Path.Combine(installDir, "nx_main", "adb.exe"),
            Path.Combine(installDir, "shell", "adb.exe"),
            Path.Combine(installDir, "adb.exe")
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    public static bool IsValidMuMuDir(string? dir) =>
        !string.IsNullOrWhiteSpace(dir) && ResolveMuMuManagerExe(dir) is not null;

    public static string? DetectMuMuInstallDir()
    {
        var candidates = new[]
        {
            @"C:\MuMuPlayerGlobal",
            @"D:\MuMuPlayerGlobal",
            @"C:\Program Files\Netease\MuMuPlayerGlobal-12.0",
            @"C:\Program Files\Netease\MuMu Player 12",
            @"D:\Program Files\Netease\MuMuPlayerGlobal-12.0",
            @"D:\Program Files\Netease\MuMu Player 12"
        };

        foreach (var path in candidates)
        {
            if (IsValidMuMuDir(path))
                return path;
        }

        return null;
    }

    public static string? DetectScrcpyExe()
    {
        var managed = Path.Combine(ManagedScrcpyDir, "scrcpy.exe");
        if (File.Exists(managed)) return managed;

        var appLocal = Path.Combine(AppContext.BaseDirectory, "scrcpy", "scrcpy.exe");
        if (File.Exists(appLocal)) return appLocal;

        var sameDir = Path.Combine(AppContext.BaseDirectory, "scrcpy.exe");
        if (File.Exists(sameDir)) return sameDir;

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim(), "scrcpy.exe");
                if (File.Exists(candidate)) return candidate;
            }
            catch
            {
                // Ignore invalid PATH segments
            }
        }

        return null;
    }
}
