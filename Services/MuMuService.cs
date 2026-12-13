using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using MuMuLiteHeadless.Models;

namespace MuMuLiteHeadless.Services;

public sealed class MuMuService
{
    public static readonly IReadOnlyList<PerformancePreset> Presets = new[]
    {
        new PerformancePreset(
            Id: "potato",
            Title: "Ultra-Lite (Laptop Jadul)",
            Subtitle: "1 Core • 1.5 GB RAM • 540x960 • 30 FPS • DirectX • Dynamic FPS",
            CpuCores: 1,
            MemoryGb: 1.5,
            GpuMode: "low",
            RendererMode: "dx",
            ResolutionMode: "phone.3",
            MaxFps: 30,
            DynamicFps: true,
            DynamicLowFps: 10,
            ForceDiscreteGpu: false),
        new PerformancePreset(
            Id: "lite_daily",
            Title: "Ringan / Harian (GApps)",
            Subtitle: "2 Core • 2.0 GB RAM • 720x1280 • 30 FPS • DirectX • Dynamic FPS",
            CpuCores: 2,
            MemoryGb: 2.0,
            GpuMode: "low",
            RendererMode: "dx",
            ResolutionMode: "phone.2",
            MaxFps: 30,
            DynamicFps: true,
            DynamicLowFps: 15,
            ForceDiscreteGpu: false),
        new PerformancePreset(
            Id: "balanced",
            Title: "Seimbang (Landscape)",
            Subtitle: "2 Core • 3.0 GB RAM • 1280x720 • 60 FPS • DirectX",
            CpuCores: 2,
            MemoryGb: 3.0,
            GpuMode: "middle",
            RendererMode: "dx",
            ResolutionMode: "tablet.2",
            MaxFps: 60,
            DynamicFps: false,
            DynamicLowFps: 15,
            ForceDiscreteGpu: false)
    };

    private static readonly string[] BloatwareProcessNames =
    {
        "MuMuNxMain",
        "MuMuStatisticsReporter",
        "MuMuPlayerRemoteBackend",
        "MuMuPlayerRemoteHealthd",
        "MuMuNxUpdater",
        "MuMuWechatMiniGame",
        "crashpad_handler"
    };

    public string InstallDir { get; set; } = "";

    public string? ManagerExe => SettingsService.ResolveMuMuManagerExe(InstallDir);
    public string? AdbExe => SettingsService.ResolveAdbExe(InstallDir);
    public bool IsConfigured => ManagerExe is not null;

    public async Task<string?> GetMuMuVersionAsync(CancellationToken ct = default)
    {
        var res = await RunManagerAsync(new[] { "version" }, ct);
        if (!res.IsSuccess || string.IsNullOrWhiteSpace(res.StdOut)) return null;

        var jsonText = ExtractJsonPayload(res.StdOut);
        if (!string.IsNullOrWhiteSpace(jsonText))
        {
            try
            {
                using var doc = JsonDocument.Parse(jsonText);
                var v = GetString(doc.RootElement, "version");
                if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
            }
            catch
            {
                // Fallback to raw trimmed output
            }
        }

        return res.StdOut.Trim();
    }

    public async Task<List<MuMuInstanceInfo>> GetInstancesAsync(CancellationToken ct = default)
    {
        var list = new List<MuMuInstanceInfo>();
        var res = await RunManagerAsync(new[] { "info", "-v", "all" }, ct);
        if (!res.IsSuccess || string.IsNullOrWhiteSpace(res.StdOut))
            return list;

        var jsonText = ExtractJsonPayload(res.StdOut);
        if (string.IsNullOrWhiteSpace(jsonText))
            return list;

        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            var root = doc.RootElement;

            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("index", out _))
                {
                    var single = ParseInstanceElement(root);
                    if (single is not null) list.Add(single);
                }
                else
                {
                    foreach (var prop in root.EnumerateObject())
                    {
                        if (prop.Value.ValueKind == JsonValueKind.Object)
                        {
                            var inst = ParseInstanceElement(prop.Value, prop.Name);
                            if (inst is not null) list.Add(inst);
                        }
                    }
                }
            }
        }
        catch
        {
            return list;
        }

        list.Sort((a, b) => a.Index.CompareTo(b.Index));

        foreach (var inst in list)
        {
            await EnrichInstanceSettingsAsync(inst, ct);
        }

        return list;
    }

    public async Task<MuMuInstanceInfo?> GetInstanceInfoAsync(int vmIndex, CancellationToken ct = default)
    {
        var res = await RunManagerAsync(new[] { "info", "-v", vmIndex.ToString(CultureInfo.InvariantCulture) }, ct);
        if (!res.IsSuccess || string.IsNullOrWhiteSpace(res.StdOut)) return null;

        var jsonText = ExtractJsonPayload(res.StdOut);
        if (string.IsNullOrWhiteSpace(jsonText)) return null;

        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            var root = doc.RootElement;
            if (root.TryGetProperty("index", out _))
                return ParseInstanceElement(root);

            if (root.TryGetProperty(vmIndex.ToString(CultureInfo.InvariantCulture), out var nested))
                return ParseInstanceElement(nested, vmIndex.ToString(CultureInfo.InvariantCulture));
        }
        catch
        {
            // Ignore malformed output
        }

        return null;
    }

    private async Task EnrichInstanceSettingsAsync(MuMuInstanceInfo inst, CancellationToken ct)
    {
        var res = await RunManagerAsync(new[] { "setting", "-v", inst.Index.ToString(CultureInfo.InvariantCulture), "-a" }, ct);
        if (!res.IsSuccess || string.IsNullOrWhiteSpace(res.StdOut)) return;

        var jsonText = ExtractJsonPayload(res.StdOut);
        if (string.IsNullOrWhiteSpace(jsonText)) return;

        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            var root = doc.RootElement;

            inst.VmCpu = GetString(root, "vm_cpu") ?? GetString(root, "performance_cpu.custom") ?? "-";
            inst.VmMem = FormatNumeric(GetString(root, "vm_mem") ?? GetString(root, "performance_mem.custom"));
            inst.RendererMode = GetString(root, "renderer_mode") ?? "-";
            inst.MaxFps = GetString(root, "max_frame_rate") ?? "-";
            inst.RootPermission = string.Equals(GetString(root, "root_permission"), "true", StringComparison.OrdinalIgnoreCase);

            var w = FormatNumeric(GetString(root, "resolution_width"));
            var h = FormatNumeric(GetString(root, "resolution_height"));
            inst.ResolutionSummary = (w != "-" && h != "-") ? $"{w}x{h}" : (GetString(root, "resolution_mode") ?? "-");
        }
        catch
        {
            // Ignore settings enrichment error
        }
    }

    public async Task<CommandResult> CreateLiteInstanceAsync(string? customName = null, CancellationToken ct = default)
    {
        var before = (await GetInstancesAsync(ct)).Select(x => x.Index).ToHashSet();
        var createRes = await RunManagerAsync(new[] { "create", "-m" }, ct);
        if (!createRes.IsSuccess) return createRes;

        var after = await GetInstancesAsync(ct);
        var created = after.FirstOrDefault(x => !before.Contains(x.Index)) ?? after.LastOrDefault();
        if (created is not null)
        {
            var label = string.IsNullOrWhiteSpace(customName) ? $"MuMu Lite #{created.Index}" : customName.Trim();
            await RenameInstanceAsync(created.Index, label, ct);
            await ApplyPresetAsync(created.Index, Presets[0], ct);
        }

        return createRes;
    }

    public Task<CommandResult> RenameInstanceAsync(int vmIndex, string newName, CancellationToken ct = default) =>
        RunManagerAsync(new[] { "rename", "-v", vmIndex.ToString(CultureInfo.InvariantCulture), "-n", newName }, ct);

    public Task<CommandResult> DeleteInstanceAsync(int vmIndex, CancellationToken ct = default) =>
        RunManagerAsync(new[] { "delete", "-v", vmIndex.ToString(CultureInfo.InvariantCulture) }, ct);

    public Task<CommandResult> ApplyPresetAsync(int vmIndex, PerformancePreset preset, CancellationToken ct = default)
    {
        return ApplyCustomSettingsAsync(
            vmIndex,
            cpuCores: preset.CpuCores,
            memoryGb: preset.MemoryGb,
            gpuMode: preset.GpuMode,
            rendererMode: preset.RendererMode,
            resolutionMode: preset.ResolutionMode,
            maxFps: preset.MaxFps,
            dynamicFps: preset.DynamicFps,
            dynamicLowFps: preset.DynamicLowFps,
            forceDiscreteGpu: preset.ForceDiscreteGpu,
            ct: ct);
    }

    public Task<CommandResult> ApplyCustomSettingsAsync(
        int vmIndex,
        int cpuCores,
        double memoryGb,
        string gpuMode,
        string rendererMode,
        string resolutionMode,
        int maxFps,
        bool dynamicFps,
        int dynamicLowFps,
        bool forceDiscreteGpu,
        CancellationToken ct = default)
    {
        var memStr = memoryGb.ToString("0.000000", CultureInfo.InvariantCulture);
        var args = new List<string>
        {
            "setting", "-v", vmIndex.ToString(CultureInfo.InvariantCulture),
            "-k", "performance_mode", "-val", "custom",
            "-k", "performance_cpu.custom", "-val", cpuCores.ToString(CultureInfo.InvariantCulture),
            "-k", "performance_mem.custom", "-val", memStr,
            "-k", "gpu_mode", "-val", gpuMode,
            "-k", "renderer_mode", "-val", rendererMode,
            "-k", "renderer_strategy", "-val", "auto",
            "-k", "force_discrete_graphics", "-val", forceDiscreteGpu ? "true" : "false",
            "-k", "resolution_mode", "-val", resolutionMode,
            "-k", "max_frame_rate", "-val", maxFps.ToString(CultureInfo.InvariantCulture),
            "-k", "dynamic_adjust_frame_rate", "-val", dynamicFps ? "true" : "false",
            "-k", "dynamic_low_frame_rate_limit", "-val", dynamicLowFps.ToString(CultureInfo.InvariantCulture),
            "-k", "vertical_sync", "-val", "false",
            "-k", "app_keptlive", "-val", "false",
            "-k", "joystick_auto_connect", "-val", "false",
            "-k", "quit_confirm", "-val", "false"
        };

        return RunManagerAsync(args, ct);
    }

    public Task<CommandResult> LaunchVmAsync(int vmIndex, string? packageName = null, CancellationToken ct = default)
    {
        var args = new List<string> { "control", "-v", vmIndex.ToString(CultureInfo.InvariantCulture), "launch" };
        if (!string.IsNullOrWhiteSpace(packageName))
        {
            args.Add("-pkg");
            args.Add(packageName.Trim());
        }
        return RunManagerAsync(args, ct);
    }

    public Task<CommandResult> ShutdownVmAsync(int vmIndex, CancellationToken ct = default) =>
        RunManagerAsync(new[] { "control", "-v", vmIndex.ToString(CultureInfo.InvariantCulture), "shutdown" }, ct);

    public Task<CommandResult> RestartVmAsync(int vmIndex, CancellationToken ct = default) =>
        RunManagerAsync(new[] { "control", "-v", vmIndex.ToString(CultureInfo.InvariantCulture), "restart" }, ct);

    public Task<CommandResult> HideWindowAsync(int vmIndex, CancellationToken ct = default) =>
        RunManagerAsync(new[] { "control", "-v", vmIndex.ToString(CultureInfo.InvariantCulture), "hide_window" }, ct);

    public Task<CommandResult> ShowWindowAsync(int vmIndex, CancellationToken ct = default) =>
        RunManagerAsync(new[] { "control", "-v", vmIndex.ToString(CultureInfo.InvariantCulture), "show_window" }, ct);

    public Task<CommandResult> ConnectAdbAsync(int vmIndex, CancellationToken ct = default) =>
        RunManagerAsync(new[] { "adb", "-v", vmIndex.ToString(CultureInfo.InvariantCulture), "-c", "connect" }, ct);

    public Task<CommandResult> SendKeyEventAsync(int vmIndex, string keyCommand, CancellationToken ct = default) =>
        RunManagerAsync(new[] { "adb", "-v", vmIndex.ToString(CultureInfo.InvariantCulture), "-c", keyCommand }, ct);

    public Task<CommandResult> InstallApkAsync(int vmIndex, string apkPath, CancellationToken ct = default) =>
        RunManagerAsync(new[] { "control", "-v", vmIndex.ToString(CultureInfo.InvariantCulture), "app", "install", "-apk", apkPath }, ct);

    public Task<CommandResult> LaunchAppAsync(int vmIndex, string packageName, CancellationToken ct = default) =>
        RunManagerAsync(new[] { "control", "-v", vmIndex.ToString(CultureInfo.InvariantCulture), "app", "launch", "-pkg", packageName }, ct);

    public async Task<List<InstalledAndroidApp>> GetInstalledAppsAsync(int vmIndex, CancellationToken ct = default)
    {
        var apps = new List<InstalledAndroidApp>();
        var res = await RunManagerAsync(new[] { "control", "-v", vmIndex.ToString(CultureInfo.InvariantCulture), "app", "info", "-i" }, ct);
        if (!res.IsSuccess || string.IsNullOrWhiteSpace(res.StdOut)) return apps;

        var jsonText = ExtractJsonPayload(res.StdOut);
        if (string.IsNullOrWhiteSpace(jsonText)) return apps;

        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in root.EnumerateObject())
                {
                    if (prop.Name is "active" or "error_code" or "errcode" or "errmsg") continue;
                    if (prop.Value.ValueKind == JsonValueKind.Object)
                    {
                        var appName = GetString(prop.Value, "app_name") ?? GetString(prop.Value, "name") ?? prop.Name;
                        apps.Add(new InstalledAndroidApp(prop.Name, appName));
                    }
                    else if (prop.Value.ValueKind == JsonValueKind.String)
                    {
                        apps.Add(new InstalledAndroidApp(prop.Name, prop.Value.GetString() ?? prop.Name));
                    }
                }
            }
        }
        catch
        {
            // Fallback to empty list
        }

        return apps.OrderBy(a => a.DisplayLabel, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<CommandResult> DisableAndroidAnimationsAsync(int vmIndex, CancellationToken ct = default)
    {
        await ConnectAdbAsync(vmIndex, ct);
        var r1 = await RunManagerAsync(new[] { "adb", "-v", vmIndex.ToString(CultureInfo.InvariantCulture), "-c", "settings put global window_animation_scale 0" }, ct);
        await RunManagerAsync(new[] { "adb", "-v", vmIndex.ToString(CultureInfo.InvariantCulture), "-c", "settings put global transition_animation_scale 0" }, ct);
        await RunManagerAsync(new[] { "adb", "-v", vmIndex.ToString(CultureInfo.InvariantCulture), "-c", "settings put global animator_duration_scale 0" }, ct);
        return r1;
    }

    public async Task<(bool Ready, MuMuInstanceInfo? Info)> WaitForBootAndHideAsync(
        int vmIndex,
        bool hideWindow,
        bool killBloatware,
        IProgress<string>? statusProgress = null,
        CancellationToken ct = default)
    {
        var deadline = DateTime.UtcNow.AddSeconds(95);
        var hideSent = false;

        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();

            if (killBloatware)
                KillBloatwareProcesses();

            var info = await GetInstanceInfoAsync(vmIndex, ct);
            if (info is not null)
            {
                if (hideWindow && info.IsProcessStarted && !hideSent)
                {
                    await HideWindowAsync(vmIndex, ct);
                    hideSent = true;
                }

                if (info.IsAndroidStarted && info.AdbPort > 0)
                {
                    if (hideWindow)
                    {
                        await HideWindowAsync(vmIndex, ct);
                        info.IsHeadlessHidden = true;
                    }

                    statusProgress?.Report($"Android aktif di ADB {info.AdbAddress}. Menghubungkan ADB...");
                    await ConnectAdbAsync(vmIndex, ct);
                    return (true, info);
                }

                statusProgress?.Report(info.IsProcessStarted
                    ? "Mesin Android sedang booting (mode headless)..."
                    : "Menunggu proses VM MuMu menyala...");
            }

            await Task.Delay(1500, ct);
        }

        return (false, await GetInstanceInfoAsync(vmIndex, ct));
    }

    public (int KilledCount, double FreedMemoryMb) KillBloatwareProcesses()
    {
        int count = 0;
        long bytes = 0;

        foreach (var procName in BloatwareProcessNames)
        {
            try
            {
                foreach (var proc in Process.GetProcessesByName(procName))
                {
                    using (proc)
                    {
                        try
                        {
                            bytes += proc.WorkingSet64;
                            proc.Kill(entireProcessTree: true);
                            count++;
                        }
                        catch
                        {
                            // Process already exited or elevated
                        }
                    }
                }
            }
            catch
            {
                // Ignore enumeration errors
            }
        }

        return (count, bytes / (1024.0 * 1024.0));
    }

    public async Task<CommandResult> RunManagerAsync(IEnumerable<string> args, CancellationToken ct = default)
    {
        var exe = ManagerExe;
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
            return new CommandResult(-1, "", "MuMuManager.exe tidak ditemukan. Pilih folder instalasi MuMu Player 12 terlebih dahulu.");

        return await RunProcessAsync(exe, args, Path.GetDirectoryName(exe)!, ct);
    }

    public static async Task<CommandResult> RunProcessAsync(
        string executable,
        IEnumerable<string> args,
        string? workingDir = null,
        CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = workingDir ?? Path.GetDirectoryName(executable) ?? Environment.CurrentDirectory
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException($"Gagal menjalankan {Path.GetFileName(executable)}");

        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);

        await process.WaitForExitAsync(ct);
        return new CommandResult(process.ExitCode, await stdoutTask, await stderrTask);
    }

    private static MuMuInstanceInfo? ParseInstanceElement(JsonElement el, string? fallbackKey = null)
    {
        var idxStr = GetString(el, "index") ?? fallbackKey;
        if (!int.TryParse(idxStr, out var idx))
            return null;

        var info = new MuMuInstanceInfo
        {
            Index = idx,
            Name = GetString(el, "name") ?? $"Device #{idx}",
            AndroidVersion = GetString(el, "android_version") ?? "12.0",
            IsProcessStarted = GetBool(el, "is_process_started"),
            IsAndroidStarted = GetBool(el, "is_android_started"),
            HyperVEnabled = GetBool(el, "hyperv_enabled"),
            AdbHostIp = GetString(el, "adb_host_ip") ?? "127.0.0.1",
            AdbPort = GetInt(el, "adb_port"),
            DiskSizeBytes = GetLong(el, "disk_size_bytes")
        };

        // Some MuMu builds report port only when running; fallback default formula only if running & missing
        if (info.AdbPort == 0 && info.IsAndroidStarted)
            info.AdbPort = 16384 + (idx * 32);

        return info;
    }

    private static string? ExtractJsonPayload(string text)
    {
        var startObj = text.IndexOf('{');
        var endObj = text.LastIndexOf('}');
        if (startObj >= 0 && endObj > startObj)
            return text.Substring(startObj, endObj - startObj + 1);
        return null;
    }

    private static string? GetString(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var val)) return null;
        return val.ValueKind switch
        {
            JsonValueKind.String => val.GetString(),
            JsonValueKind.Number => val.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null
        };
    }

    private static bool GetBool(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var val)) return false;
        if (val.ValueKind == JsonValueKind.True) return true;
        if (val.ValueKind == JsonValueKind.String)
            return string.Equals(val.GetString(), "true", StringComparison.OrdinalIgnoreCase);
        return false;
    }

    private static int GetInt(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var val)) return 0;
        if (val.ValueKind == JsonValueKind.Number && val.TryGetInt32(out var n)) return n;
        if (val.ValueKind == JsonValueKind.String && int.TryParse(val.GetString(), out var s)) return s;
        return 0;
    }

    private static long GetLong(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var val)) return 0;
        if (val.ValueKind == JsonValueKind.Number && val.TryGetInt64(out var n)) return n;
        if (val.ValueKind == JsonValueKind.String && long.TryParse(val.GetString(), out var s)) return s;
        return 0;
    }

    private static string FormatNumeric(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "-";
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var val))
        {
            return Math.Abs(val - Math.Round(val)) < 0.01
                ? Math.Round(val).ToString(CultureInfo.InvariantCulture)
                : val.ToString("0.#", CultureInfo.InvariantCulture);
        }
        return raw;
    }
}
