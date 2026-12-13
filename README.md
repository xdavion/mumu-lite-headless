# MuMu Lite Headless

Controller desktop Windows ringan (C# / WPF .NET 10) untuk menjalankan **MuMu Player 12** secara **headless**, membuang beban UI Chromium/bloatware MuMu, menerapkan preset spek rendah untuk laptop jadul, dan menampilkan layar Android menggunakan **scrcpy** yang super hemat RAM.

## Fitur Utama

- **Start Headless + Auto-Hide MuMu Window**: Menjalankan VM Android lewat `MuMuManager.exe`, menyembunyikan jendela Qt MuMu, dan menghubungkan ADB otomatis.
- **Auto-Kill Bloatware MuMu**: Mematikan proses background berat seperti `MuMuNxMain` (Chromium/Store), `MuMuStatisticsReporter`, `MuMuPlayerRemoteBackend`, `MuMuNxUpdater`, dan `MuMuWechatMiniGame` tanpa mematikan VM Android.
- **Viewer Scrcpy 1-Klik**: Deteksi otomatis `scrcpy.exe` atau unduh langsung rilis resmi dari GitHub (`Genymobile/scrcpy`), lengkap dengan preset ringan (`20/30 FPS`, `Max Size 720/960`, `Bitrate 1M/2M`, dan opsi matikan audio).
- **Preset Optimasi Laptop Jadul**:
  - **Ultra-Lite (Laptop Jadul)**: 1 Core, 1.5 GB RAM, 540×960, 30 FPS, DirectX, Dynamic FPS aktif.
  - **Ringan / Harian (GApps)**: 2 Core, 2.0 GB RAM, 720×1280, 30 FPS, DirectX, Dynamic FPS aktif.
  - **Seimbang**: 2 Core, 3.0 GB RAM, 1280×720, 60 FPS, DirectX.
  - **Buat Instance Lite (`+ Buat Instance Lite`)**: Membuat VM baru dengan mode `mini-disk` (`MuMuManager create -m`) + preset Ultra-Lite.
  - **Matikan Animasi Android (0x)** via ADB agar UI Android terasa instan.
- **Aplikasi & Google Apps**: Shortcut buka Google Play Store, Pengaturan Android, daftar app terpasang + pencarian, navigasi cepat, dan install `.apk` / `.apks` / `.xapk` (termasuk drag & drop).
- **In-App Auto-Update**: Pengecekan otomatis saat startup & tombol manual **Cek Pembaruan** dari GitHub Releases (`deathhc/mumu-lite-headless`) dengan fallback `update.json`.

## Build Lokal

```powershell
dotnet build MuMuLiteHeadless.csproj -c Release
```

Atau publish single-file portable:

```powershell
dotnet publish MuMuLiteHeadless.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish-out
```
