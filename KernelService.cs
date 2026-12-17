using System.Text.RegularExpressions;

namespace DeviceHub;

internal sealed record KernelStatusInfo(
    string Mode, // "none", "adb", "fastboot", "recovery"
    string Serial,
    string Manufacturer,
    string Model,
    string KernelRelease,
    string KernelVersion,
    string Arch,
    string GkiTag,
    string SlotSuffix,
    bool IsAbDevice,
    string VerifiedBootState,
    string BootloaderUnlocked, // "yes", "no", "unknown"
    string RecommendedRootPartition, // "init_boot" or "boot"
    string RootStatus, // "Não detectado", "Magisk", "KernelSU", "su detectado"
    string BrandUnlockPolicy,
    bool FastbootAvailable,
    string FastbootPath);

/// <summary>
/// Official Android Kernel, Bootloader (Fastboot OEM/Flashing Unlock) and image-patch Root
/// (Magisk / KernelSU) workbench. Strictly uses documented Android ADB & Fastboot workflows
/// authorized physically by the device owner (no exploits or security bypasses).
/// </summary>
internal sealed class KernelService
{
    public string? FastbootPath { get; }
    public bool IsFastbootAvailable => FastbootPath is not null;

    public KernelService()
    {
        FastbootPath = FindFastboot();
    }

    public static string? FindFastboot()
    {
        var candidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "fastboot.exe"),
            Path.Combine(AppContext.BaseDirectory, "scrcpy", "fastboot.exe"),
            Path.Combine(AppContext.BaseDirectory, "platform-tools", "fastboot.exe")
        };

        foreach (var variable in new[] { "ANDROID_SDK_ROOT", "ANDROID_HOME" })
        {
            var root = Environment.GetEnvironmentVariable(variable);
            if (!string.IsNullOrWhiteSpace(root))
                candidates.Add(Path.Combine(root, "platform-tools", "fastboot.exe"));
        }

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        candidates.Add(Path.Combine(local, "Android", "Sdk", "platform-tools", "fastboot.exe"));

        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try { candidates.Add(Path.Combine(dir.Trim('"'), "fastboot.exe")); } catch { }
        }
        return candidates.FirstOrDefault(File.Exists);
    }

    public Task<CommandResult> RunFastbootAsync(IEnumerable<string> args, TimeSpan? timeout = null, CancellationToken ct = default, Action<string>? onOutput = null)
    {
        if (FastbootPath is null)
            throw new FileNotFoundException("fastboot.exe não encontrado. Instale o Android Platform Tools.");
        return ProcessRunner.RunAsync(FastbootPath, args, timeout ?? TimeSpan.FromMinutes(3), ct, onOutput);
    }

    public async Task<string?> GetFastbootSerialAsync(CancellationToken ct = default)
    {
        if (FastbootPath is null) return null;
        try
        {
            var res = await RunFastbootAsync(new[] { "devices" }, TimeSpan.FromSeconds(5), ct);
            if (!res.Success) return null;
            foreach (var raw in res.Output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = raw.Split(new[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && parts[1].Contains("fastboot", StringComparison.OrdinalIgnoreCase))
                    return parts[0].Trim();
            }
            return null;
        }
        catch { return null; }
    }

    public async Task<KernelStatusInfo> ProbeAsync(AdbService? adb, string? adbSerial, CancellationToken ct = default)
    {
        // 1) Always check Fastboot mode first (runs on-demand when entering Kernels tab or refreshing)
        var fbSerial = await GetFastbootSerialAsync(ct);
        if (!string.IsNullOrWhiteSpace(fbSerial))
        {
            var product = await GetFastbootVarAsync(fbSerial, "product", ct);
            var unlockedRaw = await GetFastbootVarAsync(fbSerial, "unlocked", ct);
            var slotRaw = await GetFastbootVarAsync(fbSerial, "current-slot", ct);
            var normSlot = slotRaw.Trim().TrimStart('_').ToLowerInvariant();
            var hasSlot = normSlot is "a" or "b";
            var unlocked = unlockedRaw.Equals("yes", StringComparison.OrdinalIgnoreCase) ? "yes"
                : (unlockedRaw.Equals("no", StringComparison.OrdinalIgnoreCase) ? "no" : "unknown");
            var vbsLabel = unlocked switch
            {
                "yes" => "orange (desbloqueado)",
                "no" => "green/locked",
                _ => "desconhecido"
            };

            return new KernelStatusInfo(
                Mode: "fastboot",
                Serial: fbSerial,
                Manufacturer: "Bootloader / Fastboot",
                Model: string.IsNullOrWhiteSpace(product) ? fbSerial : product,
                KernelRelease: "Modo Fastboot (pronto para flash/boot)",
                KernelVersion: "",
                Arch: "—",
                GkiTag: "—",
                SlotSuffix: hasSlot ? $"_{normSlot}" : "A-only",
                IsAbDevice: hasSlot,
                VerifiedBootState: vbsLabel,
                BootloaderUnlocked: unlocked,
                RecommendedRootPartition: "init_boot ou boot",
                RootStatus: "Modo Bootloader",
                BrandUnlockPolicy: BuildBrandPolicy(product),
                FastbootAvailable: IsFastbootAvailable,
                FastbootPath: FastbootPath ?? "");
        }

        // 2) Check ADB booted/recovery mode
        if (adb is not null && !string.IsNullOrWhiteSpace(adbSerial))
        {
            var probe = await adb.ShellAsync(adbSerial,
                "printf '%s\\n%s\\n%s\\n%s\\n%s\\n%s\\n%s\\n%s\\n%s\\n%s\\n%s\\n' " +
                "\"$(getprop ro.product.manufacturer)\" " +
                "\"$(getprop ro.product.model)\" " +
                "\"$(uname -r)\" " +
                "\"$(uname -m)\" " +
                "\"$(getprop ro.boot.slot_suffix)\" " +
                "\"$(getprop ro.boot.verifiedbootstate)\" " +
                "\"$(getprop ro.boot.flash.locked)\" " +
                "\"$(getprop ro.build.version.sdk)\" " +
                "\"$(getprop ro.boot.dynamic_partitions)\" " +
                "\"$(getprop ro.product.first_api_level)\" " +
                "\"$(ls /dev/block/by-name/init_boot* 2>/dev/null | head -n 1)\"",
                TimeSpan.FromSeconds(10), ct);

            if (!probe.Success)
            {
                return new KernelStatusInfo(
                    Mode: "none",
                    Serial: adbSerial,
                    Manufacturer: "",
                    Model: "",
                    KernelRelease: "—",
                    KernelVersion: "",
                    Arch: "—",
                    GkiTag: "—",
                    SlotSuffix: "—",
                    IsAbDevice: false,
                    VerifiedBootState: "—",
                    BootloaderUnlocked: "unknown",
                    RecommendedRootPartition: "boot / init_boot",
                    RootStatus: "Dispositivo sem resposta ADB",
                    BrandUnlockPolicy: "Verifique se a depuração USB está autorizada ou se o aparelho está em modo Fastboot/Recovery.",
                    FastbootAvailable: IsFastbootAvailable,
                    FastbootPath: FastbootPath ?? "");
            }

            var lines = probe.Output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            string Line(int i) => i < lines.Length ? lines[i].Trim() : "";

            var mfg = Line(0);
            var model = Line(1);
            var krel = Line(2);
            var arch = Line(3);
            var slot = Line(4);
            var vbs = Line(5);
            var flashLocked = Line(6);
            int.TryParse(Line(7), out var sdkInt);
            int.TryParse(Line(9), out var firstApi);
            var hasInitBootBlock = !string.IsNullOrWhiteSpace(Line(10));

            var gkiMatch = Regex.Match(krel, @"android\d+-[\d.]+", RegexOptions.IgnoreCase);
            var gki = gkiMatch.Success ? gkiMatch.Value : (krel.Length > 0 ? "Kernel legado / custom" : "—");
            var unlocked = flashLocked == "0" || vbs.Equals("orange", StringComparison.OrdinalIgnoreCase)
                ? "yes"
                : (flashLocked == "1" || vbs.Equals("green", StringComparison.OrdinalIgnoreCase) ? "no" : "unknown");

            var rootCheck = await adb.ShellAsync(adbSerial,
                "if [ -d /data/adb/ksu ] || command -v ksud >/dev/null 2>&1; then echo KernelSU; " +
                "elif command -v magisk >/dev/null 2>&1; then echo \"MAGISK:$(magisk -v 2>/dev/null || echo ativo)\"; " +
                "elif command -v su >/dev/null 2>&1; then echo su; " +
                "else echo none; fi",
                TimeSpan.FromSeconds(6), ct);
            var rootRaw = rootCheck.Success ? rootCheck.Output.Trim() : "";
            var rootStatus = rootRaw switch
            {
                "" or "none" => "Não detectado (sistema padrão)",
                "KernelSU" => "KernelSU ativo",
                "su" => "Binário su detectado",
                var m when m.StartsWith("MAGISK:", StringComparison.Ordinal) => $"Magisk ({m["MAGISK:".Length..].Trim()})",
                _ => "Não detectado (sistema padrão)"
            };

            // Devices launched on Android 13+ (first_api_level >= 33) or exposing init_boot partition use init_boot; older upgraded devices keep boot
            var recPart = (hasInitBootBlock || firstApi >= 33 || (firstApi == 0 && sdkInt >= 33 && gkiMatch.Success))
                ? "init_boot"
                : "boot";

            return new KernelStatusInfo(
                Mode: "adb",
                Serial: adbSerial,
                Manufacturer: mfg,
                Model: model,
                KernelRelease: string.IsNullOrWhiteSpace(krel) ? "—" : krel,
                KernelVersion: "",
                Arch: string.IsNullOrWhiteSpace(arch) ? "—" : arch,
                GkiTag: gki,
                SlotSuffix: string.IsNullOrWhiteSpace(slot) ? "A-only" : slot,
                IsAbDevice: !string.IsNullOrWhiteSpace(slot),
                VerifiedBootState: string.IsNullOrWhiteSpace(vbs) ? "desconhecido" : vbs,
                BootloaderUnlocked: unlocked,
                RecommendedRootPartition: recPart,
                RootStatus: rootStatus,
                BrandUnlockPolicy: BuildBrandPolicy(mfg + " " + model),
                FastbootAvailable: IsFastbootAvailable,
                FastbootPath: FastbootPath ?? "");
        }

        return new KernelStatusInfo(
            Mode: "none",
            Serial: "",
            Manufacturer: "",
            Model: "",
            KernelRelease: "—",
            KernelVersion: "",
            Arch: "—",
            GkiTag: "—",
            SlotSuffix: "—",
            IsAbDevice: false,
            VerifiedBootState: "—",
            BootloaderUnlocked: "unknown",
            RecommendedRootPartition: "boot / init_boot",
            RootStatus: "Aguardando aparelho",
            BrandUnlockPolicy: "Conecte um Android em modo ADB ou Fastboot/Bootloader para detectar a política oficial da fabricante.",
            FastbootAvailable: IsFastbootAvailable,
            FastbootPath: FastbootPath ?? "");
    }

    private async Task<string> GetFastbootVarAsync(string serial, string name, CancellationToken ct)
    {
        try
        {
            var res = await RunFastbootAsync(new[] { "-s", serial, "getvar", name }, TimeSpan.FromSeconds(5), ct);
            var combined = res.Combined;
            var m = Regex.Match(combined, $@"^{Regex.Escape(name)}\s*:\s*(.+)$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.Trim() : "";
        }
        catch { return ""; }
    }

    private static string BuildBrandPolicy(string hint)
    {
        var h = (hint ?? "").ToLowerInvariant();
        if (h.Contains("samsung") || h.Contains("sm-"))
            return "Samsung: usa Download Mode (Odin/Heimdall) em vez de Fastboot. Ative 'Desbloqueio de OEM' nas Opções do Desenvolvedor e confirme no Download Mode oficial.";
        if (h.Contains("motorola") || h.Contains("moto"))
            return "Motorola: suporta Fastboot oficial. Use 'Obter Unlock Data' abaixo, gere a chave oficial no portal Motorola e execute 'Desbloquear com chave'.";
        if (h.Contains("xiaomi") || h.Contains("redmi") || h.Contains("poco"))
            return "Xiaomi / HyperOS: exige vínculo da Conta Mi nas Opções do Desenvolvedor (Status Mi Unlock) e autorização oficial via Mi Unlock antes do fastboot flash.";
        if (h.Contains("pixel") || h.Contains("google") || h.Contains("oneplus") || h.Contains("nothing") || h.Contains("sdk_gphone"))
            return "Google Pixel / OnePlus / Nothing: suporta desbloqueio direto oficial via 'fastboot flashing unlock' após ativar 'Desbloqueio de OEM' e confirmar na tela do aparelho.";
        return "Fluxo oficial Android: ative 'Desbloqueio de OEM' nas Opções do Desenvolvedor, reinicie para Fastboot e execute o comando oficial da fabricante com confirmação na tela.";
    }

    public async Task<string> GetMotorolaUnlockDataAsync(string fbSerial, CancellationToken ct = default)
    {
        var res = await RunFastbootAsync(new[] { "-s", fbSerial, "oem", "get_unlock_data" }, TimeSpan.FromSeconds(15), ct);
        if (!res.Success && string.IsNullOrWhiteSpace(res.Combined))
            throw new InvalidOperationException("Não foi possível obter os dados de desbloqueio OEM.");
        return res.Combined;
    }

    public async Task<string> UnlockBootloaderOfficialAsync(string fbSerial, string? oemKey, Action<string> onOutput, CancellationToken ct = default)
    {
        string[] args;
        var trimmedKey = (oemKey ?? "").Trim();
        if (trimmedKey.Length > 0)
        {
            if (!Regex.IsMatch(trimmedKey, @"^[A-Za-z0-9]+$"))
                throw new InvalidOperationException("Chave OEM inválida: informe apenas caracteres alfanuméricos da chave oficial da fabricante.");
            args = new[] { "-s", fbSerial, "oem", "unlock", trimmedKey };
        }
        else
            args = new[] { "-s", fbSerial, "flashing", "unlock" };

        onOutput("Executando comando oficial: fastboot " + string.Join(" ", args.Skip(2)));
        var res = await RunFastbootAsync(args, TimeSpan.FromMinutes(2), ct, onOutput);
        if (!res.Success && trimmedKey.Length == 0)
        {
            onOutput("Tentando fallback padrão fastboot oem unlock…");
            res = await RunFastbootAsync(new[] { "-s", fbSerial, "oem", "unlock" }, TimeSpan.FromMinutes(2), ct, onOutput);
        }
        if (!res.Success)
            throw new InvalidOperationException("Bootloader recusou o desbloqueio oficial (verifique se 'Desbloqueio de OEM' está ativo): " + res.Combined);
        return "Comando oficial enviado. Confirme fisicamente na tela do aparelho usando os botões de volume e ligar.";
    }

    public async Task<string> LockBootloaderOfficialAsync(string fbSerial, Action<string> onOutput, CancellationToken ct = default)
    {
        onOutput("Executando fastboot flashing lock…");
        var res = await RunFastbootAsync(new[] { "-s", fbSerial, "flashing", "lock" }, TimeSpan.FromMinutes(2), ct, onOutput);
        if (!res.Success)
            throw new InvalidOperationException("Falha ao bloquear bootloader: " + res.Combined);
        return "Comando de bloqueio enviado. Confirme na tela do aparelho.";
    }

    public async Task BootKernelImageTemporaryAsync(string fbSerial, string imagePath, Action<string> onOutput, CancellationToken ct = default)
    {
        if (!File.Exists(imagePath)) throw new FileNotFoundException("Arquivo de imagem não encontrado.", imagePath);
        onOutput($"Testando temporariamente sem gravar: fastboot boot {Path.GetFileName(imagePath)}");
        var res = await RunFastbootAsync(new[] { "-s", fbSerial, "boot", imagePath }, TimeSpan.FromMinutes(2), ct, onOutput);
        if (!res.Success) throw new InvalidOperationException("Falha no boot temporário: " + res.Combined);
    }

    public async Task FlashPartitionAsync(string fbSerial, string partition, string imagePath, bool allSlots, bool disableVerityVbmeta, Action<string> onOutput, CancellationToken ct = default)
    {
        var partNorm = (partition ?? "").Trim().ToLowerInvariant();
        var allowed = new HashSet<string>(StringComparer.Ordinal) { "boot", "init_boot", "vendor_boot", "dtbo", "vbmeta" };
        if (!allowed.Contains(partNorm))
            throw new InvalidOperationException($"Partição '{partition}' não permitida no modo seguro. Permitidas: boot, init_boot, vendor_boot, dtbo, vbmeta.");
        if (!File.Exists(imagePath))
            throw new FileNotFoundException("Arquivo de imagem não encontrado.", imagePath);
        if (!imagePath.EndsWith(".img", StringComparison.OrdinalIgnoreCase) || new FileInfo(imagePath).Length == 0)
            throw new InvalidOperationException("Selecione um arquivo .img válido e não vazio para gravar via Fastboot.");

        var args = new List<string> { "-s", fbSerial };
        if (allSlots) args.Add("--slot=all");
        if (partNorm == "vbmeta" && disableVerityVbmeta)
        {
            args.Add("--disable-verity");
            args.Add("--disable-verification");
        }
        args.Add("flash");
        args.Add(partNorm);
        args.Add(imagePath);

        onOutput("Executando: fastboot " + string.Join(" ", args.Skip(2)));
        var res = await RunFastbootAsync(args, TimeSpan.FromMinutes(5), ct, onOutput);
        if (!res.Success) throw new InvalidOperationException($"Falha ao gravar {partNorm}: " + res.Combined);
    }

    public async Task SetActiveSlotAsync(string fbSerial, string slot, Action<string> onOutput, CancellationToken ct = default)
    {
        var slotNorm = (slot ?? "").Trim().ToLowerInvariant();
        if (slotNorm is not ("a" or "b")) throw new InvalidOperationException("Slot inválido (use 'a' ou 'b').");
        var res = await RunFastbootAsync(new[] { "-s", fbSerial, $"--set-active={slotNorm}" }, TimeSpan.FromSeconds(30), ct, onOutput);
        if (!res.Success) throw new InvalidOperationException("Falha ao alternar slot A/B: " + res.Combined);
    }

    public async Task RebootFromFastbootAsync(string fbSerial, CancellationToken ct = default)
    {
        var res = await RunFastbootAsync(new[] { "-s", fbSerial, "reboot" }, TimeSpan.FromSeconds(20), ct);
        if (!res.Success) throw new InvalidOperationException("Falha ao reiniciar do Fastboot: " + res.Combined);
    }

    public async Task SideloadZipAsync(AdbService adb, string serial, string zipPath, Action<string> onOutput, CancellationToken ct = default)
    {
        if (!File.Exists(zipPath)) throw new FileNotFoundException("Arquivo .zip não encontrado.", zipPath);
        onOutput($"Enviando via ADB Sideload: {Path.GetFileName(zipPath)}…");
        var res = await adb.RunForDeviceAsync(serial, new[] { "sideload", zipPath }, TimeSpan.FromMinutes(8), ct, onOutput);
        if (!res.Success)
            throw new InvalidOperationException("ADB Sideload falhou (coloque o Recovery em 'Apply update from ADB' / 'ADB Sideload' antes): " + res.Combined);
    }

    public async Task<string?> PullLatestPatchedRootImageAsync(AdbService adb, string serial, string localFolder, CancellationToken ct = default)
    {
        Directory.CreateDirectory(localFolder);
        var ls = await adb.ShellAsync(serial, "ls -t /sdcard/Download/*patched*.img 2>/dev/null | head -n 1", TimeSpan.FromSeconds(10), ct);
        var remote = ls.Output.Trim();
        if (string.IsNullOrWhiteSpace(remote) || !remote.StartsWith("/sdcard/", StringComparison.Ordinal))
            return null;

        var fileName = Path.GetFileName(remote);
        if (string.IsNullOrWhiteSpace(fileName) || fileName.Contains("..", StringComparison.Ordinal) || !fileName.EndsWith(".img", StringComparison.OrdinalIgnoreCase))
            return null;

        var localPath = Path.Combine(localFolder, fileName);
        var pull = await adb.RunForDeviceAsync(serial, new[] { "pull", remote, localPath }, TimeSpan.FromMinutes(2), ct);
        if (!pull.Success || !File.Exists(localPath))
            throw new InvalidOperationException("Falha ao puxar imagem patcheada: " + pull.Combined);
        return localPath;
    }
}
