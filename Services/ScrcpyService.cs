using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using MuMuLiteHeadless.Models;

namespace MuMuLiteHeadless.Services;

public sealed class ScrcpyService
{
    private readonly HttpClient _http;

    public ScrcpyService()
    {
        _http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("MuMuLiteHeadless", AppUpdaterService.GetCurrentVersion()));
    }

    public async Task<string> DownloadOfficialScrcpyAsync(
        IProgress<string>? statusProgress = null,
        CancellationToken ct = default)
    {
        statusProgress?.Report("Mencari rilis resmi scrcpy terbaru dari GitHub...");

        using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/Genymobile/scrcpy/releases/latest");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        using var resp = await _http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;

        string? zipUrl = null;
        string? zipName = null;
        if (root.TryGetProperty("assets", out var assets))
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.GetProperty("name").GetString() ?? "";
                if (name.Contains("win64", StringComparison.OrdinalIgnoreCase) &&
                    name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    zipUrl = asset.GetProperty("browser_download_url").GetString();
                    zipName = name;
                    break;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(zipUrl))
            throw new InvalidOperationException("Paket scrcpy-win64 (.zip) tidak ditemukan pada rilis terbaru GitHub.");

        var tempZip = Path.Combine(Path.GetTempPath(), zipName ?? "scrcpy-win64.zip");
        statusProgress?.Report($"Mengunduh {zipName}...");

        using (var dlResp = await _http.GetAsync(zipUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            dlResp.EnsureSuccessStatusCode();
            var total = dlResp.Content.Headers.ContentLength ?? 0;
            await using var input = await dlResp.Content.ReadAsStreamAsync(ct);
            await using var output = File.Create(tempZip);

            var buffer = new byte[32 * 1024];
            long downloaded = 0;
            int read;
            var lastTick = Environment.TickCount64;
            while ((read = await input.ReadAsync(buffer, ct)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), ct);
                downloaded += read;
                var now = Environment.TickCount64;
                if (now - lastTick >= 200)
                {
                    lastTick = now;
                    var mb = downloaded / (1024.0 * 1024.0);
                    statusProgress?.Report(total > 0
                        ? $"Mengunduh scrcpy: {mb:0.1} / {total / (1024.0 * 1024.0):0.1} MB ({downloaded * 100 / total}%)"
                        : $"Mengunduh scrcpy: {mb:0.1} MB");
                }
            }
        }

        statusProgress?.Report("Mengekstrak scrcpy...");
        var targetDir = SettingsService.ManagedScrcpyDir;
        if (Directory.Exists(targetDir))
        {
            try { Directory.Delete(targetDir, recursive: true); } catch { /* ignore locked files */ }
        }
        Directory.CreateDirectory(targetDir);

        var tempExtract = Path.Combine(Path.GetTempPath(), $"scrcpy_extract_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempExtract);

        try
        {
            ZipFile.ExtractToDirectory(tempZip, tempExtract, overwriteFiles: true);
            var exeFound = Directory.GetFiles(tempExtract, "scrcpy.exe", SearchOption.AllDirectories).FirstOrDefault()
                ?? throw new InvalidOperationException("scrcpy.exe tidak ditemukan di dalam arsip zip.");

            var sourceRoot = Path.GetDirectoryName(exeFound)!;
            foreach (var file in Directory.GetFiles(sourceRoot))
            {
                File.Copy(file, Path.Combine(targetDir, Path.GetFileName(file)), overwrite: true);
            }
        }
        finally
        {
            try { File.Delete(tempZip); } catch { }
            try { Directory.Delete(tempExtract, recursive: true); } catch { }
        }

        var finalExe = Path.Combine(targetDir, "scrcpy.exe");
        statusProgress?.Report("scrcpy siap digunakan!");
        return finalExe;
    }

    public Process LaunchViewer(string scrcpyExe, string adbSerial, string windowTitle, AppSettings settings, string? adbOverrideExe = null)
    {
        if (!File.Exists(scrcpyExe))
            throw new FileNotFoundException("scrcpy.exe tidak ditemukan.", scrcpyExe);

        var psi = new ProcessStartInfo(scrcpyExe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(scrcpyExe)!
        };

        if (!string.IsNullOrWhiteSpace(adbOverrideExe) && File.Exists(adbOverrideExe))
            psi.Environment["ADB"] = adbOverrideExe;

        psi.ArgumentList.Add("-s");
        psi.ArgumentList.Add(adbSerial);
        psi.ArgumentList.Add("--window-title");
        psi.ArgumentList.Add(windowTitle);
        psi.ArgumentList.Add("--max-fps");
        psi.ArgumentList.Add(Math.Clamp(settings.ScrcpyMaxFps, 10, 60).ToString());
        psi.ArgumentList.Add("--video-bit-rate");
        psi.ArgumentList.Add(string.IsNullOrWhiteSpace(settings.ScrcpyBitRate) ? "2M" : settings.ScrcpyBitRate.Trim());

        if (settings.ScrcpyMaxSize >= 480)
        {
            psi.ArgumentList.Add("--max-size");
            psi.ArgumentList.Add(settings.ScrcpyMaxSize.ToString());
        }

        if (settings.DisableScrcpyAudio)
            psi.ArgumentList.Add("--no-audio");

        psi.ArgumentList.Add("--stay-awake");
        psi.ArgumentList.Add("--render-driver=direct3d");

        return Process.Start(psi) ?? throw new InvalidOperationException("Gagal membuka jendela scrcpy.");
    }
}
