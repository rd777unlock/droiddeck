using System.Globalization;
using System.Text.RegularExpressions;

namespace DeviceHub;

internal sealed record IosDeviceSummary(
    string Udid,
    string Mode, // "Normal", "Recovery", "DFU"
    string ProductType,
    string MarketingModel,
    string ProductName,
    string IosVersion,
    string BuildVersion,
    string BatteryLevel,
    bool BatteryCharging,
    string StorageSummary,
    string DiskNominal,
    string SerialNumber,
    string ModelNumber,
    string RegionInfo,
    string ActivationState,
    string HardwareModel,
    string WifiAddress,
    string Ecid,
    bool Paired,
    bool DeveloperModeEnabled);

internal sealed record IosFileEntry(string Name, bool IsDirectory);

/// <summary>
/// Universal USB iPhone / iPad manager for Windows using Apple Mobile Device Service
/// and libimobiledevice / irecovery / idevicerestore / ideviceinstaller / afcclient.
/// Resilient against transient lockdownd busy states so the iPhone never flashes offline.
/// </summary>
internal sealed class IosService
{
    public string? IdeviceIdPath { get; }
    public string? IdeviceInfoPath { get; }
    public string? IdevicePairPath { get; }
    public string? IdeviceScreenshotPath { get; }
    public string? IdeviceBackupPath { get; }
    public string? IdeviceDiagnosticsPath { get; }
    public string? IdeviceEnterRecoveryPath { get; }
    public string? IdeviceRestorePath { get; }
    public string? IdeviceImageMounterPath { get; }
    public string? IdeviceInstallerPath { get; }
    public string? AfcClientPath { get; }
    public string? IrecoveryPath { get; }
    public string? IosGoCliPath { get; }
    public string? IpaToolPath => FindTool("ipatool.exe");

    public bool IsSupported => IdeviceIdPath is not null || IrecoveryPath is not null;
    public bool CanFlashIpsw => IdeviceRestorePath is not null;
    public bool CanManageApps => IdeviceInstallerPath is not null;
    public bool CanManageFiles => AfcClientPath is not null;

    private readonly Dictionary<string, IosDeviceSummary> _cache = new(StringComparer.OrdinalIgnoreCase);

    public IosService()
    {
        IdeviceIdPath = FindTool("idevice_id.exe");
        IdeviceInfoPath = FindTool("ideviceinfo.exe");
        IdevicePairPath = FindTool("idevicepair.exe");
        IdeviceScreenshotPath = FindTool("idevicescreenshot.exe");
        IdeviceBackupPath = FindTool("idevicebackup2.exe");
        IdeviceDiagnosticsPath = FindTool("idevicediagnostics.exe");
        IdeviceEnterRecoveryPath = FindTool("ideviceenterrecovery.exe");
        IdeviceRestorePath = FindTool("idevicerestore.exe");
        IdeviceImageMounterPath = FindTool("ideviceimagemounter.exe");
        IdeviceInstallerPath = FindTool("ideviceinstaller.exe");
        AfcClientPath = FindTool("afcclient.exe");
        IrecoveryPath = FindTool("irecovery.exe");
        IosGoCliPath = FindTool("ios.exe");
    }

    private static string? FindTool(string exeName)
    {
        var candidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, exeName),
            Path.Combine(AppContext.BaseDirectory, "ios", exeName),
            Path.Combine(AppContext.BaseDirectory, "libimobiledevice", exeName)
        };

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        candidates.Add(Path.Combine(local, "DroidDeck", "ios", exeName));
        candidates.Add(Path.Combine(profile, "scoop", "shims", exeName));

        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try { candidates.Add(Path.Combine(dir.Trim('"'), exeName)); } catch { }
        }
        return candidates.FirstOrDefault(File.Exists);
    }

    public async Task<(IReadOnlyList<IosDeviceSummary> Devices, bool PollSucceeded)> GetDevicesStableAsync(CancellationToken ct = default)
    {
        var results = new List<IosDeviceSummary>();
        var pollOk = false;

        // 1) Normal mode iOS devices via usbmuxd / idevice_id
        if (IdeviceIdPath is not null && IdeviceInfoPath is not null)
        {
            var (normal, ok) = await GetNormalDevicesAsync(ct);
            pollOk = ok;
            results.AddRange(normal);
        }

        // 2) ONLY probe irecovery (Recovery/DFU) when NO Normal iPhone is present
        //    (calling irecovery while a Normal iPhone is active can disturb USB handles!)
        if (results.Count == 0 && IrecoveryPath is not null)
        {
            var recOrDfu = await TryDetectRecoveryOrDfuAsync(ct);
            if (recOrDfu is not null)
                results.Add(recOrDfu);
            if (IdeviceIdPath is null || IdeviceInfoPath is null)
                pollOk = true;
        }

        return (results, pollOk);
    }

    public async Task<IReadOnlyList<IosDeviceSummary>> GetDevicesAsync(CancellationToken ct = default)
        => (await GetDevicesStableAsync(ct)).Devices;

    private async Task<(List<IosDeviceSummary> Devices, bool Succeeded)> GetNormalDevicesAsync(CancellationToken ct)
    {
        var results = new List<IosDeviceSummary>();
        try
        {
            var listRes = await ProcessRunner.RunAsync(IdeviceIdPath!, new[] { "-l" }, TimeSpan.FromSeconds(5), ct);
            if (!listRes.Success) return (results, false);

            var udids = listRes.Output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => s.Length >= 16)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            foreach (var udid in udids)
            {
                try
                {
                    var infoRes = await ProcessRunner.RunAsync(IdeviceInfoPath!, new[] { "-u", udid }, TimeSpan.FromSeconds(8), ct);
                    var paired = infoRes.Success
                        && infoRes.Output.Contains("ProductType", StringComparison.OrdinalIgnoreCase)
                        && !infoRes.Combined.Contains("LOCKDOWN_E_PAIRING_DIALOG_RESPONSE_PENDING", StringComparison.OrdinalIgnoreCase);

                    var map = ParseKeyValues(infoRes.Output);
                    if (!paired)
                    {
                        // If previously paired and this was just a transient lockdown busy error (not explicit pairing pending), keep cached summary
                        if (!infoRes.Combined.Contains("LOCKDOWN_E_PAIRING_DIALOG_RESPONSE_PENDING", StringComparison.OrdinalIgnoreCase)
                            && !infoRes.Combined.Contains("LOCKDOWN_E_PASSWORD_PROTECTED", StringComparison.OrdinalIgnoreCase)
                            && _cache.TryGetValue(udid, out var prevPaired)
                            && prevPaired.Paired)
                        {
                            results.Add(prevPaired);
                            continue;
                        }

                        var simpleRes = await ProcessRunner.RunAsync(IdeviceInfoPath!, new[] { "-u", udid, "-s" }, TimeSpan.FromSeconds(5), ct);
                        foreach (var kv in ParseKeyValues(simpleRes.Output))
                            map.TryAdd(kv.Key, kv.Value);
                    }

                    if (map.Count == 0 && _cache.TryGetValue(udid, out var cachedFallback))
                    {
                        results.Add(cachedFallback);
                        continue;
                    }

                    static string GetVal(Dictionary<string, string> m, string key, string fallback)
                        => m.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val) ? val : fallback;

                    var productType = GetVal(map, "ProductType", "iPhone");
                    var iosVer = GetVal(map, "ProductVersion", "");
                    var build = GetVal(map, "BuildVersion", "");
                    var name = GetVal(map, "DeviceName", ResolveAppleModelName(productType));
                    var serial = GetVal(map, "SerialNumber", udid);
                    var modelNum = GetVal(map, "ModelNumber", "");
                    var region = GetVal(map, "RegionInfo", "");
                    var activation = GetVal(map, "ActivationState", paired ? "Activated" : "Aguardando");
                    var hwModel = GetVal(map, "HardwareModel", "");
                    var wifi = GetVal(map, "WiFiAddress", "");
                    var ecid = GetVal(map, "UniqueChipID", "");

                    var battLevel = "";
                    var battCharging = false;
                    var storage = "—";
                    var diskNominal = "";

                    if (paired)
                    {
                        // Query battery and disk usage sequentially so we never open 2 concurrent lockdownd TLS sessions on Windows AMDS
                        var battRes = await ProcessRunner.RunAsync(IdeviceInfoPath!, new[] { "-u", udid, "-q", "com.apple.mobile.battery" }, TimeSpan.FromSeconds(5), ct);
                        var bm = ParseKeyValues(battRes.Output);
                        battLevel = bm.GetValueOrDefault("BatteryCurrentCapacity", "");
                        battCharging = bm.GetValueOrDefault("BatteryIsCharging", "").Equals("true", StringComparison.OrdinalIgnoreCase)
                            || bm.GetValueOrDefault("ExternalConnected", "").Equals("true", StringComparison.OrdinalIgnoreCase);

                        var diskRes = await ProcessRunner.RunAsync(IdeviceInfoPath!, new[] { "-u", udid, "-q", "com.apple.disk_usage" }, TimeSpan.FromSeconds(5), ct);
                        var dm = ParseKeyValues(diskRes.Output);
                        if (long.TryParse(dm.GetValueOrDefault("TotalDataCapacity", "0"), out var total) && total > 0
                            && long.TryParse(dm.GetValueOrDefault("TotalDataAvailable", "0"), out var avail))
                        {
                            storage = $"{BackupService.FormatBytes(avail)} livres de {BackupService.FormatBytes(total)}";
                        }
                        if (long.TryParse(dm.GetValueOrDefault("TotalDiskCapacity", "0"), out var nominal) && nominal > 0)
                        {
                            var gb = Math.Round(nominal / 1_000_000_000.0);
                            diskNominal = $"{gb:0} GB";
                        }

                        // Preserve cached battery/storage if one transient query came back empty
                        if (_cache.TryGetValue(udid, out var prevInfo))
                        {
                            if (string.IsNullOrWhiteSpace(battLevel) && !string.IsNullOrWhiteSpace(prevInfo.BatteryLevel))
                            {
                                battLevel = prevInfo.BatteryLevel;
                                battCharging = prevInfo.BatteryCharging;
                            }
                            if (storage == "—" && prevInfo.StorageSummary != "—")
                            {
                                storage = prevInfo.StorageSummary;
                                diskNominal = prevInfo.DiskNominal;
                            }
                        }
                    }

                    var summary = new IosDeviceSummary(
                        Udid: udid,
                        Mode: "Normal",
                        ProductType: productType,
                        MarketingModel: ResolveAppleModelName(productType),
                        ProductName: name,
                        IosVersion: iosVer,
                        BuildVersion: build,
                        BatteryLevel: battLevel,
                        BatteryCharging: battCharging,
                        StorageSummary: storage,
                        DiskNominal: diskNominal,
                        SerialNumber: serial,
                        ModelNumber: modelNum,
                        RegionInfo: region,
                        ActivationState: activation,
                        HardwareModel: hwModel,
                        WifiAddress: wifi,
                        Ecid: ecid,
                        Paired: paired,
                        DeveloperModeEnabled: false);

                    _cache[udid] = summary;
                    results.Add(summary);
                }
                catch
                {
                    if (_cache.TryGetValue(udid, out var cached))
                        results.Add(cached);
                }
            }
            return (results, true);
        }
        catch
        {
            return (results, false);
        }
    }

    private async Task<IosDeviceSummary?> TryDetectRecoveryOrDfuAsync(CancellationToken ct)
    {
        try
        {
            var res = await ProcessRunner.RunAsync(IrecoveryPath!, new[] { "-q" }, TimeSpan.FromSeconds(4), ct);
            if (!res.Success || string.IsNullOrWhiteSpace(res.Output)) return null;

            var map = ParseKeyValues(res.Output);
            var modeRaw = map.GetValueOrDefault("MODE", "");
            if (string.IsNullOrWhiteSpace(modeRaw)) return null;

            var mode = modeRaw.Contains("DFU", StringComparison.OrdinalIgnoreCase)
                ? "DFU"
                : (modeRaw.Contains("Recovery", StringComparison.OrdinalIgnoreCase) ? "Recovery" : modeRaw);

            var productType = map.GetValueOrDefault("PRODUCT", map.GetValueOrDefault("NAME", "iPhone"));
            var ecid = map.GetValueOrDefault("ECID", "");
            var cpid = map.GetValueOrDefault("CPID", "");
            var serial = map.GetValueOrDefault("SRNM", ecid.Length > 0 ? ecid : cpid);
            var marketing = productType.StartsWith("iPhone", StringComparison.OrdinalIgnoreCase) || productType.StartsWith("iPad", StringComparison.OrdinalIgnoreCase)
                ? ResolveAppleModelName(productType)
                : (string.IsNullOrWhiteSpace(map.GetValueOrDefault("NAME", "")) ? "Apple iPhone" : map["NAME"]);

            return new IosDeviceSummary(
                Udid: $"ios-{mode.ToLowerInvariant()}-{(string.IsNullOrWhiteSpace(ecid) ? "usb" : ecid)}",
                Mode: mode,
                ProductType: productType,
                MarketingModel: marketing,
                ProductName: $"{marketing} ({(mode == "Recovery" ? "Modo iTunes / Recovery" : "Modo DFU")})",
                IosVersion: mode == "Recovery" ? "Modo Recovery (iTunes)" : "Modo DFU",
                BuildVersion: cpid,
                BatteryLevel: "",
                BatteryCharging: false,
                StorageSummary: "Aguardando IPSW ou saída de modo",
                DiskNominal: "",
                SerialNumber: serial,
                ModelNumber: "",
                RegionInfo: "",
                ActivationState: mode,
                HardwareModel: cpid,
                WifiAddress: "",
                Ecid: ecid,
                Paired: false,
                DeveloperModeEnabled: false);
        }
        catch
        {
            return null;
        }
    }

    // === iOS FILES VIA AFC (DCIM, Downloads, Books, Music) ===
    private static string SanitizeAfcPath(string path)
    {
        var clean = string.IsNullOrWhiteSpace(path) ? "/" : path.Trim().Replace('\\', '/');
        if (clean.Contains('\0') || clean.Contains("..", StringComparison.Ordinal))
            throw new InvalidOperationException("Caminho AFC inválido.");
        if (!clean.StartsWith('/')) clean = "/" + clean;
        if (clean.StartsWith("/-", StringComparison.Ordinal))
            throw new InvalidOperationException("Caminho AFC inválido.");
        return clean;
    }

    public async Task<IReadOnlyList<IosFileEntry>> ListFilesAsync(string udid, string path, CancellationToken ct = default)
    {
        if (AfcClientPath is null) throw new FileNotFoundException("afcclient.exe não encontrado para navegar nos arquivos do iPhone.");
        var clean = SanitizeAfcPath(path);
        var res = await ProcessRunner.RunAsync(AfcClientPath, new[] { "-u", udid, "ls", "-l", clean }, TimeSpan.FromSeconds(15), ct);
        if (!res.Success)
        {
            // Fallback without -l
            var simple = await ProcessRunner.RunAsync(AfcClientPath, new[] { "-u", udid, "ls", clean }, TimeSpan.FromSeconds(15), ct);
            if (!simple.Success) throw new InvalidOperationException("Não consegui listar pasta no iPhone: " + simple.Combined);
            return simple.Output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .Where(s => s.Length > 0 && s is not "." and not ".." && !s.StartsWith("total ", StringComparison.OrdinalIgnoreCase))
                .Select(s => new IosFileEntry(s, !Path.HasExtension(s)))
                .OrderByDescending(e => e.IsDirectory).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        var items = new List<IosFileEntry>();
        foreach (var raw in res.Output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("total ", StringComparison.OrdinalIgnoreCase)) continue;
            // Supports both 8-col ("drwxr-xr-x 2 0 0 128 Jan 01 12:00 Name") and 7-col ISO ("drwxr-xr-x 2 0 0 128 2026-01-01 12:00 Name")
            var m = Regex.Match(line, @"^([d\-l])[rwx\-]{9}\s+\S+\s+\S+\s+\S+\s+\S+\s+(?:\d{4}-\d{2}-\d{2}\s+\d{2}:\d{2}(?::\d{2})?|\S+\s+\S+\s+\S+)\s+(.+)$");
            if (m.Success)
            {
                var name = m.Groups[2].Value.Trim();
                if (name is "." or "..") continue;
                items.Add(new IosFileEntry(name, m.Groups[1].Value == "d"));
            }
            else if (line is not "." and not "..")
            {
                var isDir = line.StartsWith("d ", StringComparison.OrdinalIgnoreCase) || !Path.HasExtension(line);
                var name = line.StartsWith("d ", StringComparison.OrdinalIgnoreCase) ? line[2..].Trim() : line;
                items.Add(new IosFileEntry(name, isDir));
            }
        }
        return items.OrderByDescending(e => e.IsDirectory).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public async Task PullFileAsync(string udid, string remotePath, string localPath, CancellationToken ct = default)
    {
        if (AfcClientPath is null) throw new FileNotFoundException("afcclient.exe não encontrado.");
        var safeRemote = SanitizeAfcPath(remotePath);
        var dir = Path.GetDirectoryName(localPath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        var res = await ProcessRunner.RunAsync(AfcClientPath, new[] { "-u", udid, "get", safeRemote, localPath }, TimeSpan.FromMinutes(3), ct);
        if (!res.Success) throw new InvalidOperationException("Falha ao baixar do iPhone: " + res.Combined);
    }

    public async Task PushFileAsync(string udid, string localPath, string remotePath, CancellationToken ct = default)
    {
        if (AfcClientPath is null) throw new FileNotFoundException("afcclient.exe não encontrado.");
        if (!File.Exists(localPath)) throw new FileNotFoundException("Arquivo local não encontrado.", localPath);
        var safeRemote = SanitizeAfcPath(remotePath);
        var res = await ProcessRunner.RunAsync(AfcClientPath, new[] { "-u", udid, "put", localPath, safeRemote }, TimeSpan.FromMinutes(3), ct);
        if (!res.Success) throw new InvalidOperationException("Falha ao enviar para o iPhone: " + res.Combined);
    }

    // === iOS APPS VIA IDEVICEINSTALLER ===
    public async Task<IReadOnlyList<AppPackageInfo>> ListAppsAsync(string udid, bool includeSystem, CancellationToken ct = default)
    {
        if (IdeviceInstallerPath is null) throw new FileNotFoundException("ideviceinstaller.exe não encontrado.");
        var args = includeSystem
            ? new[] { "-u", udid, "-l", "-o", "list_all" }
            : new[] { "-u", udid, "-l" };
        var res = await ProcessRunner.RunAsync(IdeviceInstallerPath, args, TimeSpan.FromSeconds(25), ct);
        if (!res.Success) throw new InvalidOperationException("Não consegui listar apps do iPhone: " + res.Combined);

        var list = new List<AppPackageInfo>();
        foreach (var raw in res.Output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries).Skip(1))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            // Format: com.google.ios.youtube, "21.49.5", "YouTube"
            var parts = line.Split(',', 3);
            var bundleId = parts[0].Trim();
            var version = parts.Length > 1 ? parts[1].Trim().Trim('"') : "";
            var display = parts.Length > 2 ? parts[2].Trim().Trim('"') : bundleId;
            var label = string.IsNullOrWhiteSpace(display) || display == bundleId
                ? bundleId
                : $"{display} ({bundleId}){(string.IsNullOrWhiteSpace(version) ? "" : " · v" + version)}";
            var isSystem = bundleId.StartsWith("com.apple.", StringComparison.OrdinalIgnoreCase);
            list.Add(new AppPackageInfo(label, isSystem, true));
        }
        return list.OrderBy(a => a.PackageName, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public async Task InstallIpaAsync(string udid, string ipaPath, CancellationToken ct = default)
    {
        if (IdeviceInstallerPath is null) throw new FileNotFoundException("ideviceinstaller.exe não encontrado.");
        if (!File.Exists(ipaPath)) throw new FileNotFoundException("Arquivo .ipa não encontrado.", ipaPath);
        var res = await ProcessRunner.RunAsync(IdeviceInstallerPath, new[] { "-u", udid, "-i", ipaPath }, TimeSpan.FromMinutes(5), ct);
        if (!res.Success) throw new InvalidOperationException("Falha ao instalar .ipa no iPhone: " + res.Combined);
    }

    public async Task UninstallAppAsync(string udid, string bundleOrLabel, CancellationToken ct = default)
    {
        if (IdeviceInstallerPath is null) throw new FileNotFoundException("ideviceinstaller.exe não encontrado.");
        var bundleId = ExtractBundleId(bundleOrLabel);
        var res = await ProcessRunner.RunAsync(IdeviceInstallerPath, new[] { "-u", udid, "-U", bundleId }, TimeSpan.FromMinutes(2), ct);
        if (!res.Success) throw new InvalidOperationException("Falha ao desinstalar app do iPhone: " + res.Combined);
    }

    private static string ExtractBundleId(string label)
    {
        var safe = (label ?? "").Trim();
        var matches = Regex.Matches(safe, @"\(([a-zA-Z0-9._-]+)\)");
        var candidate = matches.Count > 0 ? matches[^1].Groups[1].Value : safe.Split(' ')[0].Trim();
        if (!Regex.IsMatch(candidate, @"^[A-Za-z0-9][A-Za-z0-9._-]*$"))
            throw new InvalidOperationException("Bundle ID inválido para desinstalação.");
        return candidate;
    }

    // === PAIRING, DEV MODE, RECOVERY, IPSW, BACKUP, SCREENSHOT, REBOOT ===
    public async Task<string> PairAsync(string udid, CancellationToken ct = default)
    {
        if (IdevicePairPath is null) throw new FileNotFoundException("idevicepair.exe não encontrado no sistema.");
        var res = await ProcessRunner.RunAsync(IdevicePairPath, new[] { "-u", udid, "pair" }, TimeSpan.FromSeconds(25), ct);
        if (!res.Success)
            throw new InvalidOperationException("Desbloqueie o iPhone, toque em 'Confiar neste computador', digite sua senha e tente novamente.");
        return "iPhone autorizado e pareado com sucesso.";
    }

    public async Task<string> EnableDeveloperModeAsync(string udid, string? developerImageDmgPath, CancellationToken ct = default)
    {
        if (IosGoCliPath is not null)
        {
            var res = await ProcessRunner.RunAsync(IosGoCliPath, new[] { "devmode", "enable", "--udid", udid }, TimeSpan.FromSeconds(25), ct);
            if (res.Success)
                return "Modo de Desenvolvedor oficial solicitado. Confirme na tela do iPhone (Ajustes → Privacidade e Segurança → Modo de Desenvolvedor).";
        }

        if (!string.IsNullOrWhiteSpace(developerImageDmgPath) && IdeviceImageMounterPath is not null)
        {
            var sig = developerImageDmgPath + ".signature";
            var args = File.Exists(sig)
                ? new[] { "-u", udid, developerImageDmgPath, sig }
                : new[] { "-u", udid, developerImageDmgPath };
            var res = await ProcessRunner.RunAsync(IdeviceImageMounterPath, args, TimeSpan.FromSeconds(45), ct);
            if (!res.Success) throw new InvalidOperationException("Falha ao montar Developer Disk Image: " + res.Combined);
            return "Developer Disk Image montada com sucesso no iPhone.";
        }

        return "No iPhone desbloqueado, abra Ajustes → Privacidade e Segurança → Modo de Desenvolvedor e ative a chave oficial.";
    }

    public async Task EnterRecoveryAsync(string udid, CancellationToken ct = default)
    {
        if (IdeviceEnterRecoveryPath is null) throw new FileNotFoundException("ideviceenterrecovery.exe não encontrado.");
        var res = await ProcessRunner.RunAsync(IdeviceEnterRecoveryPath, new[] { udid }, TimeSpan.FromSeconds(20), ct);
        if (!res.Success) throw new InvalidOperationException("Falha ao entrar em Modo Recovery: " + res.Combined);
    }

    public async Task ExitRecoveryAsync(CancellationToken ct = default)
    {
        if (IrecoveryPath is null) throw new FileNotFoundException("irecovery.exe não encontrado.");
        var res = await ProcessRunner.RunAsync(IrecoveryPath, new[] { "-n" }, TimeSpan.FromSeconds(15), ct);
        if (!res.Success) throw new InvalidOperationException("Falha ao sair do Modo Recovery: " + res.Combined);
    }

    public async Task FlashIpswAsync(string? udid, string ipswPath, bool eraseData, Action<string> onProgress, CancellationToken ct = default)
    {
        if (IdeviceRestorePath is null)
            throw new FileNotFoundException("idevicerestore.exe não encontrado para atualização via IPSW.");
        if (!File.Exists(ipswPath))
            throw new FileNotFoundException("Arquivo IPSW não encontrado: " + ipswPath);

        var args = new List<string>();
        if (!string.IsNullOrWhiteSpace(udid) && !udid.StartsWith("ios-", StringComparison.OrdinalIgnoreCase))
        {
            args.Add("-u");
            args.Add(udid);
        }
        if (eraseData) args.Add("-e");
        args.Add(ipswPath);

        onProgress(eraseData
            ? $"Iniciando restauração limpa via IPSW ({Path.GetFileName(ipswPath)})…"
            : $"Iniciando atualização mantendo dados via IPSW ({Path.GetFileName(ipswPath)})…");

        var res = await ProcessRunner.RunAsync(IdeviceRestorePath, args, TimeSpan.FromMinutes(30), ct, line =>
        {
            if (!string.IsNullOrWhiteSpace(line)) onProgress(line.Trim());
        });
        if (!res.Success)
            throw new InvalidOperationException("Atualização/restauração IPSW falhou: " + (res.Combined.Length > 300 ? res.Combined[^300..] : res.Combined));
    }

    public async Task RunBackupAsync(string udid, string destinationDir, Action<string> onProgress, CancellationToken ct = default)
    {
        if (IdeviceBackupPath is null) throw new FileNotFoundException("idevicebackup2.exe não encontrado.");
        Directory.CreateDirectory(destinationDir);
        var res = await ProcessRunner.RunAsync(IdeviceBackupPath, new[] { "-u", udid, "backup", destinationDir }, TimeSpan.FromMinutes(30), ct, line =>
        {
            if (!string.IsNullOrWhiteSpace(line)) onProgress(line.Trim());
        });
        if (!res.Success) throw new InvalidOperationException("Backup iOS falhou: " + res.Combined);
    }

    public async Task<string> CaptureScreenshotAsync(string udid, string outPath, CancellationToken ct = default)
    {
        if (IdeviceScreenshotPath is null) throw new FileNotFoundException("idevicescreenshot.exe não encontrado.");
        var res = await ProcessRunner.RunAsync(IdeviceScreenshotPath, new[] { "-u", udid, outPath }, TimeSpan.FromSeconds(20), ct);
        if (!res.Success || !File.Exists(outPath))
            throw new InvalidOperationException("Captura de tela no iOS exige Modo de Desenvolvedor/Developer Disk Image montada.");
        return outPath;
    }

    public async Task RebootAsync(string udid, CancellationToken ct = default)
    {
        if (IdeviceDiagnosticsPath is null) throw new FileNotFoundException("idevicediagnostics.exe não encontrado.");
        var res = await ProcessRunner.RunAsync(IdeviceDiagnosticsPath, new[] { "-u", udid, "restart" }, TimeSpan.FromSeconds(15), ct);
        if (!res.Success) throw new InvalidOperationException(res.Combined);
    }

    private static Dictionary<string, string> ParseKeyValues(string text)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in (text ?? "").Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = line.IndexOf(':');
            if (idx <= 0) continue;
            var k = line[..idx].Trim();
            var v = line[(idx + 1)..].Trim();
            if (k.Length > 0) dict[k] = v;
        }
        return dict;
    }

    public static string ResolveAppleModelName(string productType) => (productType ?? "").Trim() switch
    {
        "iPhone18,1" => "iPhone 17 Pro",
        "iPhone18,2" => "iPhone 17 Pro Max",
        "iPhone18,3" => "iPhone 17",
        "iPhone18,4" => "iPhone 17 Air",
        "iPhone17,1" => "iPhone 16 Pro",
        "iPhone17,2" => "iPhone 16 Pro Max",
        "iPhone17,3" => "iPhone 16",
        "iPhone17,4" => "iPhone 16 Plus",
        "iPhone17,5" => "iPhone 16e",
        "iPhone16,1" => "iPhone 15 Pro",
        "iPhone16,2" => "iPhone 15 Pro Max",
        "iPhone15,4" => "iPhone 15",
        "iPhone15,5" => "iPhone 15 Plus",
        "iPhone15,2" => "iPhone 14 Pro",
        "iPhone15,3" => "iPhone 14 Pro Max",
        "iPhone14,7" => "iPhone 14",
        "iPhone14,8" => "iPhone 14 Plus",
        "iPhone14,2" => "iPhone 13 Pro",
        "iPhone14,3" => "iPhone 13 Pro Max",
        "iPhone14,4" => "iPhone 13 mini",
        "iPhone14,5" => "iPhone 13",
        "iPhone13,1" => "iPhone 12 mini",
        "iPhone13,2" => "iPhone 12",
        "iPhone13,3" => "iPhone 12 Pro",
        "iPhone13,4" => "iPhone 12 Pro Max",
        "iPhone12,1" => "iPhone 11",
        "iPhone12,3" => "iPhone 11 Pro",
        "iPhone12,5" => "iPhone 11 Pro Max",
        "iPhone11,2" => "iPhone XS",
        "iPhone11,4" or "iPhone11,6" => "iPhone XS Max",
        "iPhone11,8" => "iPhone XR",
        "iPhone10,3" or "iPhone10,6" => "iPhone X",
        "iPhone10,1" or "iPhone10,4" => "iPhone 8",
        "iPhone10,2" or "iPhone10,5" => "iPhone 8 Plus",
        "iPhone14,6" => "iPhone SE (3ª geração)",
        "iPhone12,8" => "iPhone SE (2ª geração)",
        var other when other.StartsWith("iPad", StringComparison.OrdinalIgnoreCase) => $"Apple {other}",
        var other when other.StartsWith("iPhone", StringComparison.OrdinalIgnoreCase) => $"Apple {other}",
        _ => "Apple iPhone"
    };
}
