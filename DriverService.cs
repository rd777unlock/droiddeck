using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;

namespace DeviceHub;

internal sealed record DriverCatalogItem(
    string Id,
    string Brand,
    string Name,
    string Category,
    string Description,
    string FileName,
    string DownloadUrl,
    string InstallMethod, // "direct-inf", "direct-exe", "direct-zip", "winget"
    string WingetId);

internal sealed record InstalledDriverEntry(
    string PublishedName,
    string OriginalName,
    string Provider,
    string ClassName,
    string Version);

internal sealed record DownloadedDriverEntry(
    string FileName,
    string FullPath,
    long SizeBytes,
    string SizeLabel,
    string Extension,
    string ModifiedAt);

/// <summary>
/// Direct in-app USB Driver Manager for Windows (no browser redirects).
/// Supports direct HTTPS download + pnputil/exe installation and official WinGet silent install,
/// plus local library management in Downloads\DroidDeck-Drivers.
/// </summary>
internal sealed class DriverService : IDisposable
{
    private readonly HttpClient _http;
    public string DriversDirectory { get; }

    public DriverService()
    {
        DriversDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads",
            "DroidDeck-Drivers");
        var handler = new SocketsHttpHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 5 };
        _http = new HttpClient(handler, disposeHandler: true) { Timeout = TimeSpan.FromMinutes(15) };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DroidDeck", UpdateService.CurrentVersion));
    }

    public static IReadOnlyList<DriverCatalogItem> GetOfficialCatalog() =>
    [
        new(
            Id: "google-usb",
            Brand: "Google / Android / Xiaomi / Motorola",
            Name: "Google USB Driver (ADB & Fastboot Oficial)",
            Category: "ADB / Fastboot",
            Description: "Driver USB oficial da Google (.inf) para Android, Pixel, Xiaomi e Motorola em modo ADB e Fastboot. Baixa e instala direto no Windows.",
            FileName: "google-usb-driver-r13.zip",
            DownloadUrl: "https://dl.google.com/android/repository/usb_driver_r13-windows.zip",
            InstallMethod: "direct-inf",
            WingetId: ""),
        new(
            Id: "platform-tools",
            Brand: "Google / Android",
            Name: "Android Platform-Tools (ADB + Fastboot)",
            Category: "ADB / Fastboot",
            Description: "Pacote oficial atualizado da Google com adb.exe e fastboot.exe. Baixa e extrai direto na pasta de drivers.",
            FileName: "platform-tools-latest-windows.zip",
            DownloadUrl: "https://dl.google.com/android/repository/platform-tools-latest-windows.zip",
            InstallMethod: "direct-zip",
            WingetId: ""),
        new(
            Id: "samsung-usb",
            Brand: "Samsung",
            Name: "Samsung USB Driver & DeX (ADB + Download Mode / Odin)",
            Category: "Samsung / Odin",
            Description: "Instala diretamente via pacote oficial Samsung (WinGet) os drivers USB de porta ID:COM, Modo Download (Odin), MTP e ADB sem abrir navegador.",
            FileName: "Samsung-USB-Official",
            DownloadUrl: "",
            InstallMethod: "winget",
            WingetId: "Samsung.DeX"),
        new(
            Id: "apple-amds",
            Brand: "Apple / iPhone / iPad",
            Name: "Apple Mobile Device USB Support (iTunes Oficial)",
            Category: "iPhone / IPSW",
            Description: "Instala diretamente via pacote oficial Apple (WinGet) o driver USB para iPhone em modo Normal, Recovery e DFU sem redirecionamento.",
            FileName: "Apple-Mobile-Device-Support",
            DownloadUrl: "",
            InstallMethod: "winget",
            WingetId: "Apple.iTunes"),
        new(
            Id: "zadig-winusb",
            Brand: "Universal / MTK / Qualcomm / UniSoC / DFU",
            Name: "Zadig WinUSB / libusbK (Fastboot, DFU, Heimdall)",
            Category: "Universal USB",
            Description: "Baixa direto do GitHub oficial e inicia o instalador WinUSB/libusbK para reconhecer portas Fastboot, DFU, MediaTek ou Qualcomm.",
            FileName: "zadig-2.9.exe",
            DownloadUrl: "https://github.com/pbatard/libwdi/releases/download/v1.5.1/zadig-2.9.exe",
            InstallMethod: "direct-exe",
            WingetId: "")
    ];

    public IReadOnlyList<DownloadedDriverEntry> ListDownloadedDrivers()
    {
        Directory.CreateDirectory(DriversDirectory);
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".exe", ".msi", ".zip", ".inf", ".cab" };
        var list = new List<DownloadedDriverEntry>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(DriversDirectory, "*.*", SearchOption.TopDirectoryOnly))
            {
                var ext = Path.GetExtension(file);
                if (!allowed.Contains(ext)) continue;
                var fi = new FileInfo(file);
                if (fi.Length <= 0) continue;
                list.Add(new DownloadedDriverEntry(
                    FileName: fi.Name,
                    FullPath: fi.FullName,
                    SizeBytes: fi.Length,
                    SizeLabel: BackupService.FormatBytes(fi.Length),
                    Extension: ext.TrimStart('.').ToUpperInvariant(),
                    ModifiedAt: fi.LastWriteTime.ToString("dd/MM/yyyy HH:mm")));
            }
        }
        catch { }
        return list.OrderByDescending(x => x.ModifiedAt, StringComparer.Ordinal).ThenBy(x => x.FileName, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public async Task<IReadOnlyList<InstalledDriverEntry>> ListInstalledMobileDriversAsync(CancellationToken ct = default)
    {
        var results = new List<InstalledDriverEntry>();
        try
        {
            var pnputil = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "pnputil.exe");
            if (!File.Exists(pnputil)) return results;

            var res = await ProcessRunner.RunAsync(pnputil, new[] { "/enum-drivers" }, TimeSpan.FromSeconds(15), ct);
            if (!res.Success && string.IsNullOrWhiteSpace(res.Output)) return results;

            var blocks = Regex.Split(res.Output, @"(?:\r?\n){2,}");
            foreach (var block in blocks)
            {
                if (!Regex.IsMatch(block, @"samsung|google|android|adb|fastboot|apple|motorola|xiaomi|qualcomm|mediatek|mtk|winusb|libusb|spreadtrum|unisoc", RegexOptions.IgnoreCase))
                    continue;

                string Field(string pat)
                {
                    var m = Regex.Match(block, pat, RegexOptions.Multiline | RegexOptions.IgnoreCase);
                    return m.Success ? m.Groups[1].Value.Trim() : "";
                }

                var pub = Field(@"^(?:Published Name|Nome Publicado)\s*:\s*(.+)$");
                var orig = Field(@"^(?:Original Name|Nome Original)\s*:\s*(.+)$");
                var prov = Field(@"^(?:Provider Name|Nome do Provedor)\s*:\s*(.+)$");
                var cls = Field(@"^(?:Class Name|Nome da Classe)\s*:\s*(.+)$");
                var ver = Field(@"^(?:Driver Version|Versão do Driver|Vers.o do Driver)\s*:\s*(.+)$");

                if (string.IsNullOrWhiteSpace(pub) && string.IsNullOrWhiteSpace(orig)) continue;
                results.Add(new InstalledDriverEntry(pub, orig, prov, cls, ver));
            }
        }
        catch { }
        return results.OrderBy(d => d.Provider, StringComparer.OrdinalIgnoreCase).ThenBy(d => d.OriginalName, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public async Task<string> DownloadAndOptionallyInstallAsync(string driverId, bool autoInstall, Action<string, int?> onProgress, CancellationToken ct = default)
    {
        var item = GetOfficialCatalog().FirstOrDefault(d => d.Id.Equals(driverId, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Driver não encontrado no catálogo oficial.");

        if (item.InstallMethod == "winget")
        {
            onProgress($"Instalando diretamente via WinGet oficial ({item.WingetId})…", 20);
            var winget = FindWinGet()
                ?? throw new InvalidOperationException("WinGet não encontrado neste Windows. Importe o instalador .exe/.inf manualmente em 'Importar Driver'.");
            var res = await ProcessRunner.RunAsync(
                winget,
                new[] { "install", "--id", item.WingetId, "-e", "--silent", "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity" },
                TimeSpan.FromMinutes(10),
                ct,
                line =>
                {
                    if (!string.IsNullOrWhiteSpace(line)) onProgress($"{item.Brand}: {line.Trim()}", null);
                });
            if (!res.Success && !res.Combined.Contains("already installed", StringComparison.OrdinalIgnoreCase) && !res.Combined.Contains("já instalado", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Instalação via WinGet retornou código {res.ExitCode}: {(res.Combined.Length > 260 ? res.Combined[^260..] : res.Combined)}");
            onProgress($"Driver oficial instalado: {item.Name}", 100);
            return $"Driver oficial instalado diretamente pelo app: {item.Name}";
        }

        if (!Uri.TryCreate(item.DownloadUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("Apenas links HTTPS oficiais são permitidos.");

        Directory.CreateDirectory(DriversDirectory);
        var finalPath = Path.Combine(DriversDirectory, Path.GetFileName(item.FileName));
        var partPath = finalPath + ".part";

        using var req = new HttpRequestMessage(HttpMethod.Get, uri);
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        var finalUri = resp.RequestMessage?.RequestUri;
        if (finalUri is null || finalUri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("Redirecionamento não-HTTPS bloqueado por segurança.");
        resp.EnsureSuccessStatusCode();

        var total = resp.Content.Headers.ContentLength ?? 0;
        long received = 0;
        try
        {
            await using (var remote = await resp.Content.ReadAsStreamAsync(ct))
            await using (var local = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, true))
            {
                var buf = new byte[128 * 1024];
                var lastTick = DateTime.UtcNow;
                int read;
                while ((read = await remote.ReadAsync(buf, ct)) > 0)
                {
                    await local.WriteAsync(buf.AsMemory(0, read), ct);
                    received += read;
                    var now = DateTime.UtcNow;
                    if ((now - lastTick).TotalMilliseconds >= 220)
                    {
                        lastTick = now;
                        int? pct = total > 0 ? (int)Math.Clamp((received * 100L) / total, 0, 100) : null;
                        var label = total > 0
                            ? $"Baixando {item.Name}: {BackupService.FormatBytes(received)} / {BackupService.FormatBytes(total)} ({pct}%)"
                            : $"Baixando {item.Name}: {BackupService.FormatBytes(received)}";
                        onProgress(label, pct);
                    }
                }
                await local.FlushAsync(ct);
            }

            if (received == 0 || (total > 0 && received != total))
                throw new InvalidOperationException("Download do driver incompleto. Tente novamente.");

            File.Move(partPath, finalPath, overwrite: true);
            onProgress($"Download concluído: {item.FileName}", 100);
        }
        catch
        {
            try { if (File.Exists(partPath)) File.Delete(partPath); } catch { }
            throw;
        }

        if (!autoInstall)
            return $"Driver salvo em Downloads\\DroidDeck-Drivers\\{item.FileName}";

        return InstallOrOpenDownloadedDriver(item.FileName);
    }

    public string ImportLocalDriverFile(string sourcePath)
    {
        if (!File.Exists(sourcePath)) throw new FileNotFoundException("Arquivo de driver não encontrado.", sourcePath);
        Directory.CreateDirectory(DriversDirectory);
        var dest = Path.Combine(DriversDirectory, Path.GetFileName(sourcePath));
        File.Copy(sourcePath, dest, overwrite: true);
        return dest;
    }

    public string InstallOrOpenDownloadedDriver(string fileName)
    {
        var safeName = Path.GetFileName((fileName ?? "").Trim());
        if (string.IsNullOrWhiteSpace(safeName)) throw new InvalidOperationException("Nome de arquivo inválido.");
        var full = Path.GetFullPath(Path.Combine(DriversDirectory, safeName));
        var rootPrefix = Path.GetFullPath(DriversDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
            throw new FileNotFoundException("Driver baixado não encontrado na pasta de drivers.", safeName);

        var ext = Path.GetExtension(full).ToLowerInvariant();
        if (ext is ".exe" or ".msi")
        {
            using var _ = Process.Start(new ProcessStartInfo(full) { UseShellExecute = true });
            return $"Instalador iniciado diretamente: {safeName}";
        }
        if (ext == ".zip")
        {
            var extractDir = Path.Combine(DriversDirectory, Path.GetFileNameWithoutExtension(safeName));
            Directory.CreateDirectory(extractDir);
            ZipFile.ExtractToDirectory(full, extractDir, overwriteFiles: true);
            var infFiles = Directory.GetFiles(extractDir, "*.inf", SearchOption.AllDirectories);
            if (infFiles.Length > 0)
            {
                // Install directly via Windows pnputil (UAC elevation) — zero browser redirect
                using var _ = Process.Start(new ProcessStartInfo("pnputil.exe", $"/add-driver \"{extractDir}\\*.inf\" /subdirs /install")
                {
                    UseShellExecute = true,
                    Verb = "runas"
                });
                return $"Instalação direta iniciada via pnputil para {infFiles.Length} driver(s) .inf de {safeName}. Confirme a janela do Windows se solicitado.";
            }
            using var _dir = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{extractDir}\"") { UseShellExecute = true });
            return $"Pacote extraído em '{Path.GetFileName(extractDir)}'.";
        }
        if (ext == ".inf")
        {
            using var _ = Process.Start(new ProcessStartInfo("pnputil.exe", $"/add-driver \"{full}\" /install")
            {
                UseShellExecute = true,
                Verb = "runas"
            });
            return $"Instalação direta do driver .inf iniciada via pnputil ({safeName}).";
        }

        using var _open = Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{full}\"") { UseShellExecute = true });
        return $"Arquivo selecionado: {safeName}";
    }

    public void DeleteDownloadedDriver(string fileName)
    {
        var safeName = Path.GetFileName((fileName ?? "").Trim());
        if (string.IsNullOrWhiteSpace(safeName)) return;
        var full = Path.GetFullPath(Path.Combine(DriversDirectory, safeName));
        var rootPrefix = Path.GetFullPath(DriversDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (full.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) && File.Exists(full))
            File.Delete(full);
    }

    private static string? FindWinGet()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var candidate = Path.Combine(local, "Microsoft", "WindowsApps", "winget.exe");
        if (File.Exists(candidate)) return candidate;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try { var p = Path.Combine(dir.Trim('"'), "winget.exe"); if (File.Exists(p)) return p; } catch { }
        }
        return null;
    }

    public void Dispose() => _http.Dispose();
}
